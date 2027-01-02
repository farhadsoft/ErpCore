import { useEffect, useId, useRef, useState, type FormEvent } from 'react'
import { useIntl } from 'react-intl'
import { useAuth } from '../auth/AuthProvider'
import { can, isLimited } from '../auth/session'
import { ProblemText } from '../components/ProblemText'
import { LoadError, Skeleton } from '../components/states'
import { DecimalInput } from '../documents/DecimalInput'
import { showTyped } from '../documents/draft'
import { ReferenceSelect } from '../documents/ReferenceSelect'
import { RowFaults } from '../documents/RowFaults'
import { useAsked } from '../documents/useAsked'
import { useFailureText } from '../documents/useFailureText'
import { useGoToField } from '../documents/useGoToField'
import { useLostAnswer } from '../documents/useLostAnswer'
import { useRefusedLines } from '../documents/useRefusedLines'
import { MoneyText, useDisplayFormat } from '../i18n/displayFormat'
import { formatMoney } from '../i18n/format'
import { message, type MessageKey } from '../i18n/locale'
import type { Said } from '../i18n/useProblemTitle'
import { addDecimals } from '../journal/decimal'
import { ReverseForm } from '../journal/ReverseForm'
import { useReason } from '../i18n/useProblemTitle'
import { useRead } from '../ledger/useRead'
import { useAmountMark } from '../components/amountMark'
import { normalizeDecimal } from '../metadata/fields'
import { ActionKeys } from '../sales/actionKeys'
import { useVatPayerToday } from '../sales/useVatPayerToday'
import { nonZero, unpaidFirst } from '../tills/OpeningDebts'
import { listSupplierDebts, recordSupplierDebts, reverseSupplierDebt, type ListedSupplierDebt } from './api'

const SUM = /^\d+(\.\d{1,2})?$/
const isZero = (amount: string) => /^0+(\.0+)?$/.test(amount)

type Line = { key: number; id: string; name: string; amount: string }

const emptyLine = (key: number): Line => ({ key, id: '', name: '', amount: '' })
const untouched = (line: Line) => !line.id && !line.amount.trim()

type Fault = { key: number; field: 'supplier' | 'amount'; said: Said }

