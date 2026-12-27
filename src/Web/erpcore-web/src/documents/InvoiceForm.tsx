import { useEffect, useId, useRef, useState } from 'react'
import { useIntl } from 'react-intl'
import { MoneyText, useDisplayFormat } from '../i18n/displayFormat'
import { formatDate } from '../i18n/format'
import { moveFocus } from '../components/arrowKeys'
import { ForbiddenError } from '../auth/apiFetch'
import { useAuth } from '../auth/AuthProvider'
import { usePhone } from '../components/usePhone'
import { can, onlyWarehouse } from '../auth/session'
import { saveBlob } from '../download'
import { message } from '../i18n/locale'
import { normalizeDecimal } from '../metadata/fields'
import { MarkConfirm } from '../journal/MarkConfirm'
import { PostConfirm } from '../journal/PostConfirm'
import type { PostedLines } from '../journal/PostLines'
import { useMemberNames } from '../journal/useMemberNames'
import { useRecordNames } from '../metadata/useRecordNames'
import {
  createInvoice,
  downloadDraftPreview,
  downloadInvoicePdf,
  getInvoice,
  listWarehouses,
  markInvoice,
  postInvoice,
  updateInvoice,
  type InvoiceDetail,
  type WarehouseName,
} from '../sales/api'
import { ActionKeys } from '../sales/actionKeys'
import { useVatPayerToday } from '../sales/useVatPayerToday'
import { useUnsavedChanges } from '../unsaved'
import { useSeries } from '../series/useSeries'
import { AvailabilityWarning } from './AvailabilityWarning'
import { CommentField } from './CommentField'
import { ConfirmDialog, type ConfirmDetail } from '../components/ConfirmDialog'
import { LeaveDialog } from '../components/LeaveDialog'
import { CreditNoteForm } from './CreditNoteForm'
import { DocumentHeading, useDocumentKeys } from './DocumentChrome'
import { DocumentLines, DocumentTotals, sharedPercent } from './DocumentLines'
import { DocumentStructureDialog } from './DocumentStructureDialog'
import { InvoiceToolbar } from './InvoiceToolbar'
import { MovementsDialog } from './MovementsDialog'
import { PaymentDialog } from './PaymentDialog'
import { RefundDialog } from './RefundDialog'
import { PaymentStateLine, isNegative, usePaymentState } from './PaymentState'
import { ReferenceSelect } from './ReferenceSelect'
import { postRefusal } from './postRefusal'
import { refusedAt, refusedLine, type Refused } from './refusedAt'
import {
  blankDraft,
  draftOf,
  inputOf,
  isBlankLine,
  missingFields,
  snapshot,
  unitOfLine,
  type Draft,
  type LineDraft,
} from './draft'
import { useCompanyToday, useOwnDayOnly } from '../today'
import { EmployeeBar, EmployeeDialogs, EmployeeSelect } from '../employees/EmployeePicker'
import { useEmployeeChoice } from '../employees/useEmployeeChoice'
import { useSoldBy } from './useSoldBy'
import { FIELD_LABELS } from './fieldLabels'
import { PdfScreen } from './PdfScreen'
import { PendingField } from './PendingField'
import { priceListOf, withPriceList } from './priceList'
import { PriceListField } from './PriceListField'
import { usePriceList } from './usePriceList'
import { useFailureText } from './useFailureText'
import { useUnmarkRefusal } from './useUnmarkRefusal'
import { ProblemText } from '../components/ProblemText'
import { inSentence, type Said } from '../i18n/useProblemTitle'
import { useHeldForDraft, useUsedFromOrder } from './useInvoiceMoney'
import { usePreview } from './usePreview'
import { WarehouseSelect } from './WarehouseSelect'
import { LoadError, LockedNotice, Skeleton, saveFailure } from '../components/states'
import { usePrintForm, type Paper } from './usePrintForm'

type Tab = 'products' | 'extra'
type Confirm = null | 'leave' | 'openOrder' | 'mark' | 'post' | 'postClose'

/** How long the non-blocking "saved" notice stays on screen. */
const NOTICE_TIME = 5000

type Props = {
  /** The stored document to open; null starts a new draft. */
  id: string | null
  /** A stored invoice whose values fill a new draft (Kopyala). */
  copyOf?: string | null
  /** Opens this panel at once: Qaytarmalar's Yarat chooses the invoice, then lands on its credit note form. */
  startPanel?: 'creditNote'
  onClose: () => void
  /** Shows the order this invoice was made from. */
  onOpenOrder?: (id: string) => void
  /** Shows the company's tax settings, from the note that says why there is no VAT. */
  onOpenVatSettings?: () => void
}

