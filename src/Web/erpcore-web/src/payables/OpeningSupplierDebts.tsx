import { useId, useState, type FormEvent } from 'react'
import { useIntl } from 'react-intl'
import { useAuth } from '../auth/AuthProvider'
import { can } from '../auth/session'
import { ProblemText } from '../components/ProblemText'
import { LoadError, Skeleton } from '../components/states'
import { DecimalInput } from '../documents/DecimalInput'
import { showTyped } from '../documents/draft'
import { ReferenceSelect } from '../documents/ReferenceSelect'
import { useFailureText } from '../documents/useFailureText'
import { useLostAnswer } from '../documents/useLostAnswer'
import { MoneyText, useDisplayFormat } from '../i18n/displayFormat'
import { formatMoney } from '../i18n/format'
import { message, type MessageKey } from '../i18n/locale'
import { inSentence, type Said } from '../i18n/useProblemTitle'
import { addDecimals } from '../journal/decimal'
import { ReverseForm } from '../journal/ReverseForm'
import { useReason } from '../journal/useJournal'
import { useRead } from '../ledger/useRead'
import { ProblemError } from '../metadata/api'
import { normalizeDecimal } from '../metadata/fields'
import { ActionKeys } from '../sales/actionKeys'
import { useVatPayerToday } from '../sales/useVatPayerToday'
import { listSupplierDebts, recordSupplierDebts, reverseSupplierDebt, type SupplierDebt } from './api'

const SUM = /^\d+(\.\d{1,2})?$/
const isZero = (amount: string) => /^0+(\.0+)?$/.test(amount)

type Line = { key: number; id: string; name: string; amount: string }

const emptyLine = (key: number): Line => ({ key, id: '', name: '', amount: '' })
const untouched = (line: Line) => !line.id && !line.amount.trim()

/** What the company owed each supplier on its start date: entered once per supplier, and taken back when typed wrong. */
export function OpeningSupplierDebts({ currency }: { currency: string }) {
  const intl = useIntl()
  const { user } = useAuth()
  const reason = useReason('journal.forbidden')
  const label = (key: MessageKey) => intl.formatMessage(message(key))
  const [version, setVersion] = useState(0)
  const [keys] = useState(() => new ActionKeys())
  const [reversing, setReversing] = useState<SupplierDebt | null>(null)
  const [said, setSaid] = useState<MessageKey | null>(null)
  const vatPayer = useVatPayerToday()
  const read = useRead(`supplier-debts:${version}`, listSupplierDebts)
  // The list stays on screen while it is read again.
  const [shown, setShown] = useState<SupplierDebt[] | null>(null)
  if (read.data && read.data !== shown) setShown(read.data)

  function changed(text: MessageKey | null) {
    setSaid(text)
    setVersion((current) => current + 1)
  }

  const total = shown && addDecimals(shown.map((debt) => debt.amount))
  // The picker reads the suppliers, which needs a right of its own.
  const enters = can(user, 'payments.opening') && can(user, 'parties.read')

  return (
    <section className="opening-suppliers" aria-busy={read.loading}>
      <div className="opening-heading">
        <h3>{label('opening.suppliers')}</h3>
        {shown && (
          <span>
            {shown.length > 0 && total !== null ? <MoneyText amount={total!} currency={shown[0].currency} /> : label('opening.none')}
          </span>
        )}
      </div>
      {said && (
        <p role="status" className="toast">
          {label(said)}
        </p>
      )}
      {read.failure !== null && (
        <LoadError
          text={intl.formatMessage(message('journal.error'), { reason: reason(read.failure) })}
          cause={read.failure}
          onRetry={read.retry}
        />
      )}
      {!shown && read.loading && <Skeleton />}
      {shown && shown.length > 0 && (
        <ul className="opening-figures">
          {shown.map((debt) => (
            <li key={debt.id}>
              <strong>{debt.supplierName}</strong>
              <span className="opening-amount">
                <MoneyText amount={debt.amount} currency={debt.currency} />
              </span>
              {debt.books !== 'posted' && (
                <span className="muted">{label(debt.books === 'failed' ? 'expense.books.failed' : 'expense.books.pending')}</span>
              )}
              {can(user, 'payments.opening') && debt.books === 'posted' && (
                <button
                  type="button"
                  className="journal-button"
                  aria-label={`${label('journal.action.reverse')}: ${debt.supplierName}`}
                  onClick={() => {
                    setSaid(null)
                    setReversing(debt)
                  }}
                >
                  {label('journal.action.reverse')}
                </button>
              )}
            </li>
          ))}
        </ul>
      )}
      {vatPayer ? (
        <>
          <p className="undo-warn">{label('opening.suppliers.vatPayer')}</p>
          <p className="muted">{label('opening.suppliers.nonPayerOnly')}</p>
        </>
      ) : (
        shown && enters && <Entry currency={currency} keys={keys} onChanged={changed} />
      )}
      {reversing && (
        <ReverseForm
          title="opening.suppliers.reverse.title"
          record={{ id: reversing.id, date: reversing.entryDate }}
          undated={{ closed: 'opening.reverse.closed' }}
          hint="opening.suppliers.reverse.hint"
          personalHint="journal.reverse.hintPersonal"
          send={(input, key) => reverseSupplierDebt(reversing.id, input.reason, key)}
          keys={keys}
          onReversed={() => {
            setReversing(null)
            changed('opening.suppliers.reverse.done')
          }}
          onClose={(stale) => {
            setReversing(null)
            if (stale) changed(null)
          }}
        >
          <dl className="dialog-summary">
            <div>
              <dt>{label('form.field.supplier')}</dt>
              <dd>{reversing.supplierName}</dd>
            </div>
            <div className="dialog-summary-total">
              <dt>{label('payment.amount')}</dt>
              <dd>
                <MoneyText amount={reversing.amount} currency={reversing.currency} />
              </dd>
            </div>
          </dl>
        </ReverseForm>
      )}
    </section>
  )
}

