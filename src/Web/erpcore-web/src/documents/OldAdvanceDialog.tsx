import { useCallback, useEffect, useState, type FormEvent, type KeyboardEvent } from 'react'
import { useIntl } from 'react-intl'
import { amountWire } from '../components/amountMark'
import { ProblemText } from '../components/ProblemText'
import { MoneyText, useDisplayFormat } from '../i18n/displayFormat'
import { formatDate } from '../i18n/format'
import { message, type MessageKey } from '../i18n/locale'
import { inSentence, type Said } from '../i18n/useProblemTitle'
import type { ActionKeys } from '../sales/actionKeys'
import { getReceivable } from '../sales/payments'
import { payFromOpeningAdvance, readOpeningAdvances, type OpeningAdvance } from '../tills/api'
import { DecimalInput } from './DecimalInput'
import { DocumentDialog } from './DocumentDialog'
import { showTyped } from './draft'
import { missingMoney } from './missingMoney'
import { isAbove, isNotPositive } from './money'
import { useFailureText } from './useFailureText'
import { useLostAnswer } from './useLostAnswer'

type Figures = { currency: string; outstanding: string; advances: OpeningAdvance[] }

type Props = {
  customerId: string
  invoiceId: string
  number: string
  /** The screen's keys: a use repeated after a lost answer must reuse its key, also after the dialog was closed. */
  keys: ActionKeys
  onPaid: () => void
  onClose: () => void
}

const smaller = (one: string, other: string) => (isAbove(one, other) ? other : one)

