import { useId, useRef, useState } from 'react'
import { useIntl } from 'react-intl'
import { useAuth } from '../auth/AuthProvider'
import { can } from '../auth/session'
import { unitName } from '../catalog/unitName'
import { ConfirmDialog } from '../components/ConfirmDialog'
import { LeaveDialog } from '../components/LeaveDialog'
import { useDisplayFormat } from '../i18n/displayFormat'
import { formatQuantity } from '../i18n/format'
import { message } from '../i18n/locale'
import { normalizeDecimal } from '../metadata/fields'
import type { ActionKeys } from '../sales/actionKeys'
import { createCreditNote, type CreditKind, type CreditNoteInput, type InvoiceDetail } from '../sales/api'
import { useUnsavedChanges } from '../unsaved'
import { SeriesText } from '../series/SeriesText'
import { DecimalInput } from './DecimalInput'
import { DocumentHeading, FormButton, useDocumentKeys } from './DocumentChrome'
import { showTyped } from './draft'
import { useCompanyToday, useOwnDayOnly } from '../today'
import { useFailureText } from './useFailureText'
import { ProblemText } from '../components/ProblemText'
import { inSentence, type Said } from '../i18n/useProblemTitle'
import { saveFailure } from '../components/states'
import { EmployeeDialogs, EmployeeSelect } from '../employees/EmployeePicker'
import { useEmployeeChoice } from '../employees/useEmployeeChoice'

const KINDS: CreditKind[] = ['return', 'price']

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

  // Only goods come back to the warehouse; a service is corrected by its price.
  const lines = kind === 'return' ? invoice.lines.filter((line) => line.productKind !== 'service') : invoice.lines
  const slot = (lineId: string) => `${kind}:${lineId}`

  async function onSave() {
    setError(null)
    const filled = lines
      .map((line) => ({ invoiceLineId: line.id, value: normalizeDecimal((typed[slot(line.id)] ?? '').trim()) }))
      .filter((line) => line.value !== '')
    if (!issueDate) {
      setError({ text: intl.formatMessage(message('form.required'), { fields: intl.formatMessage(message('form.field.issueDate')) }) })
      return
    }
    if (filled.length === 0) {
      setError({ text: intl.formatMessage(message(kind === 'return' ? 'credit.required.return' : 'credit.required.price')) })
      return
    }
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
      setError(inSentence(reason(cause), (said) => saveFailure(intl, said)))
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
                <tr key={line.id}>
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
      {kind === 'return' && lines.length < invoice.lines.length && (
        <p className="muted">{intl.formatMessage(message('credit.goodsOnly'))}</p>
      )}
      <p className="muted">{intl.formatMessage(message('credit.amounts'))}</p>
    </section>
  )
}
