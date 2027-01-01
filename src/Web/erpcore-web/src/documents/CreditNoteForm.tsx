import { useEffect, useId, useRef, useState } from 'react'
import { useIntl } from 'react-intl'
import { useAuth } from '../auth/AuthProvider'
import { can } from '../auth/session'
import { unitName } from '../catalog/unitName'
import { ConfirmDialog } from '../components/ConfirmDialog'
import { LeaveDialog } from '../components/LeaveDialog'
import { usePhone } from '../components/usePhone'
import { MoneyText, useDisplayFormat } from '../i18n/displayFormat'
import { formatAmount, formatPercent, formatQuantity, formatTrimmedQuantity, trimZeros } from '../i18n/format'
import { message, type MessageKey } from '../i18n/locale'
import { addDecimals, priceWithVat } from '../journal/decimal'
import { onePrice, priceLines, ProblemError } from '../metadata/api'
import { normalizeDecimal } from '../metadata/fields'
import type { ActionKeys } from '../sales/actionKeys'
import {
  createCreditNote,
  getInvoice,
  previewCreditNote,
  type CreditKind,
  type CreditNoteInput,
  type InvoiceDetail,
  type InvoiceLine,
  type InvoicePreview,
} from '../sales/api'
import { isPositive } from '../sales/orderSend'
import { useUnsavedChanges } from '../unsaved'
import { SeriesText } from '../series/SeriesText'
import { DecimalInput } from './DecimalInput'
import { DocumentHeading, FormButton, useDocumentKeys } from './DocumentChrome'
import { DocumentTotals, sharedPercent } from './DocumentLines'
import { showTyped } from './draft'
import { unstorable } from './storable'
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

const PREVIEW_DELAY = 300

/** The server's amounts of the body on screen; null until it answers, when it refuses, and while nothing can be asked. */
function useCreditPreview(invoiceId: string, input: CreditNoteInput | null): InvoicePreview | null {
  // The object is new on every render, so the effect follows it as text.
  const asked = input && JSON.stringify(input)
  const [answer, setAnswer] = useState<{ asked: string; preview: InvoicePreview } | null>(null)

  useEffect(() => {
    if (!asked) return
    const abort = new AbortController()
    const timer = setTimeout(() => {
      previewCreditNote(invoiceId, JSON.parse(asked) as CreditNoteInput, abort.signal).then(
        (preview) => !abort.signal.aborted && setAnswer({ asked, preview }),
        () => !abort.signal.aborted && setAnswer(null),
      )
    }, PREVIEW_DELAY)
    return () => {
      clearTimeout(timer)
      abort.abort()
    }
  }, [invoiceId, asked])

  // Amounts of other quantities are never shown beside these.
  return answer && answer.asked === asked ? answer.preview : null
}