/** What the company owed each supplier on its start date: entered once per supplier, and taken back when typed wrong. */
export function OpeningSupplierDebts({
  currency,
  arrive,
  reload = 0,
  onFromFile,
}: {
  currency: string
  arrive?: boolean
  /** Changed when debts were loaded from a file: the list is read again. */
  reload?: number
  onFromFile?: () => void
}) {
  const intl = useIntl()
  const { user } = useAuth()
  const reason = useReason('journal.forbidden')
  const label = (key: MessageKey) => intl.formatMessage(message(key))
  const [version, setVersion] = useState(0)
  const [keys] = useState(() => new ActionKeys())
  const [reversing, setReversing] = useState<ListedSupplierDebt | null>(null)
  const [said, setSaid] = useState<MessageKey | null>(null)
  const vatPayer = useVatPayerToday()
  const read = useRead(`supplier-debts:${version}:${reload}`, listSupplierDebts)
  // The list stays on screen while it is read again.
  const [shown, setShown] = useState<ListedSupplierDebt[] | null>(null)
  if (read.data && read.data !== shown) setShown(read.data)
  const titleId = useId()
  // Opened for the old debts: the list comes into view once it is there.
  const section = useRef<HTMLElement>(null)
  const loaded = shown !== null
  useEffect(() => {
    if (arrive && loaded) section.current?.scrollIntoView?.({ block: 'start' })
  }, [arrive, loaded])

  function changed(text: MessageKey | null) {
    setSaid(text)
    setVersion((current) => current + 1)
  }

  const left = shown && addDecimals(shown.map((debt) => debt.remaining))
  // The picker reads the suppliers, which needs a right of its own.
  const enters = can(user, 'payments.opening') && can(user, 'parties.read')

  // A load from a file needs no picker, and it is refused to a member limited to shops.
  const loads = can(user, 'payments.opening') && !isLimited(user)

  return (
    <section ref={section} className="opening-suppliers" aria-busy={read.loading}>
      <div className="opening-heading">
        <h3 id={titleId}>{label('opening.suppliers')}</h3>
        {shown && (
          <span>
            {shown.length > 0 && left !== null ? (
              <>
                {label('opening.debt.leftTotal')} <MoneyText amount={left} currency={shown[0].currency} />
              </>
            ) : (
              label('opening.none')
            )}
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
      {/* Above the list and the lines typed by hand, as the customers' block has it. */}
      {onFromFile && !vatPayer && shown && loads && (
        <p>
          <button type="button" className="journal-button" onClick={onFromFile}>
            {label('debtFile.open.supplier')}
          </button>
        </p>
      )}
      {shown && shown.length > 0 && (
        <>
          <table className="journal-table" data-cards aria-labelledby={titleId}>
            <thead>
              <tr>
                <th>{label('form.field.supplier')}</th>
                <th className="amount">{label('opening.debt.debt')}</th>
                <th className="amount">{label('opening.debt.paid')}</th>
                <th className="amount">{label('opening.debt.left')}</th>
                <th>
                  <span className="visually-hidden">{label('opening.debt.actions')}</span>
                </th>
              </tr>
            </thead>
            <tbody>
              {unpaidFirst(shown).map((debt) => (
                <tr key={debt.id}>
                  <td data-card="title" data-label={label('form.field.supplier')}>
                    {debt.supplierName}
                  </td>
                  <td className="amount opening-debt-typed" data-label={label('opening.debt.debt')}>
                    <MoneyText amount={debt.amount} currency={debt.currency} />
                  </td>
                  <td className="amount" data-label={label('opening.debt.paid')}>
                    <MoneyText amount={debt.paid} currency={debt.currency} />
                  </td>
                  <td className="amount" data-card="amount" data-label={label('opening.debt.left')}>
                    <strong>
                      <MoneyText amount={debt.remaining} currency={debt.currency} />
                    </strong>
                  </td>
                  <td data-empty={(debt.books === 'posted' && nonZero(debt.remaining) && !can(user, 'payments.opening')) || undefined}>
                    {debt.books !== 'posted' ? (
                      <span className="muted">{label(debt.books === 'failed' ? 'expense.books.failed' : 'expense.books.pending')}</span>
                    ) : (
                      <>
                        {!nonZero(debt.remaining) && <span className="muted">{label('opening.debt.fullyPaid')} </span>}
                        {can(user, 'payments.opening') && (
                          <button
                            type="button"
                            className="journal-button"
                            disabled={nonZero(debt.paid)}
                            aria-label={`${label('journal.action.cancelRecord')}: ${debt.supplierName}`}
                            onClick={() => {
                              setSaid(null)
                              setReversing(debt)
                            }}
                          >
                            {label('journal.action.cancelRecord')}
                          </button>
                        )}
                      </>
                    )}
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
          {can(user, 'payments.opening') && shown.some((debt) => nonZero(debt.paid)) && (
            <p className="muted">{label('opening.debt.paidNote')}</p>
          )}
        </>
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
          action="journal.action.cancelRecord"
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
  const refusedLines = useRefusedLines()
  const id = useId()
  const label = (key: MessageKey) => intl.formatMessage(message(key))
  const [lines, setLines] = useState<Line[]>(() => [emptyLine(0)])
  const amountMark = useAmountMark()
  const [error, setError] = useState<Said | null>(null)
  const [refused, setRefused] = useState<Fault[]>([])
  const [busy, setBusy] = useState(false)
  const form = useRef<HTMLFormElement>(null)

  const change = (key: number, patch: Partial<Line>) => {
    setError(null)
    setRefused((current) => current.filter((fault) => fault.key !== key))
    setLines((current) => current.map((line) => (line.key === key ? { ...line, ...patch } : line)))
  }

  // A row left empty is not sent.
  const filled = lines.filter((line) => !untouched(line))
  const sent = filled.map((line) => ({ supplierId: line.id, amount: normalizeDecimal(line.amount.trim()) }))
  const complete = sent.length > 0 && sent.every((line) => line.supplierId && SUM.test(line.amount) && !isZero(line.amount))
  const total = complete ? addDecimals(sent.map((line) => line.amount)) : null

  /** What is wrong on one line, with what was typed and what is allowed (decision 174). */
  function check(line: Line): Fault[] {
    const found: Fault[] = []
    const amount = normalizeDecimal(line.amount.trim())
    const first = line.id ? lines.findIndex((other) => other.id === line.id) : -1
    if (!line.id) found.push({ key: line.key, field: 'supplier', said: { text: label('opening.suppliers.supplierMissing') } })
    else if (lines[first].key !== line.key) {
      // The server would call it entered already, though nothing was saved.
      const text = intl.formatMessage(message('opening.suppliers.supplierTwice'), { line: first + 1 })
      found.push({ key: line.key, field: 'supplier', said: { text } })
    }
    if (!SUM.test(amount) || isZero(amount)) {
      const typed = line.amount.trim().slice(0, 40)
      const wrong = typed ? intl.formatMessage(message('opening.debt.amountWrong'), { typed }) : label('opening.debt.amountInvalid')
      const text = amountMark(line.amount) ?? wrong
      found.push({ key: line.key, field: 'amount', said: { text } })
    }
    return found
  }

  // With nothing typed, the first line is the one asked about. All faults at once; each goes when its value is corrected.
  const checked = (filled.length > 0 ? filled : lines.slice(0, 1)).flatMap(check)
  const asked = useAsked(checked.map((fault) => ({ ...fault, id: `${fault.key}:${fault.field}` })))
  const faults = [...asked.left, ...refused.map((fault) => ({ ...fault, id: `refused:${fault.key}:${fault.field}` }))]
  const faultOf = (key: number, field: Fault['field']) => faults.find((fault) => fault.key === key && fault.field === field)
  const reasonId = (fault: { id: string }) => `${id}${fault.id}`
  const goTo = useGoToField(form, busy)

  /** The line on screen and the supplier chosen on it. */
  function where(key: number): string {
    const at = lines.findIndex((line) => line.key === key)
    const { name } = lines[at]
    return intl.formatMessage(message(name ? 'opening.debt.lineNamed' : 'opening.debt.line'), { line: at + 1, name })
  }

  async function save(event: FormEvent) {
    event.preventDefault()
    // The debts are on their way: a second Enter must not send them again.
    if (busy) return
    setError(null)
    setRefused([])
    if (!asked.ask()) {
      goTo(checked[0].key, checked[0].field)
      return
    }
    setBusy(true)
    try {
      await keys.run(`supplier-debts:${JSON.stringify(sent)}`, (key) => recordSupplierDebts(sent, key))
      setLines((current) => [emptyLine(current[current.length - 1].key + 1)])
      onChanged('form.saved')
    } catch (cause) {
      const lost = lostAnswer(cause, 'lost.checkList')
      // The server counts the lines it was sent: the ones on screen are named.
      const named = lost ? [] : refusedLines(cause, failure(cause))
      const wrong = named.flatMap(({ index, field, said }): Fault[] =>
        filled[index] ? [{ key: filled[index].key, field: field === 'amount' ? 'amount' : 'supplier', said }] : [],
      )
      if (wrong.length > 0) {
        setRefused(wrong)
        goTo(wrong[0].key, wrong[0].field)
      } else setError(lost ?? failure(cause))
      // They may be recorded after all: the list is read again.
      if (lost) onChanged(null)
    } finally {
      setBusy(false)
    }
  }

  return (
    <form
      ref={form}
      className="opening-suppliers-form"
      noValidate
      aria-label={label('opening.suppliers')}
      onSubmit={(event) => void save(event)}
    >
      <RowFaults
        heading={label('opening.debt.notSaved')}
        faults={faults.map((fault) => ({
          ...fault,
          where: where(fault.key),
          reason: <ProblemText said={fault.said} />,
          reasonId: reasonId(fault),
        }))}
        onGo={(fault) => goTo(fault.key, fault.field)}
      />
      {lines.map((line, index) => {
        const nth = intl.formatMessage(message('opening.suppliers.nth'), { line: index + 1 })
        const supplierFault = faultOf(line.key, 'supplier')
        const amountFault = faultOf(line.key, 'amount')
        return (
          <div className="opening-supplier-line" key={line.key} data-line={line.key}>
            <div className="field" data-field="supplier">
              <span>{label('form.field.supplier')}</span>
              <ReferenceSelect
                entity="supplier"
                ariaLabel={`${label('form.field.supplier')}, ${nth}`}
                value={line.id}
                label={line.name}
                inputProps={supplierFault ? { 'aria-invalid': true, 'aria-describedby': reasonId(supplierFault) } : {}}
                onChange={(chosen, name) => change(line.key, { id: chosen, name })}
              />
            </div>
            <label data-field="amount">
              {label('payment.amount')}
              <DecimalInput
                money="listed"
                label={`${label('payment.amount')}, ${nth}`}
                value={line.amount}
                invalid={amountFault !== undefined}
                describedBy={amountFault && reasonId(amountFault)}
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
        <p role="alert" className="field-error">
          <ProblemText said={error} />
        </p>
      )}
      <button type="submit" className="journal-button primary" disabled={busy}>
        {total !== null ? intl.formatMessage(message('expense.save'), { amount: formatMoney(total, currency, format) }) : label('form.action.save')}
      </button>
    </form>
  )
}
