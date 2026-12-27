import { useEffect, useId, useRef, useState } from 'react'
import { useIntl } from 'react-intl'
import { useAuth } from '../auth/AuthProvider'
import { can } from '../auth/session'
import { unitName } from '../catalog/unitName'
import { ConfirmDialog } from '../components/ConfirmDialog'
import { LeaveDialog } from '../components/LeaveDialog'
import { useDisplayFormat } from '../i18n/displayFormat'
import { formatQuantity, trimZeros } from '../i18n/format'
import { message, type MessageKey } from '../i18n/locale'
import { addDecimals } from '../journal/decimal'
import { ProblemError } from '../metadata/api'
import { normalizeDecimal } from '../metadata/fields'
import type { ActionKeys } from '../sales/actionKeys'
import { createCreditNote, getInvoice, type CreditKind, type CreditNoteInput, type InvoiceDetail, type InvoiceLine } from '../sales/api'
import { isPositive } from '../sales/orderSend'
import { useUnsavedChanges } from '../unsaved'
import { SeriesText } from '../series/SeriesText'
import { DecimalInput } from './DecimalInput'
import { DocumentHeading, FormButton, useDocumentKeys } from './DocumentChrome'
import { showTyped } from './draft'
import { useAsked } from './useAsked'
import { useCompanyToday, useOwnDayOnly } from '../today'
import { useFailureText } from './useFailureText'
import { ProblemText } from '../components/ProblemText'
import { inSentence, type Said } from '../i18n/useProblemTitle'
import { saveFailure } from '../components/states'
import { EmployeeDialogs, EmployeeSelect } from '../employees/EmployeePicker'
import { useEmployeeChoice } from '../employees/useEmployeeChoice'

const KINDS: CreditKind[] = ['return', 'price']

/** The refusals the figures on screen explain once they are read again: another note may have been posted since. */
const FIGURES = ['sales.line_invalid', 'sales.credit_exceeds_invoiced', 'sales.credit_price_invalid', 'sales.credit_stale']

/** What was typed as sent (`2,5` → `2.5`, `4.` → `4`); null when it is not a number of 0 or more. */
function numberOf(typed: string): string | null {
  const wire = normalizeDecimal(typed.trim()).replace(/^\./, '0.').replace(/\.$/, '')
  return /^\d+(\.\d+)?$/.test(wire) ? wire : null
}

/** Whether `a` is more than `b`, both as the server or `numberOf` write them. */
const more = (a: string, b: string) => isPositive(addDecimals([a, b.startsWith('-') ? b.slice(1) : `-${b}`]) ?? '0')

/**
 * A new credit note for a posted invoice. The user says what is corrected (a quantity returned, or a lower unit price); every
 * amount is the server's, shown on the draft it saves. A saved draft cannot be changed, so nothing is sent before Save.
 */