/** Loads the document, then hands it to the editor; a new draft needs no load. */
export function InvoiceForm({ id, copyOf = null, startPanel, onClose, onOpenOrder, onOpenVatSettings }: Props) {
  const intl = useIntl()
  // A credit note made from this invoice opens in its place.
  const [opened, setOpened] = useState<string | null>(null)
  const documentId = opened ?? id
  const source = documentId ?? copyOf
  const [loaded, setLoaded] = useState<{ source: string; detail: InvoiceDetail } | null>(null)
  const [failed, setFailed] = useState<{ source: string; reason: string; cause: unknown } | null>(null)
  const [attempt, setAttempt] = useState(0)

  useEffect(() => {
    if (!source) return
    const abort = new AbortController()
    getInvoice(source, abort.signal).then(
      (detail) => !abort.signal.aborted && setLoaded({ source, detail }),
      (cause: unknown) => {
        if (abort.signal.aborted) return
        const reason = cause instanceof ForbiddenError ? intl.formatMessage(message('sales.forbidden')) : String(cause instanceof Error ? cause.message : cause)
        setFailed({ source, reason, cause })
      },
    )
    return () => abort.abort()
    // The message reads the locale; a language change must not reload the document.
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [source, attempt])

  if (source && failed?.source === source) {
    return (
      <section className="records document">
        <button type="button" className="journal-button" onClick={onClose}>
          {intl.formatMessage(message('form.close'))}
        </button>
        <LoadError
          text={intl.formatMessage(message('form.loadFailed'), { reason: failed.reason })}
          cause={failed.cause}
          onRetry={() => {
            setFailed(null)
            setAttempt((previous) => previous + 1)
          }}
        />
      </section>
    )
  }
  if (source && loaded?.source !== source) {
    return (
      <Skeleton />
    )
  }
  const detail = loaded?.detail ?? null
  return (
    <InvoiceEditor
      key={source ?? 'new'}
      initial={documentId ? detail : null}
      copyOf={documentId ? null : detail}
      // Only the document that was chosen opens on the panel; the credit note it makes opens as itself.
      startPanel={opened ? undefined : startPanel}
      onClose={onClose}
      onOpen={setOpened}
      onOpenOrder={onOpenOrder}
      onOpenVatSettings={onOpenVatSettings}
    />
  )
}

function InvoiceEditor({
  initial,
  copyOf,
  startPanel,
  onClose,
  onOpen,
  onOpenOrder,
  onOpenVatSettings,
}: {
  initial: InvoiceDetail | null
  copyOf: InvoiceDetail | null
  startPanel?: 'creditNote'
  onClose: () => void
  /** Shows another stored document in this one's place. */
  onOpen: (id: string) => void
  onOpenOrder?: (id: string) => void
  onOpenVatSettings?: () => void
}) {
  const intl = useIntl()
  const tabIds = useId()
  const format = useDisplayFormat()
  const form = useRef<HTMLElement>(null)
  const reason = useFailureText()
  const unmarkRefusal = useUnmarkRefusal()
  const missing = intl.formatMessage(message('sales.missing'))

  const [detail, setDetail] = useState<InvoiceDetail | null>(initial)
  const { user } = useAuth()
  const ownShop = onlyWarehouse(user)
  const [draft, setDraft] = useState<Draft>(() => (initial ? draftOf(initial) : copyOf ? draftOf(copyOf, false) : blankDraft('', ownShop)))
  // The values as last saved; a copy starts unsaved, so it counts as changed from the first moment.
  const [saved, setSaved] = useState<string>(() => (initial ? snapshot(draftOf(initial)) : snapshot(blankDraft('', ownShop))))
  // A new invoice or a copy gets the company's date when the server answers: a typed date stays, and the form is not marked changed.
  const companyToday = useCompanyToday((today) => {
    if (initial || !today) return
    setDraft((current) => ({ ...current, issueDate: current.issueDate || today, saleDate: current.saleDate || today }))
    setSaved((current) =>
      withPriceList(current, '') === snapshot(blankDraft('', ownShop))
        ? withPriceList(snapshot(blankDraft(today, ownShop)), priceListOf(current))
        : current,
    )
  })
  const ownDay = useOwnDayOnly(companyToday)
  const [tab, setTab] = useState<Tab>('products')
  const [confirm, setConfirm] = useState<Confirm>(null)
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState<Said | null>(null)
  const [refused, setRefused] = useState<Refused | null>(null)
  const [notice, setNotice] = useState<string | null>(null)
  const [warehouses, setWarehouses] = useState<WarehouseName[]>([])
  const [keys] = useState(() => new ActionKeys())
  const [panel, setPanel] = useState<null | 'payment' | 'refund' | 'movements' | 'creditNote' | 'structure'>(
    startPanel ?? null,
  )
  /** The PDF a phone has open over the form (GH #895): the posted document's, or the draft's preview. */
  const [showing, setShowing] = useState<null | { what: 'posted' | 'draft'; paper: Paper }>(null)
  const printForm = usePrintForm()
  const phone = usePhone()

  // A posted document and a credit note are closed to edits for everyone.
  const closed = detail !== null && (detail.status === 'posted' || detail.kind === 'credit_note')
  // Without sales.write the server refuses a save and a mark: a draft opens locked too (GH #1178).
  const mayWrite = can(user, 'sales.write')
  const readOnly = closed || !mayWrite
  const { book } = useSeries(readOnly ? [] : draft.lines.map((line) => line.productId))
  const changed = snapshot(draft) !== saved
  useUnsavedChanges(changed && !readOnly)
  // A credit note corrects its invoice's prices and has no list of its own.
  const creditNote = detail?.kind === 'credit_note'
  const prices = usePriceList({
    draft,
    setDraft,
    setSaved,
    editable: !readOnly,
    isNew: initial === null && copyOf === null && detail === null,
    savedName: (detail ?? copyOf)?.priceListName,
  })
  const posted = detail?.status === 'posted'
  // Counts the payments recorded here, so the line under the totals asks again.
  const [payments, setPayments] = useState(0)
  // A credit note owes nothing of its own, and payments are a permission of their own.
  const paymentState = usePaymentState(
    posted && detail.kind === 'invoice' && can(user, 'payments.read') ? detail.id : null,
    payments,
  )
  // Money taken in advance on the order this invoice was made from. The server leaves it out without payments.read.
  const heldForDraft = useHeldForDraft(detail)
  const usedFromOrder = useUsedFromOrder(
    posted && detail.kind === 'invoice' && can(user, 'payments.read') ? (detail.orderId ?? null) : null,
    detail?.id,
    payments,
  )
  // The balance that owes the buyer, and only for a member who may give the money back (GH #95).
  const owedBack =
    paymentState && 'receivable' in paymentState && can(user, 'payments.refund') && isNegative(paymentState.receivable.outstanding)
      ? paymentState.receivable
      : null
  // A saved credit note cannot be changed, but its draft is still posted from here.
  const creditDraft = detail?.kind === 'credit_note' && !posted
  const mayReprice = can(user, 'sales.credit_price')
  // Posting is a right of its own, which sales.write does not carry (GH #1182). A credit note also asks for sales.credit
  // (GH #1204), and a price note for the same right as making one: without them the post buttons are not offered.
  const creditRefused = creditDraft && (!can(user, 'sales.credit') || (detail.creditKind === 'price' && !mayReprice))
  const mayPost = can(user, 'sales.post') && !creditRefused
  // A service is corrected by its price only, so without the right there is nothing to credit on an invoice of services.
  const mayCredit = mayReprice || (detail?.lines.some((line) => line.productKind !== 'service') ?? true)
  // A member who cannot make a credit note is told who can (GH #1005).
  const lockedReason = intl.formatMessage(
    message(creditDraft ? 'form.readonly.creditDraft' : can(user, 'sales.credit') ? 'form.readonly' : 'form.readonly.noCredit'),
  )
  const marked = detail?.status === 'draft' && detail.markedForDeletion === true
  // The employee is chosen where the document can be posted from (ERPCO-548).
  const postable = !posted && !marked && mayPost
  const employee = useEmployeeChoice(postable)
  const soldBy = useSoldBy(detail?.kind === 'credit_note' ? (detail.correctsInvoiceId ?? null) : null)
  // A stored, unchanged document shows its own amounts; anything typed since is priced by the server.
  const live = !readOnly && (detail === null || changed)
  const preview = usePreview(draft, live)
  // A stored document says itself whether it carries VAT. A new one follows today's status until its lines are priced for its date.
  const payerToday = useVatPayerToday(initial === null)
  const vatFree = !((live ? (preview.payer ?? detail?.isVatPayer) : detail?.isVatPayer) ?? payerToday ?? true)
  const noVat = vatFree
    ? intl.formatMessage(message(closed ? 'form.noVat.total.closed' : 'form.noVat.total'))
    : undefined

  useEffect(() => {
    const abort = new AbortController()
    listWarehouses(abort.signal).then(
      (list) => !abort.signal.aborted && setWarehouses(list),
      () => undefined,
    )
    return () => abort.abort()
  }, [])

  useEffect(() => {
    if (!notice) return
    const timer = setTimeout(() => setNotice(null), NOTICE_TIME)
    return () => clearTimeout(timer)
  }, [notice])

  function edit(patch: Partial<Draft>) {
    setNotice(null)
    setRefused(null)
    setDraft((current) => ({ ...current, ...patch }))
  }

  // A draft carries no buyer name (it is written at posting), so a reopened one is looked up.
  const names = useRecordNames('customer', draft.customerLabel === '' ? [draft.customerId] : [])

  function show(next: InvoiceDetail): Draft {
    setDetail(next)
    const fresh = draftOf(next)
    // The name already on screen stays while the customer is the same.
    if (fresh.customerLabel === '' && fresh.customerId === draft.customerId) fresh.customerLabel = draft.customerLabel
    setDraft(fresh)
    setSaved(snapshot(fresh))
    prices.settled()
    return fresh
  }

  /** Names what is missing before anything is sent; true when the draft can be saved. */
  function complete(): boolean {
    const gaps = missingFields(draft, book)
    if (gaps.length === 0) return true
    const fields = gaps.map((gap) => {
      const field = intl.formatMessage(message(FIELD_LABELS[gap.field]))
      return gap.line === undefined ? field : intl.formatMessage(message('form.required.line'), { field, line: gap.line })
    })
    setNotice(null)
    setError({ text: intl.formatMessage(message('form.required'), { fields: fields.join(', ') }) })
    return false
  }

  /** Asks before posting; an incomplete draft is told what it lacks instead. */
  function ask(action: 'post' | 'postClose') {
    setError(null)
    if ((!detail || changed) && !complete()) return
    setConfirm(action)
  }

  /** Writes the form: a create (POST) for a new draft, an update (PUT with the version) for a stored one. */
  async function save(): Promise<{ next: InvoiceDetail; shown: Draft }> {
    const input = inputOf(draft, detail?.version, book)
    const next = detail
      ? await updateInvoice(detail.id, input)
      : await keys.run(`create:${JSON.stringify(input)}`, (key) => createInvoice(input, key))
    return { next, shown: show(next) }
  }

  /** A refused save: the message, and the mark on what it points at. */
  function saveRefused(cause: unknown) {
    const at = refusedAt(cause, draft)
    setRefused(at)
    setError(inSentence(reason(cause), (said) => saveFailure(intl, said, refusedLine(at))))
  }

  async function onSave() {
    setError(null)
    setRefused(null)
    if (!complete()) return
    setBusy(true)
    try {
      await save()
      setNotice(intl.formatMessage(message('form.saved')))
    } catch (cause) {
      saveRefused(cause)
    } finally {
      setBusy(false)
    }
  }

  async function onPost(close: boolean) {
    setConfirm(null)
    setError(null)
    setRefused(null)
    if ((!detail || changed) && !complete()) return
    setBusy(true)
    let target: InvoiceDetail | null = detail
    // The rows on screen, which the answer to a save replaces.
    let shown = draft
    try {
      if (!target || changed) ({ next: target, shown } = await save())
    } catch (cause) {
      saveRefused(cause)
      setBusy(false)
      return
    }
    const { id, version } = target
    const { employeeId } = employee
    try {
      // Another name is another request: it must not meet the key of the refused or lost one.
      await keys.run(`post:${id}:${version}${employeeId ? `:${employeeId}` : ''}`, (key) => postInvoice(id, version, key, employeeId))
    } catch (cause) {
      if (employee.refused(cause)) {
        setBusy(false)
        return
      }
      const { said, refused } = postRefusal(intl, reason, cause, shown, can(user, 'inventory.write'))
      setRefused(refused)
      setError(said)
      setBusy(false)
      return
    }
    if (close) {
      onClose()
      return
    }
    // Posted from here on: the form turns read-only even if reading the number back fails.
    show({ ...target, status: 'posted' })
    try {
      show(await getInvoice(id))
    } catch (cause) {
      setError(inSentence(reason(cause), (said) => intl.formatMessage(message('form.loadFailed'), { reason: said })))
    } finally {
      setBusy(false)
    }
  }

  /** Marks the stored draft for deletion or takes the mark off, then shows what the server now holds. */
  async function onMark(value: boolean) {
    setConfirm(null)
    setError(null)
    if (!detail) return
    setBusy(true)
    try {
      await markInvoice(detail.id, value)
    } catch (cause) {
      const price = value ? null : unmarkRefusal(cause)
      const refused = reason(cause)
      setError(
        inSentence(price ? { ...refused, text: price } : refused, (said) =>
          intl.formatMessage(message('journal.mark.failed'), { reason: said }),
        ),
      )
      setBusy(false)
      return
    }
    try {
      show(await getInvoice(detail.id))
    } catch (cause) {
      setError(inSentence(reason(cause), (said) => intl.formatMessage(message('form.loadFailed'), { reason: said })))
    } finally {
      setBusy(false)
    }
  }

  async function onPrint() {
    if (!detail) return
    const paper = await printForm.choose(detail)
    if (!paper) return
    if (phone) {
      setError(null)
      setShowing({ what: 'posted', paper })
      return
    }
    setBusy(true)
    setError(null)
    try {
      const pdf = await downloadInvoicePdf(detail, undefined, paper.form)
      saveBlob(pdf.blob, pdf.fileName)
    } catch (cause) {
      setError(inSentence(reason(cause), (said) => intl.formatMessage(message('sales.pdf.failed'), { number: detail.number ?? missing, reason: said })))
    } finally {
      setBusy(false)
    }
  }

  async function onPreview() {
    if (!detail) return
    const paper = await printForm.choose(detail)
    if (!paper) return
    if (phone) {
      setError(null)
      setShowing({ what: 'draft', paper })
      return
    }
    setBusy(true)
    setError(null)
    try {
      const pdf = await downloadDraftPreview(detail, undefined, paper.form)
      saveBlob(pdf.blob, pdf.fileName)
    } catch (cause) {
      setError(inSentence(reason(cause), (said) => intl.formatMessage(message('form.previewError'), { reason: said })))
    } finally {
      setBusy(false)
    }
  }

  function leave() {
    if (changed && !readOnly) setConfirm('leave')
    else onClose()
  }

  const title = !detail
    ? intl.formatMessage(message('form.title.new'))
    : detail.number
      ? intl.formatMessage(message(detail.kind === 'credit_note' ? 'form.title.credit_note' : 'form.title.invoice'), {
          number: detail.number,
        })
      : intl.formatMessage(message(creditDraft ? 'form.title.creditDraft' : 'form.title.draft'))

  const amounts = (line: LineDraft) => (live ? (preview.priced?.lines.get(line.key) ?? null) : line.server)
  const totals = live ? preview.priced : detail
  const currency = (live ? preview.priced?.currency : detail?.currency) ?? null
  /** What the question about a mark says it is about; the post question takes its first rows too. */
  const facts: ConfirmDetail[] = [
    [intl.formatMessage(message('confirm.detail.document')), title],
    [intl.formatMessage(message('confirm.detail.date')), formatDate(draft.issueDate, format)],
    [intl.formatMessage(message('form.field.customer')), draft.customerLabel || names[draft.customerId]],
    [
      intl.formatMessage(message('confirm.detail.amount')),
      totals && currency ? <MoneyText amount={totals.gross} currency={currency} /> : null,
    ],
  ]
  // A price change moves no goods: its question names no warehouse and adds up no quantity (GH #968).
  const priceChange = detail?.kind === 'credit_note' && detail.creditKind === 'price'
  /** The question before posting: the warehouse, then every line that will be saved. The amount stands under the lines. */
  const postFacts: ConfirmDetail[] = [
    ...facts.slice(0, -1),
    [
      intl.formatMessage(message('form.field.warehouse')),
      priceChange ? null : warehouses.find((warehouse) => warehouse.id === draft.warehouseId)?.name,
    ],
    [intl.formatMessage(message('employee.label')), employee.name],
  ]
  const postLines = (): PostedLines => ({
    lines: draft.lines
      .filter((line) => !isBlankLine(line))
      .map((line) => ({
        key: line.key,
        name: line.productLabel,
        code: null,
        unit: unitOfLine(line),
        series: line.series?.name || null,
        quantity: normalizeDecimal(line.quantity.trim()),
        newPrice: line.server?.newUnitPrice ?? undefined,
        amount: amounts(line)?.gross ?? null,
      })),
    sale: { currency, total: totals?.gross ?? null, priceChange, vatFree },
  })
  const markedReason = intl.formatMessage(message('journal.reason.markedNoPost'))
  const status = posted ? 'posted' : marked ? 'marked' : 'draft'
  const statusText = intl.formatMessage(message(posted ? 'sales.status.posted' : marked ? 'journal.marked' : 'sales.status.draft'))
  const onlyDraft = intl.formatMessage(message('journal.reason.onlyDraft'))
  const postFirst = intl.formatMessage(message('journal.reason.postFirst'))
  const saveFirst = intl.formatMessage(message('structure.saveFirst'))
  const postOff = posted ? onlyDraft : marked ? markedReason : null
  // A mark is set on the stored document, so unsaved changes would be lost with the reload after it.
  const markOff = posted ? onlyDraft : !detail || changed ? saveFirst : null
  const members = useMemberNames(detail?.createdBy != null)
  const responsible = detail?.createdBy ? members.get(detail.createdBy) : undefined
  const orderId = detail?.orderId ?? null

  const tabs: [Tab, string][] = [
    ['products', intl.formatMessage(message('form.tab.products'), { n: draft.lines.length })],
    ['extra', intl.formatMessage(message('form.tab.extra'))],
  ]

  // The credit note has its own keys while it is shown in this form's place.
  useDocumentKeys(
    form,
    panel === 'creditNote'
      ? {}
      : {
          postClose: postOff || busy || !mayPost ? undefined : () => ask('postClose'),
          save: () => {
            if (!readOnly && !busy) void onSave()
          },
          close: leave,
        },
  )

  if (panel === 'creditNote' && detail) {
    // A return started from the Returns list has no invoice to go back to: closing it closes this form too (GH #819).
    const back = startPanel === 'creditNote' ? onClose : () => setPanel(null)
    return <CreditNoteForm invoice={detail} keys={keys} onBack={back} onCreated={onOpen} />
  }

  return (
    <section className="records document" aria-busy={busy} ref={form}>
      <DocumentHeading
        title={title}
        date={formatDate(draft.issueDate, format)}
        status={{ state: status, text: statusText }}
        unsaved={changed && !readOnly}
      />
      {/* The phone shows the line here, under the status; a wide screen shows it under the totals. The stylesheet hides one. */}
      {/* The phone shows one of the two: the band below says the same amount and carries the button. */}
      {paymentState && !owedBack && (
        <p className="paid-line paid-line-top">
          <PaymentStateLine state={paymentState} />
        </p>
      )}

      <InvoiceToolbar
        title={title}
        busy={busy}
        mayWrite={mayWrite}
        mayPost={mayPost}
        posted={posted}
        marked={marked}
        off={{
          post: postOff,
          save: posted ? onlyDraft : closed ? lockedReason : null,
          print: posted ? null : postFirst,
          preview: detail && !changed ? null : saveFirst,
          mark: markOff,
          create: !posted
            ? postFirst
            : detail.kind === 'credit_note'
              ? intl.formatMessage(message('form.basedOn.nothing'))
              : null,
          structure: detail ? null : saveFirst,
          movements: posted ? null : postFirst,
        }}
        above={postable ? <EmployeeBar choice={employee} warehouseId={draft.warehouseId} /> : undefined}
        // Only what the member's rights allow: the server refuses the rest on saving (GH #919).
        createItems={[
          ...(can(user, 'payments.write')
            ? [{ id: 'payment', label: 'payment.title' as const, onChoose: () => setPanel('payment') }]
            : []),
          ...(mayCredit && can(user, 'sales.credit')
            ? [{ id: 'creditNote', label: 'form.basedOn.creditNote' as const, onChoose: () => setPanel('creditNote') }]
            : []),
        ]}
        onPostClose={() => ask('postClose')}
        onPost={() => ask('post')}
        onSave={() => void onSave()}
        onPrint={() => void onPrint()}
        onPreview={() => void onPreview()}
        onMark={() => (marked ? void onMark(false) : setConfirm('mark'))}
        onStructure={() => setPanel('structure')}
        onMovements={() => setPanel('movements')}
        onClose={leave}
      />

      {postable && (
        <EmployeeDialogs
          choice={employee}
          warehouseId={draft.warehouseId}
          place={warehouses.find((warehouse) => warehouse.id === draft.warehouseId)?.name}
          title={creditNote ? 'employee.choose' : 'employee.choose.sale'}
        />
      )}
      {confirm === 'leave' && <LeaveDialog onLeave={onClose} onStay={() => setConfirm(null)} />}
      {confirm === 'openOrder' && orderId && (
        <LeaveDialog onLeave={() => onOpenOrder?.(orderId)} onStay={() => setConfirm(null)} />
      )}
      {showing && detail && (
        <PdfScreen
          title={title}
          sendable={showing.what === 'posted'}
          load={(signal) =>
            (showing.what === 'posted' ? downloadInvoicePdf : downloadDraftPreview)(detail, signal, showing.paper.form)
          }
          failureText={(cause) => (
            <ProblemText
              said={inSentence(reason(cause), (said) =>
                showing.what === 'posted'
                  ? intl.formatMessage(message('sales.pdf.failed'), { number: detail.number ?? missing, reason: said })
                  : intl.formatMessage(message('form.previewError'), { reason: said }),
              )}
            />
          )}
          onClose={() => setShowing(null)}
        />
      )}
      {printForm.question}
      {confirm === 'mark' && <MarkConfirm details={facts} onConfirm={() => void onMark(true)} onCancel={() => setConfirm(null)} />}
      {(confirm === 'post' || confirm === 'postClose') && (
        <PostConfirm
          details={postFacts}
          lines={postLines()}
          notice={noVat && <p className="muted">{noVat}</p>}
          // Nothing is made from a credit note, so its question promises no correction.
          consequence={detail?.kind === 'credit_note' ? 'journal.post.confirm.creditNote' : 'journal.post.confirm'}
          onConfirm={() => void onPost(confirm === 'postClose')}
          onCancel={() => setConfirm(null)}
        />
      )}
      {error && (
        <ConfirmDialog
          title={intl.formatMessage(message('dialog.error'))}
          message={<ProblemText said={error} />}
          cancelLabel={intl.formatMessage(message('dialog.ok'))}
          onCancel={() => setError(null)}
        />
      )}
      {notice && (
        <p role="status" className="toast">
          {notice}
        </p>
      )}
      {/* A posted credit note is corrected by nothing of its own, so it says nothing about a correction. */}
      {closed && !(posted && detail.kind === 'credit_note') && <LockedNotice>{lockedReason}</LockedNotice>}
      {owedBack && (
        <div className="state-banner refund-band">
          <span>
            {intl.formatMessage(message('payment.state.owed'))} <strong>
              <MoneyText amount={owedBack.outstanding.slice(1)} currency={owedBack.currency} />
            </strong>
          </span>
          <button type="button" className="journal-button primary" onClick={() => setPanel('refund')}>
            {intl.formatMessage(message('refund.title'))}
          </button>
        </div>
      )}
      {/* The server compares the stored draft, so the warning waits while what is on screen differs from it. */}
      {detail && detail.kind === 'invoice' && detail.status === 'draft' && !changed && (
        <AvailabilityWarning
          invoiceId={detail.id}
          unitOf={(productId) => {
            const line = draft.lines.find((row) => row.productId === productId)
            return line ? unitOfLine(line) : null
          }}
        />
      )}
      {panel === 'payment' && detail && (
        <PaymentDialog
          invoiceId={detail.id}
          warehouseId={detail.warehouseId}
          keys={keys}
          // A lost or refused answer can leave the balance old (the money arrived, or someone else paid): read it again.
          onClose={() => {
            setPanel(null)
            setPayments((previous) => previous + 1)
          }}
          onPaid={() => {
            setPanel(null)
            setPayments((previous) => previous + 1)
            setNotice(intl.formatMessage(message('payment.saved')))
          }}
        />
      )}
      {panel === 'refund' && detail && (
        <RefundDialog
          invoiceId={detail.id}
          warehouseId={detail.warehouseId}
          keys={keys}
          // As with a payment: a lost or refused answer can leave the balance old.
          onClose={() => {
            setPanel(null)
            setPayments((previous) => previous + 1)
          }}
          onRefunded={() => {
            setPanel(null)
            setPayments((previous) => previous + 1)
            setNotice(intl.formatMessage(message('refund.saved')))
          }}
        />
      )}
      {panel === 'structure' && detail && (
        <DocumentStructureDialog
          start={{ kind: detail.kind === 'credit_note' ? 'credit_note' : 'invoice', id: detail.id }}
          onClose={() => setPanel(null)}
        />
      )}
      {panel === 'movements' && detail && (
        <MovementsDialog
          sourceType={detail.kind === 'credit_note' ? 'sales.credit_note' : 'sales.invoice'}
          sourceId={detail.id}
          onClose={() => setPanel(null)}
        />
      )}

      {/* What is on its way replaces the draft when it is answered, so nothing is edited meanwhile. The tabs stay usable. */}
      <fieldset className="form-body" disabled={busy}>
        <div className="document-fields invoice-header">
          {!detail || detail.status === 'draft' ? (
            <PendingField className="field-number" label={intl.formatMessage(message('form.field.number'))} />
          ) : (
            <label className="field-number">
              {intl.formatMessage(message('form.field.number'))}
              <input type="text" readOnly value={detail.number ?? missing} />
            </label>
          )}
          <label className="field-wide">
            {intl.formatMessage(message('form.field.customer'))}
            <ReferenceSelect
              entity="customer"
              ariaLabel={intl.formatMessage(message('form.field.customer'))}
              value={draft.customerId}
              label={draft.customerLabel || names[draft.customerId] || ''}
              // An invoice made from an order keeps the order's customer; the server refuses another.
              disabled={readOnly || orderId !== null}
              onChange={(customerId, customerLabel) => edit({ customerId, customerLabel })}
            />
          </label>
          <label>
            {intl.formatMessage(message('form.field.issueDate'))}
            <input
              type="date"
              {...ownDay}
              value={draft.issueDate}
              disabled={readOnly}
              aria-invalid={refused?.field === 'date' || undefined}
              onChange={(event) => {
                prices.dateChanged()
                edit({ issueDate: event.target.value })
              }} />
          </label>
          <label>
            {intl.formatMessage(message('form.field.warehouse'))}
            <WarehouseSelect
              ariaLabel={intl.formatMessage(message('form.field.warehouse'))}
              value={draft.warehouseId}
              label={warehouses.find((warehouse) => warehouse.id === draft.warehouseId)?.name ?? ''}
              disabled={readOnly}
              onChange={(warehouseId, name) => {
                // One created in the selection window is not in the list loaded with the form.
                if (warehouseId) {
                  setWarehouses((list) => (list.some((w) => w.id === warehouseId) ? list : [...list, { id: warehouseId, name }]))
                }
                edit({ warehouseId })
              }}
            />
          </label>
          <label>
            {intl.formatMessage(message('form.field.saleDate'))}
            <input type="date" {...ownDay} value={draft.saleDate} disabled={readOnly} onChange={(event) => edit({ saleDate: event.target.value })} />
          </label>
          {!creditNote && <PriceListField prices={prices} />}
          {postable && !phone && <EmployeeSelect choice={employee} warehouseId={draft.warehouseId} />}
          {posted && detail.employeeName && (
            <label>
              {intl.formatMessage(message('employee.label'))}
              <input type="text" readOnly value={detail.employeeName} />
            </label>
          )}
          {soldBy && (
            <label>
              {intl.formatMessage(message('employee.soldBy'))}
              <input type="text" readOnly value={soldBy} />
            </label>
          )}
          {orderId && onOpenOrder && (
            <div>
              <span>{intl.formatMessage(message('form.field.order'))}</span>
              <span className="order-link">
                {detail?.orderNumber && <span>{detail.orderNumber}</span>}
                <button
                  type="button"
                  className="journal-button"
                  onClick={() => (changed && !readOnly ? setConfirm('openOrder') : onOpenOrder(orderId))}
                >
                  {intl.formatMessage(message('form.order.open'))}
                </button>
              </span>
            </div>
          )}
          {currency && (
            <label>
              {intl.formatMessage(message('form.field.currency'))}
              <input type="text" readOnly value={currency} />
            </label>
          )}
          {responsible && (
            <label className="field-wide">
              {intl.formatMessage(message('form.field.responsible'))}
              <input type="text" readOnly value={responsible} />
            </label>
          )}
        </div>
      </fieldset>

      <div role="tablist" className="document-tabs" aria-label={intl.formatMessage(message('form.tabs'))} onKeyDown={(event) => moveFocus(event, 'horizontal')}>
        {tabs.map(([id, text]) => (
          <button
            key={id}
            type="button"
            role="tab"
            id={`${tabIds}tab-${id}`}
            aria-selected={tab === id}
            aria-controls={`${tabIds}panel-${id}`}
            tabIndex={tab === id ? 0 : -1}
            onClick={() => setTab(id)}
          >
            {text}
          </button>
        ))}
      </div>

      <fieldset className="form-body" disabled={busy}>
        {tab === 'products' && (
          <div role="tabpanel" id={`${tabIds}panel-products`} aria-labelledby={`${tabIds}tab-products`}>
            {vatFree && !closed && (
              <p className="state-locked">
                <strong>{intl.formatMessage(message('form.noVat.lead'))}</strong> {intl.formatMessage(message('form.noVat.why'))}
                {onOpenVatSettings && can(user, 'identity.company.manage') && (
                  <>
                    {' '}
                    {intl.formatMessage(message('form.noVat.change'))}{' '}
                    <button type="button" className="link-button" onClick={onOpenVatSettings}>
                      {`${intl.formatMessage(message('nav.item.company'))} → ${intl.formatMessage(message('settings.tab.tax'))}`}
                    </button>
                  </>
                )}
              </p>
            )}
            <DocumentLines
              lines={draft.lines}
              amounts={amounts}
              totals={totals}
              currency={currency}
              readOnly={readOnly}
              refused={refused}
              vatFree={vatFree}
              onChange={(lines) => edit({ lines })}
              onProduct={prices.productChosen}
              priceHint={prices.hint}
              series={{ book, warehouseId: draft.warehouseId }}
            />
          </div>
        )}

        {tab === 'extra' && (
          <div role="tabpanel" id={`${tabIds}panel-extra`} aria-labelledby={`${tabIds}tab-extra`} className="document-fields">
            <label>
              {intl.formatMessage(message('form.field.dueDate'))}
              <input type="date" value={draft.dueDate} disabled={readOnly} onChange={(event) => edit({ dueDate: event.target.value })} />
            </label>
            <label>
              {intl.formatMessage(message('form.field.exemptionBasis'))}
              <input
                type="text"
                value={draft.exemptionBasis}
                disabled={readOnly}
                onChange={(event) => edit({ exemptionBasis: event.target.value })}
              />
            </label>
          </div>
        )}
      </fieldset>

      <div className="document-foot">
        {/* A credit note has no comment. */}
        {detail?.kind !== 'credit_note' && (
          <fieldset className="form-body" disabled={busy}>
            <CommentField value={draft.comment} disabled={readOnly} onChange={(comment) => edit({ comment })} />
          </fieldset>
        )}
        <DocumentTotals totals={totals} currency={currency} vatPercent={sharedPercent(draft.lines, amounts)} noVat={noVat}>
          {paymentState && (
            <>
              <dt className="paid-term">{intl.formatMessage(message('payment.state.label'))}</dt>
              <dd className="paid-line">
                <PaymentStateLine state={paymentState} />
              </dd>
            </>
          )}
          {usedFromOrder && currency && (
            <>
              <dt>{intl.formatMessage(message('order.money.fromHeld'))}</dt>
              <dd>
                <MoneyText amount={usedFromOrder} currency={currency} />
              </dd>
            </>
          )}
          {/* The stored draft's figures: they wait while what is on screen differs from it. */}
          {heldForDraft && currency && !changed && !marked && (
            <>
              <dt>{intl.formatMessage(message('order.money.fromHeld'))}</dt>
              <dd className="held-part">
                <MoneyText amount={`-${heldForDraft.from}`} currency={currency} />
              </dd>
              <dt>{intl.formatMessage(message('order.money.toPay'))}</dt>
              <dd>
                <MoneyText amount={heldForDraft.toPay} currency={currency} />
              </dd>
            </>
          )}
        </DocumentTotals>
      </div>
      {preview.failure && (
        <p role="status" className="muted">
          <ProblemText said={inSentence(preview.failure, (said) => intl.formatMessage(message('form.preview.failed'), { reason: said }))} />
        </p>
      )}
    </section>
  )
}