/**
 * A new credit note for a posted invoice. The user says what is corrected (a quantity returned, or a lower unit price); every
 * amount is the server's, shown as they type and computed again at the save. A saved draft cannot be changed, so nothing is
 * saved before Save.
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
  /** `post`: the press asked for posting too, so the saved note opens on the question. */
  onCreated: (id: string, post?: boolean) => void
}) {
  const intl = useIntl()
  const kindName = useId()
  const format = useDisplayFormat()
  const reason = useFailureText()
  const form = useRef<HTMLElement>(null)
  const phone = usePhone()
  const user = useAuth().user
  // One press for who may post: it saves and asks the one question (ERPCO-1009).
  const mayPost = can(user, 'sales.post')
  // A lower price with no goods back is a right of its own; without it there is one kind, and no choice to make.
  const kinds: CreditKind[] = can(user, 'sales.credit_price') ? KINDS : ['return']
  // Who takes the return (ERPCO-548). The draft stores no name: the choice stays on the device until it is posted.
  const employee = useEmployeeChoice()

  const [kind, setKind] = useState<CreditKind>('return')
  const [issueDate, setIssueDate] = useState('')
  const ownDay = useOwnDayOnly(useCompanyToday((today) => setIssueDate((typed) => typed || today)))
  // Typed per kind and line, so a quantity never turns into a price when the kind is switched.
  const [typed, setTyped] = useState<Record<string, string>>({})
  const [leaving, setLeaving] = useState(false)
  const [busy, setBusy] = useState(false)
  // `lineIds`: the line behind each one a refusal lists.
  const [error, setError] = useState<(Said & { lineIds?: string[] }) | null>(null)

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
  /** A price as the saved document reads it: "40,00", not the four decimals it is stored with. */
  const priceText = (wire: string) => showTyped(trimZeros(wire), format)

  // The cursor starts in the first box to fill (ERPCO-804); a phone would raise its keyboard over the lines.
  useEffect(() => {
    if (!phone) form.current?.querySelector<HTMLInputElement>('tbody tr input')?.focus()
    // Once, when the form opens: later the cursor is where the person put it.
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [])

  /** Why the server would not take this value on this line, in the order it looks (decision 174); null when it would. */
  function wrongWith(line: InvoiceLine, entered: string): string | null {
    const wire = numberOf(entered)
    const left = line.creditableQuantity ?? null
    const nothingLeft = left !== null && !isPositive(left)
    const typedText = entered.slice(0, 40)
    if (kind === 'return') {
      if (wire === null || !isPositive(wire)) return t('lineRefusal.quantity', { typed: typedText })
      if (unstorable(wire) === 'fine') return t('credit.fault.quantityDecimals', { typed: typedText })
      if (nothingLeft) return t('credit.fault.nothingLeft')
      if (left !== null && more(wire, left))
        return t('credit.fault.above', { typed: typedText, left: formatTrimmedQuantity(left, format) })
      return null
    }
    if (nothingLeft) return t('credit.fault.nothingLeft')
    if (wire === null) return t('lineRefusal.unitPrice', { typed: typedText })
    if ((trimZeros(wire).split('.')[1]?.length ?? 0) > 4) return t('credit.fault.priceDecimals', { typed: typedText })
    const current = line.currentUnitPrice
    if (current && !more(current, wire))
      return t('credit.fault.priceNotLower', { typed: typedText, current: priceText(current) })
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

  const filled = lines
    .map((line) => ({ invoiceLineId: line.id, entered: (typed[slot(line.id)] ?? '').trim() }))
    .filter((line) => line.entered !== '')
    .map(({ invoiceLineId, entered }) => ({ invoiceLineId, value: numberOf(entered) ?? entered }))
  const body = (): CreditNoteInput => ({
    issueDate,
    kind,
    lines: filled.map(({ invoiceLineId, value }) =>
      kind === 'return' ? { invoiceLineId, quantity: value } : { invoiceLineId, newUnitPrice: value },
    ),
  })
  // Asked only of what a save would take: a line the server would refuse has no amount.
  const preview = useCreditPreview(invoice.id, issueDate && filled.length > 0 && faultsOf(source).length === 0 ? body() : null)
  const noVat = invoice.isVatPayer === false ? t('form.noVat.total.closed') : undefined
  const totalLabel: MessageKey = noVat ? 'form.line.total' : 'credit.total'

  async function onSave(post = false) {
    setError(null)
    const sound = check(source)
    if (!issueDate) {
      setError({ text: intl.formatMessage(message('form.required'), { fields: intl.formatMessage(message('form.field.issueDate')) }) })
      return
    }
    if (filled.length === 0) {
      setError({ text: intl.formatMessage(message(kind === 'return' ? 'credit.required.return' : 'credit.required.price')) })
      return
    }
    if (!sound) return
    const input = body()
    setBusy(true)
    try {
      const note = await keys.run(`credit:${invoice.id}:${JSON.stringify(input)}`, (key) => createCreditNote(invoice.id, input, key))
      onCreated(note.id, post)
    } catch (cause) {
      const now =
        cause instanceof ProblemError && FIGURES.includes(cause.code ?? '')
          ? await getInvoice(invoice.id).catch(() => null)
          : null
      if (now) setFresh(now)
      // The newer figures say which lines and why; where they do not, the refusal's own sentence does.
      if (!now || check(now)) {
        const said = inSentence(reason(cause), (text) => saveFailure(intl, text))
        // The server counts the lines it was sent; the table numbers them as the invoice does.
        const refused = priceLines(cause)?.flatMap(({ line, price }) => {
          const row = lines.find((one) => one.id === input.lines[line]?.invoiceLineId)
          return row && cause instanceof ProblemError
            ? [{ id: row.id, item: t('lineRefusal.item', { line: row.lineNo, reason: reason(onePrice(cause, price)).text }) }]
            : []
        })
        setError(refused ? { ...said, items: refused.map(({ item }) => item), lineIds: refused.map(({ id }) => id) } : said)
      }
      setBusy(false)
    }
  }

  /** A click on a listed line closes the message and goes to that line. */
  function goToListed(index: number) {
    const lineId = error?.lineIds?.[index]
    if (!lineId) return
    setError(null)
    setGoTo({ lineId })
  }

  const title = intl.formatMessage(message('credit.title'), { number: invoice.number })
  const column = intl.formatMessage(message(kind === 'return' ? 'credit.line.returnQuantity' : 'credit.line.newPrice'))
  // A phone's card of a return: the name, what was sold, its price with VAT and the one field (ERPCO-1009).
  const short = phone && kind === 'return'
  const vatPayer = invoice.isVatPayer !== false
  const priceColumn = intl.formatMessage(message(vatPayer ? 'pickPrice.withVat' : 'credit.line.invoicePrice'))
  /** What one costs the buyer before the line's discount, which is said after it as on a folded line of the sale. */
  const buyerPrice = (line: InvoiceLine) => {
    const net = line.currentUnitPrice ?? line.unitPrice
    const gross = vatPayer ? priceWithVat(net, line.vatPercent) : null
    const off = trimZeros(line.discountPercent)
    return `${gross === null ? priceText(net) : formatAmount(gross, format)}${/[1-9]/.test(off) ? `, −${formatPercent(off, format)}` : ''}`
  }

  const close = () => (changed ? setLeaving(true) : onBack())

  useDocumentKeys(form, {
    postClose: mayPost
      ? () => {
          if (!busy) void onSave(true)
        }
      : undefined,
    save: () => {
      if (!busy) void onSave()
    },
    close,
  })

  return (
    <section className="records document" aria-busy={busy} ref={form}>
      <DocumentHeading title={title} unsaved={changed} />

      <div className="journal-toolbar list-toolbar" role="toolbar" aria-label={title}>
        <span className="document-primary">
          {/* A phone's lines are cards, so the sum stands with Save at the foot of the screen (ERPCO-804). */}
          {phone && (
            <span className="bar-total">
              <span>{t(totalLabel)}</span>
              <span>{preview ? <MoneyText amount={preview.gross} currency={preview.currency} /> : t('sales.missing')}</span>
            </span>
          )}
          {mayPost && (
            <FormButton
              text={intl.formatMessage(message('journal.action.post'))}
              shortcut="postClose"
              primary
              busy={busy}
              onClick={() => void onSave(true)}
            />
          )}
          <FormButton
            text={intl.formatMessage(message('form.action.save'))}
            shortcut="save"
            primary={!mayPost}
            busy={busy}
            onClick={() => void onSave()}
          />
        </span>
        <span className="journal-toolbar-end">
          <FormButton text={intl.formatMessage(message('form.close'))} shortcut="close" onClick={close} />
        </span>
      </div>

      <EmployeeDialogs choice={employee} warehouseId={invoice.warehouseId} />
      {leaving && <LeaveDialog onLeave={onBack} onStay={() => setLeaving(false)} />}
      {error && (
        <ConfirmDialog
          title={intl.formatMessage(message('dialog.error'))}
          message={<ProblemText said={error} onItem={error.lineIds ? goToListed : undefined} />}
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
                {!short && <th>{intl.formatMessage(message('form.line.unit'))}</th>}
                <th className="amount">{intl.formatMessage(message('credit.line.invoiced'))}</th>
                {short ? (
                  <th className="amount">{priceColumn}</th>
                ) : (
                  <>
                    <th className="amount">{intl.formatMessage(message('credit.line.invoicePrice'))}</th>
                    <th className="amount">{intl.formatMessage(message('credit.line.creditable'))}</th>
                    <th className="amount">{intl.formatMessage(message('credit.line.currentPrice'))}</th>
                  </>
                )}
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
                  {short ? (
                    <>
                      <td className="amount" data-label={intl.formatMessage(message('credit.line.invoiced'))}>
                        {formatTrimmedQuantity(line.quantity, format)} {line.unitCode ? unitName(intl, line.unitCode) : ''}
                      </td>
                      <td className="amount" data-label={priceColumn}>
                        {buyerPrice(line)}
                      </td>
                    </>
                  ) : (
                    <>
                      <td data-label={intl.formatMessage(message('form.line.unit'))}>
                        {line.unitCode ? unitName(intl, line.unitCode) : ''}
                      </td>
                      <td className="amount" data-label={intl.formatMessage(message('credit.line.invoiced'))}>
                        {formatTrimmedQuantity(line.quantity, format)}
                      </td>
                      <td className="amount" data-label={intl.formatMessage(message('credit.line.invoicePrice'))}>
                        {priceText(line.unitPrice)}
                      </td>
                      {/* Both are the server's, from posted credit notes only: what a save can still take, at which price. */}
                      <td className="amount" data-label={intl.formatMessage(message('credit.line.creditable'))}>
                        {line.creditableQuantity ? formatTrimmedQuantity(line.creditableQuantity, format) : ''}
                      </td>
                      <td className="amount" data-label={intl.formatMessage(message('credit.line.currentPrice'))}>
                        {line.currentUnitPrice ? priceText(line.currentUnitPrice) : ''}
                      </td>
                    </>
                  )}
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
      <DocumentTotals
        totals={preview}
        currency={preview?.currency ?? null}
        vatPercent={preview ? sharedPercent(preview.lines, (line) => line) : null}
        noVat={noVat}
        grossLabel="credit.total"
      />
      {kind === 'return' && lines.length < source.lines.length && (
        <p className="muted">{intl.formatMessage(message('credit.goodsOnly'))}</p>
      )}
    </section>
  )
}