export function CreditNoteForm({
  invoice,
  keys,
  onBack,
  onCreated,
}: {
  invoice: InvoiceDetail
  keys: ActionKeys
  onBack: () => void
  onCreated: (id: string) => void
}) {
  const intl = useIntl()
  const kindName = useId()
  const format = useDisplayFormat()
  const reason = useFailureText()
  const form = useRef<HTMLElement>(null)
  // A lower price with no goods back is a right of its own; without it there is one kind, and no choice to make.
  const kinds: CreditKind[] = can(useAuth().user, 'sales.credit_price') ? KINDS : ['return']
  // Who takes the return (ERPCO-548). The draft stores no name: the choice stays on the device until it is posted.
  const employee = useEmployeeChoice()

  const [kind, setKind] = useState<CreditKind>('return')
  const [issueDate, setIssueDate] = useState('')
  const ownDay = useOwnDayOnly(useCompanyToday((today) => setIssueDate((typed) => typed || today)))
  // Typed per kind and line, so a quantity never turns into a price when the kind is switched.
  const [typed, setTyped] = useState<Record<string, string>>({})
  const [leaving, setLeaving] = useState(false)
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState<Said | null>(null)

  const changed = Object.values(typed).some((value) => value.trim() !== '')
  useUnsavedChanges(changed)

  // The invoice read again after a refusal: what its lines can still take may have changed meanwhile.
  const [fresh, setFresh] = useState<InvoiceDetail | null>(null)
  const source = fresh ?? invoice
  // Only goods come back to the warehouse; a service is corrected by its price.
  const creditable = (shown: InvoiceDetail) =>
    kind === 'return' ? shown.lines.filter((line) => line.productKind !== 'service') : shown.lines
  const lines = creditable(source)
  const slot = (lineId: string) => `${kind}:${lineId}`

  const t = (key: MessageKey, values?: Record<string, string | number>) => intl.formatMessage(message(key), values)

  /** Why the server would not take this value on this line, in the order it looks (decision 174); null when it would. */
  function wrongWith(line: InvoiceLine, entered: string): string | null {
    const wire = numberOf(entered)
    const left = line.creditableQuantity ?? null
    const nothingLeft = left !== null && !isPositive(left)
    const typedText = entered.slice(0, 40)
    if (kind === 'return') {
      if (wire === null || !isPositive(wire)) return t('lineRefusal.quantity', { typed: typedText })
      if (nothingLeft) return t('credit.fault.nothingLeft')
      if (left !== null && more(wire, left))
        return t('credit.fault.above', { typed: typedText, left: formatQuantity(left, format) })
      return null
    }
    if (nothingLeft) return t('credit.fault.nothingLeft')
    if (wire === null) return t('lineRefusal.unitPrice', { typed: typedText })
    if ((trimZeros(wire).split('.')[1]?.length ?? 0) > 4) return t('credit.fault.priceDecimals', { typed: typedText })
    const current = line.currentUnitPrice
    if (current && !more(current, wire))
      return t('credit.fault.priceNotLower', { typed: typedText, current: showTyped(current, format) })
    return null
  }

  const faultsOf = (shown: InvoiceDetail) =>
    creditable(shown).flatMap((line) => {
      const entered = (typed[slot(line.id)] ?? '').trim()
      const reason = entered === '' ? null : wrongWith(line, entered)
      return reason === null ? [] : [{ id: slot(line.id), line, reason }]
    })
  // All of them at once, after a press; each goes when its value is corrected.
  const asked = useAsked(faultsOf(source))
  const faults = asked.left

  /** The row a press or a click goes to; an object, so that the same row is gone to again. */
  const [goTo, setGoTo] = useState<{ lineId: string } | null>(null)
  useEffect(() => {
    if (busy || !goTo) return
    const box = form.current?.querySelector<HTMLInputElement>(`tr[data-line="${goTo.lineId}"] input`)
    box?.focus()
    box?.scrollIntoView?.({ block: 'center', inline: 'nearest' })
  }, [goTo, busy])

  const nameOf = (line: InvoiceLine) => {
    const name = line.productName ?? t('sales.missing')
    return line.characteristic ? t('series.ofProduct', { product: name, series: line.characteristic }) : name
  }

  /** Says every wrong line and goes to the first; true when there is none. */
  function check(shown: InvoiceDetail) {
    const found = faultsOf(shown)
    if (asked.ask(found)) {
      // Else a later refusal would take the cursor back to the line gone to before.
      setGoTo(null)
      return true
    }
    setGoTo({ lineId: found[0].line.id })
    return false
  }

  async function onSave() {
    setError(null)
    const sound = check(source)
    const filled = lines
      .map((line) => ({ invoiceLineId: line.id, entered: (typed[slot(line.id)] ?? '').trim() }))
      .filter((line) => line.entered !== '')
      .map(({ invoiceLineId, entered }) => ({ invoiceLineId, value: numberOf(entered) ?? entered }))
    if (!issueDate) {
      setError({ text: intl.formatMessage(message('form.required'), { fields: intl.formatMessage(message('form.field.issueDate')) }) })
      return
    }
    if (filled.length === 0) {
      setError({ text: intl.formatMessage(message(kind === 'return' ? 'credit.required.return' : 'credit.required.price')) })
      return
    }
    if (!sound) return
    const input: CreditNoteInput = {
      issueDate,
      kind,
      lines: filled.map(({ invoiceLineId, value }) =>
        kind === 'return' ? { invoiceLineId, quantity: value } : { invoiceLineId, newUnitPrice: value },
      ),
    }
    setBusy(true)
    try {
      const note = await keys.run(`credit:${invoice.id}:${JSON.stringify(input)}`, (key) => createCreditNote(invoice.id, input, key))
      onCreated(note.id)
    } catch (cause) {
      const now =
        cause instanceof ProblemError && FIGURES.includes(cause.code ?? '')
          ? await getInvoice(invoice.id).catch(() => null)
          : null
      if (now) setFresh(now)
      // The newer figures say which lines and why; where they do not, the refusal's own sentence does.
      if (!now || check(now)) setError(inSentence(reason(cause), (said) => saveFailure(intl, said)))
      setBusy(false)
    }
  }

  const title = intl.formatMessage(message('credit.title'), { number: invoice.number })
  const column = intl.formatMessage(message(kind === 'return' ? 'credit.line.returnQuantity' : 'credit.line.newPrice'))

  const close = () => (changed ? setLeaving(true) : onBack())

  useDocumentKeys(form, {
    save: () => {
      if (!busy) void onSave()
    },
    close,
  })

  return (
    <section className="records document" aria-busy={busy} ref={form}>
      <DocumentHeading title={title} unsaved={changed} />

      <div className="journal-toolbar list-toolbar" role="toolbar" aria-label={title}>
        <FormButton text={intl.formatMessage(message('form.action.save'))} shortcut="save" primary busy={busy} onClick={() => void onSave()} />
        <span className="journal-toolbar-end">
          <FormButton text={intl.formatMessage(message('form.close'))} shortcut="close" onClick={close} />
        </span>
      </div>

      <EmployeeDialogs choice={employee} warehouseId={invoice.warehouseId} />
      {leaving && <LeaveDialog onLeave={onBack} onStay={() => setLeaving(false)} />}
      {error && (
        <ConfirmDialog
          title={intl.formatMessage(message('dialog.error'))}
          message={<ProblemText said={error} />}
          cancelLabel={intl.formatMessage(message('dialog.ok'))}
          onCancel={() => setError(null)}
        />
      )}

      {/* The answer to a save opens the saved draft in place of this form, so nothing is edited meanwhile. */}
      <fieldset className="form-body" disabled={busy}>
        {kinds.length > 1 && (
          <fieldset>
            <legend>{intl.formatMessage(message('credit.kind'))}</legend>
            {kinds.map((option) => (
              <label key={option} className="field field-inline">
                <input type="radio" name={kindName} checked={kind === option} onChange={() => setKind(option)} />
                {intl.formatMessage(message(`credit.kind.${option}`))}
              </label>
            ))}
          </fieldset>
        )}

        <div className="document-fields">
          <label>
            {intl.formatMessage(message('form.field.issueDate'))}
            <input type="date" min={invoice.issueDate} {...ownDay} value={issueDate} onChange={(event) => setIssueDate(event.target.value)} />
          </label>
          <EmployeeSelect choice={employee} warehouseId={invoice.warehouseId} />
        </div>
        {invoice.employeeName && (
          <p className="muted">
            {intl.formatMessage(message('employee.soldByLine'), { name: invoice.employeeName, number: invoice.number })}
          </p>
        )}

        {faults.length > 0 && (
          <div role="alert" className="error refusal-list price-faults">
            <p>
              <strong>{saveFailure(intl, t('lineRefusal.several'))}</strong>
            </p>
            <ul>
              {faults.map((fault) => (
                <li key={fault.id} aria-current={goTo?.lineId === fault.line.id || undefined}>
                  <button type="button" className="fault-where" onClick={() => setGoTo({ lineId: fault.line.id })}>
                    {t('lineRefusal.item', { line: fault.line.lineNo, reason: nameOf(fault.line) })}
                  </button>{' '}
                  <span id={`credit-fault-${fault.line.id}`}>{fault.reason}</span>
                </li>
              ))}
            </ul>
          </div>
        )}

        {/* On a phone each line is a card, so that the box to type in is never off the screen (GH #930). */}
        <div className="records">
          <table className="document-lines" data-cards>
            <thead>
              <tr>
                <th>{intl.formatMessage(message('form.line.no'))}</th>
                <th>{intl.formatMessage(message('form.line.product'))}</th>
                <th>{intl.formatMessage(message('form.line.unit'))}</th>
                <th className="amount">{intl.formatMessage(message('credit.line.invoiced'))}</th>
                <th className="amount">{intl.formatMessage(message('credit.line.invoicePrice'))}</th>
                <th className="amount">{intl.formatMessage(message('credit.line.creditable'))}</th>
                <th className="amount">{intl.formatMessage(message('credit.line.currentPrice'))}</th>
                <th className="amount">{column}</th>
              </tr>
            </thead>
            <tbody>
              {lines.map((line) => (
                <tr key={line.id} data-line={line.id}>
                  <td data-card="index">{line.lineNo}</td>
                  <td data-card="title" data-label={intl.formatMessage(message('form.line.product'))}>
                    {line.productName}
                    {line.characteristic && <SeriesText name={line.characteristic} />}
                  </td>
                  <td data-label={intl.formatMessage(message('form.line.unit'))}>
                    {line.unitCode ? unitName(intl, line.unitCode) : ''}
                  </td>
                  <td className="amount" data-label={intl.formatMessage(message('credit.line.invoiced'))}>
                    {formatQuantity(line.quantity, format)}
                  </td>
                  <td className="amount" data-label={intl.formatMessage(message('credit.line.invoicePrice'))}>
                    {showTyped(line.unitPrice, format)}
                  </td>
                  {/* Both are the server's, from posted credit notes only: what a save can still take, at which price. */}
                  <td className="amount" data-label={intl.formatMessage(message('credit.line.creditable'))}>
                    {line.creditableQuantity ? formatQuantity(line.creditableQuantity, format) : ''}
                  </td>
                  <td className="amount" data-label={intl.formatMessage(message('credit.line.currentPrice'))}>
                    {line.currentUnitPrice ? showTyped(line.currentUnitPrice, format) : ''}
                  </td>
                  <td className="amount" data-card="entry" data-label={column}>
                    <DecimalInput
                      key={kind}
                      label={`${column} ${line.lineNo}`}
                      value={typed[slot(line.id)] ?? ''}
                      invalid={faults.some((fault) => fault.line.id === line.id)}
                      describedBy={faults.some((fault) => fault.line.id === line.id) ? `credit-fault-${line.id}` : undefined}
                      show={(wire) => (kind === 'return' ? formatQuantity(wire, format) : showTyped(wire, format))}
                      onChange={(value) => setTyped((current) => ({ ...current, [slot(line.id)]: value }))}
                    />
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      </fieldset>
      {kind === 'return' && lines.length < source.lines.length && (
        <p className="muted">{intl.formatMessage(message('credit.goodsOnly'))}</p>
      )}
      <p className="muted">{intl.formatMessage(message('credit.amounts'))}</p>
    </section>
  )
}