/** Pays a posted invoice from its customer's advance of the old program. No till and no date to choose: no money moves. */
export function OldAdvanceDialog({ customerId, invoiceId, number, keys, onPaid, onClose }: Props) {
  const intl = useIntl()
  const format = useDisplayFormat()
  const reason = useFailureText()
  const lost = useLostAnswer()
  const label = (key: MessageKey) => intl.formatMessage(message(key))
  const [figures, setFigures] = useState<Figures | null>(null)
  const [chosen, setChosen] = useState('')
  // Null until something is typed: the amount offered follows the advance and the invoice.
  const [typed, setTyped] = useState<string | null>(null)
  const [error, setError] = useState<Said | null>(null)
  const [busy, setBusy] = useState(false)
  // As in the payment window: Enter saves before anything is clicked, and a phone opens no keyboard.
  const takeFocus = useCallback((node: HTMLFormElement | null) => node?.focus(), [])

  async function read(signal?: AbortSignal): Promise<Figures> {
    const [owed, { rows }] = await Promise.all([getReceivable(invoiceId, signal), readOpeningAdvances(signal, customerId)])
    return {
      currency: owed.currency,
      outstanding: owed.outstanding,
      advances: rows.filter((row) => row.books === 'posted'),
    }
  }

  useEffect(() => {
    const abort = new AbortController()
    read(abort.signal).then(
      (next) => !abort.signal.aborted && setFigures(next),
      (cause: unknown) => !abort.signal.aborted && setError(reason(cause)),
    )
    return () => abort.abort()
    // The failure text reads the locale; a language change must not ask again.
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [invoiceId, customerId])

  // The advance that was sent stays, also with nothing left: after a lost answer the same press must repeat that
  // request, not take the money from the next advance.
  const advances = figures?.advances.filter((row) => row.id === chosen || !isNotPositive(row.left)) ?? []
  const advance = advances.find((row) => row.id === chosen) ?? advances[0]
  const paidInFull = figures !== null && isNotPositive(figures.outstanding)
  const offered = figures && advance && !paidInFull ? smaller(advance.left, figures.outstanding) : ''
  const amount = typed ?? offered
  const nothingToDo = figures !== null && (paidInFull || !advance)

  function onKeyDown(event: KeyboardEvent<HTMLFormElement>) {
    if (event.key !== 'Enter' || event.target !== event.currentTarget) return
    event.preventDefault()
    if (!event.repeat) event.currentTarget.requestSubmit()
  }

  async function save(event: FormEvent) {
    event.preventDefault()
    // It is on its way: a second Enter must not send it again.
    if (busy || !advance || nothingToDo) return
    if (!amount.trim()) {
      setError({ text: label(missingMoney(event.currentTarget as HTMLFormElement, true, false)) })
      return
    }
    const input = { invoiceId, amount: amountWire(amount) }
    // What was sent stays in the box while the figures are read again: the same press must repeat it, not a new offer.
    setTyped(amount)
    setChosen(advance.id)
    setError(null)
    setBusy(true)
    try {
      await keys.run(`oldAdvance:${advance.id}:${JSON.stringify(input)}`, (key) => payFromOpeningAdvance(advance.id, input, key))
      onPaid()
    } catch (cause) {
      const unknown = lost(cause, 'lost.checkList')
      setError(unknown ?? inSentence(reason(cause, null, figures?.currency), (text) => intl.formatMessage(message('oldAdvance.failed'), { reason: text })))
      // Someone else may have used it or paid meanwhile. After a lost answer, figures that cannot be read again are not shown as true.
      const next = await read().catch(() => null)
      if (next) {
        setFigures(next)
        if (unknown) setError(lost(cause, 'lost.checkFigures'))
      } else if (unknown) setFigures(null)
      setBusy(false)
    }
  }

  return (
    <DocumentDialog title={label('oldAdvance.use')} onClose={onClose}>
      <form ref={takeFocus} tabIndex={-1} className="payment-form" onKeyDown={onKeyDown} onSubmit={(event) => void save(event)}>
        {figures && (
          <dl className="dialog-summary">
            {advance && (
              <div>
                <dt>{label('form.field.customer')}</dt>
                <dd>{advance.customerName}</dd>
              </div>
            )}
            <div>
              <dt>{label('dayTotal.unpaid.invoice')}</dt>
              <dd>{number}</dd>
            </div>
            {advance && (
              <div>
                <dt>{label('oldAdvance.leftOf')}</dt>
                <dd>
                  <MoneyText amount={advance.left} currency={advance.currency} />
                </dd>
              </div>
            )}
            <div className="dialog-summary-total">
              <dt>{label('structure.outstanding')}</dt>
              <dd>
                <MoneyText amount={figures.outstanding} currency={figures.currency} />
              </dd>
            </div>
          </dl>
        )}
        {nothingToDo ? (
          <p className="state-banner">
            {paidInFull ? intl.formatMessage(message('oldAdvance.paidInFull'), { number }) : label('oldAdvance.gone')}
          </p>
        ) : (
          <>
            <div className="dialog-fields">
              {figures && advance && (
                <label>
                  {label('oldAdvance.which')}
                  <select value={advance.id} onChange={(event) => setChosen(event.target.value)}>
                    {advances.map((row) => (
                      <option key={row.id} value={row.id}>
                        {row.number} · {formatDate(row.documentDate, format)}
                      </option>
                    ))}
                  </select>
                </label>
              )}
              <label>
                {label('payment.amount')}
                <DecimalInput
                  money
                  label={label('payment.amount')}
                  value={amount}
                  show={(wire) => showTyped(wire, format)}
                  onChange={setTyped}
                />
              </label>
            </div>
            <p className="muted">{label('oldAdvance.note')}</p>
          </>
        )}
        {error && (
          <p role="alert" className="error">
            <ProblemText said={error} />
          </p>
        )}
        <div className="modal-actions">
          <span className="dialog-hint">
            <kbd>Tab</kbd> {label('dialog.tabHint')}
          </span>
          {!nothingToDo && (
            <button type="submit" className="journal-button" disabled={busy || !advance}>
              {label('form.action.save')}
              <kbd aria-hidden="true">Enter</kbd>
            </button>
          )}
          <button type="button" className="journal-button" onClick={onClose}>
            {label('journal.confirm.cancel')}
            <kbd aria-hidden="true">Esc</kbd>
          </button>
        </div>
      </form>
    </DocumentDialog>
  )
}