/** The lines typed by hand: one supplier and its debt each, saved together or not at all. */
function Entry({ currency, keys, onChanged }: { currency: string; keys: ActionKeys; onChanged: (said: MessageKey | null) => void }) {
  const intl = useIntl()
  const format = useDisplayFormat()
  const failure = useFailureText()
  const lostAnswer = useLostAnswer()
  const id = useId()
  const label = (key: MessageKey) => intl.formatMessage(message(key))
  const [lines, setLines] = useState<Line[]>(() => [emptyLine(0)])
  const [error, setError] = useState<Said | null>(null)
  const [busy, setBusy] = useState(false)

  const change = (key: number, patch: Partial<Line>) => {
    setError(null)
    setLines((current) => current.map((line) => (line.key === key ? { ...line, ...patch } : line)))
  }

  // A row left empty is not sent.
  const filled = lines.filter((line) => !untouched(line))
  const sent = filled.map((line) => ({ supplierId: line.id, amount: normalizeDecimal(line.amount.trim()) }))
  const complete = sent.length > 0 && sent.every((line) => line.supplierId && SUM.test(line.amount) && !isZero(line.amount))
  const total = complete ? addDecimals(sent.map((line) => line.amount)) : null

  async function save(event: FormEvent) {
    event.preventDefault()
    // The debts are on their way: a second Enter must not send them again.
    if (busy) return
    if (!complete) {
      setError({ text: label('opening.suppliers.incomplete') })
      return
    }
    setError(null)
    setBusy(true)
    try {
      await keys.run(`supplier-debts:${JSON.stringify(sent)}`, (key) => recordSupplierDebts(sent, key))
      setLines((current) => [emptyLine(current[current.length - 1].key + 1)])
      onChanged('form.saved')
    } catch (cause) {
      const lost = lostAnswer(cause, 'lost.checkList')
      const refusedLine = cause instanceof ProblemError ? Number(/^\/lines\/(\d+)\//.exec(Object.keys(cause.errors)[0] ?? '')?.[1]) : NaN
      // The server counts the lines it was sent: the one on screen is named.
      const onScreen = Number.isInteger(refusedLine) ? lines.indexOf(filled[refusedLine]) + 1 : 0
      setError(
        lost ??
          (onScreen > 0
            ? inSentence(failure(cause), (reason) => intl.formatMessage(message('opening.suppliers.line'), { line: onScreen, reason }))
            : failure(cause)),
      )
      // They may be recorded after all: the list is read again.
      if (lost) onChanged(null)
    } finally {
      setBusy(false)
    }
  }

  return (
    <form className="opening-suppliers-form" noValidate aria-label={label('opening.suppliers')} onSubmit={(event) => void save(event)}>
      {lines.map((line, index) => {
        const nth = intl.formatMessage(message('opening.suppliers.nth'), { line: index + 1 })
        return (
          <div className="opening-supplier-line" key={line.key}>
            <div className="field">
              <span>{label('form.field.supplier')}</span>
              <ReferenceSelect
                entity="supplier"
                ariaLabel={`${label('form.field.supplier')}, ${nth}`}
                value={line.id}
                label={line.name}
                onChange={(chosen, name) => change(line.key, { id: chosen, name })}
              />
            </div>
            <label>
              {label('payment.amount')}
              <DecimalInput
                label={`${label('payment.amount')}, ${nth}`}
                value={line.amount}
                describedBy={error ? `${id}error` : undefined}
                show={(wire) => showTyped(wire, format)}
                onChange={(amount) => change(line.key, { amount })}
              />
            </label>
          </div>
        )
      })}
      <button
        type="button"
        className="journal-button"
        onClick={() => setLines((current) => [...current, emptyLine(current[current.length - 1].key + 1)])}
      >
        {label('opening.suppliers.add')}
      </button>
      {error && (
        <p id={`${id}error`} role="alert" className="field-error">
          <ProblemText said={error} />
        </p>
      )}
      <button type="submit" className="journal-button primary" disabled={busy}>
        {total !== null ? intl.formatMessage(message('expense.save'), { amount: formatMoney(total, currency, format) }) : label('form.action.save')}
      </button>
    </form>
  )
}
