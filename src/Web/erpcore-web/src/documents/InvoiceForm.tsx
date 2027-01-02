import { useEffect, useEffectEvent, useId, useRef, useState } from 'react'
import { flushSync } from 'react-dom'
import { useIntl } from 'react-intl'
import { MoneyText, useDisplayFormat } from '../i18n/displayFormat'
import { formatDate } from '../i18n/format'
import { moveFocus } from '../components/arrowKeys'
import { useAuth } from '../auth/AuthProvider'
import { usePhone } from '../components/usePhone'
import { can, isLimited, onlyWarehouse, ownWarehouses } from '../auth/session'
import { saveBlob } from '../download'
import { message, type MessageKey } from '../i18n/locale'
import { useReason } from '../i18n/useProblemTitle'
import { ProblemError } from '../metadata/api'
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
  draftShortage,
  saleShortage,
  updateInvoice,
  type InvoiceDetail,
  type WarehouseName,
} from '../sales/api'
import { answerLost } from '../sales/actionKeys'
import { buyerOfShop, retailBuyer, sellsOnCredit, type PostPayment, type RetailBuyer, offerRetailBuyer } from '../sales/retail'
import { useVatPayerToday } from '../sales/useVatPayerToday'
import { getReceivable } from '../sales/payments'
import type { OpeningAdvanceUse } from '../tills/api'
import { useUnsavedChanges } from '../unsaved'
import { useWindowState } from '../components/windowContext'
import { useDocumentName, useDocumentWindow } from '../components/documentWindows'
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
import { OldAdvanceDialog } from './OldAdvanceDialog'
import { OldAdvanceMoney } from './OldAdvanceMoney'
import { OrderMoneyTakeBack } from './OrderMoneyReverse'
import { PaidNotice } from './PaidNotice'
import { PaymentDialog } from './PaymentDialog'
import type { ReceiptOf } from './readReceipt'
import { RefundDialog } from './RefundDialog'
import { ReturnMoney } from './ReturnMoney'
import { PaymentStateLine, isNegative, isPositive, usePaymentState } from './PaymentState'
import { ReferenceSelect } from './ReferenceSelect'
import { closedNamed, keptAsDraft, postRefusal, shortCells, shortStockAdvice, withShortWords } from './postRefusal'
import { RetailPayDialog, type Change, type PayRefusal } from './RetailPayDialog'
import { useRecordNamed, useTotalChanged, type Named, type Unrecorded } from './namedSale'
import { leftOwed, paymentKey, payFigures, usePayRefusal, type PayFigures } from './retailPost'
import { RetailFix, RetailHint, RetailUnpaid } from './RetailNotes'
import { useRetailAdmin } from './useRetailAdmin'
import { useRetailBuyers, useShopChoice } from './useRetailBuyers'
import { above } from './useOrderMoney'
import { fieldFaults } from './lineSaid'
import { leftNow, refusedCells, shortMarks, stillRefused, withShorts, type Refused, type RefusedCell } from './refusedAt'
import {
  blankDraft,
  draftOf,
  inputOf,
  isBlankLine,
  missingFields,
  snapshot,
  unitOfLine,
  withShop,
  type Draft,
  type LineDraft,
} from './draft'
import { useCompanyToday, useOwnDayOnly } from '../today'
import { ClosedDateNotice } from './ClosedDateNotice'
import { ChevronDown, ChevronRight } from '../components/icons'
import { EmployeeBar, EmployeeDialogs, EmployeeSelect } from '../employees/EmployeePicker'
import { BarSum } from './BarSum'
import { useEmployeeChoice } from '../employees/useEmployeeChoice'
import { useCorrectedInvoice } from './useCorrectedInvoice'
import { PdfScreen } from './PdfScreen'
import { PendingField } from './PendingField'
import { priceListOf, withPriceList } from './priceList'
import { HeldPriceNotes } from './HeldPriceNotes'
import { PriceListField } from './PriceListField'
import { usePriceList } from './usePriceList'
import { useFailureText } from './useFailureText'
import { useUnmarkRefusal } from './useUnmarkRefusal'
import { ProblemText } from '../components/ProblemText'
import { documentProblems, gapId, missingCells, useDocumentProblems, type HeaderPlace } from './useDocumentProblems'
import { useAsked } from './useAsked'
import { useGoToField } from './useGoToField'
import { inSentence, type Said } from '../i18n/useProblemTitle'
import { useHeldForDraft, useUsedFromOrder } from './useInvoiceMoney'
import { useLiveShortage } from './useLiveShortage'
import { usePreview } from './usePreview'
import { WarehouseSelect } from './WarehouseSelect'
import { LoadError, LockedNotice, Skeleton, saveFailure } from '../components/states'
import { KeptStrips } from '../kept/KeptStrips'
import { keptSale, readKeptSale, storedIdOf } from '../kept/sale'
import { ownerOf, type KeptEntry } from '../kept/store'
import { useKeeping, useKeptForm } from '../kept/useKeptForm'
import { usePrintForm, type Paper } from './usePrintForm'

type Tab = 'products' | 'extra'
type Confirm = null | 'leave' | 'openOrder' | 'mark' | 'post' | 'postClose'
/** What the payment window of a retail invoice shows, as it was when it opened. */
type Paying = PayFigures & { close: boolean; named?: boolean }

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
  /** The entry kept on this device that the sale goes on with. */
  kept?: string | null
}

/** Loads the document, then hands it to the editor; a new draft needs no load. */
export function InvoiceForm({ id, copyOf = null, startPanel, onClose, onOpenOrder, onOpenVatSettings, kept = null }: Props) {
  const intl = useIntl()
  const [keptId, setKeptId] = useState(kept)
  // A credit note made from this invoice opens in its place.
  const [opened, setOpened] = useState<string | null>(null)
  // The note that "Təsdiqlə" on its own form saved: it opens on the posting question (ERPCO-1009).
  const [postOnOpen, setPostOnOpen] = useState<string | null>(null)
  // "New sale" after a payment leaves this window's document for an empty sale, each press a fresh one (ERPCO-993).
  const [next, setNext] = useState(0)
  const documentId = opened ?? (next ? null : id)
  const source = documentId ?? (next ? null : copyOf)
  const reasonOf = useReason('sales.forbidden')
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
        const reason = reasonOf(cause)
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
  // Without a source there is no document: what was read before belongs to the sale that was left.
  const detail = source ? (loaded?.detail ?? null) : null
  return (
    <InvoiceEditor
      key={source ?? `new-${next}`}
      initial={documentId ? detail : null}
      copyOf={documentId ? null : detail}
      // Only the document that was chosen opens on the panel; the credit note it makes opens as itself.
      startPanel={opened || next ? undefined : startPanel}
      onClose={onClose}
      startConfirm={documentId !== null && postOnOpen === documentId}
      keptId={keptId}
      onRestore={(entry) => {
        setKeptId(entry.id)
        setOpened(storedIdOf(entry))
        setNext((previous) => previous + 1)
      }}
      onOpen={(opening, post) => {
        setKeptId(null)
        setPostOnOpen(post ? opening : null)
        setOpened(opening)
      }}
      onNewSale={() => {
        setKeptId(null)
        setOpened(null)
        setNext((previous) => previous + 1)
      }}
      onOpenOrder={onOpenOrder}
      onOpenVatSettings={onOpenVatSettings}
    />
  )
}

/** The header's fields as the page has them, for the order of the box's lines. */
const HEADER_ORDER: HeaderPlace[] = ['customer', 'date', 'warehouse', 'saleDate', 'priceList']

/** The header fields an open sale on a phone folds into one row (ERPCO-1009). */
const FOLDED_HEAD: readonly string[] = ['date', 'warehouse', 'saleDate', 'priceList']
const FOLDED_HEAD_FIELDS = FOLDED_HEAD.map((field) => `[data-field="${field}"]`).join()

function InvoiceEditor({
  initial,
  copyOf,
  startPanel,
  startConfirm,
  onClose,
  onOpen,
  onNewSale,
  onOpenOrder,
  onOpenVatSettings,
  keptId,
  onRestore,
}: {
  keptId: string | null
  onRestore: (entry: KeptEntry) => void
  initial: InvoiceDetail | null
  copyOf: InvoiceDetail | null
  startPanel?: 'creditNote'
  /** The note was saved by "Təsdiqlə": the posting question is asked at once. */
  startConfirm: boolean
  onClose: () => void
  /** Shows another stored document in this one's place; `post` opens it on the posting question. */
  onOpen: (id: string, post?: boolean) => void
  onNewSale: () => void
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

  const { user } = useAuth()
  const [restored] = useState(() => {
    const data = readKeptSale(ownerOf(user), keptId)
    // A sale posted meanwhile is shown as it was recorded.
    return data && !data.asSaved && (data.serverId ?? null) === (initial?.id ?? null) && initial?.status !== 'posted' ? data : null
  })
  // With the version it was typed on, so a save over somebody else's change is refused as it would have been.
  const [detail, setDetail] = useState<InvoiceDetail | null>(() =>
    restored && initial ? { ...initial, version: restored.version! } : initial,
  )
  const ownShop = onlyWarehouse(user)
  const [draft, setDraft] = useState<Draft>(
    () => restored?.draft ?? (initial ? draftOf(initial) : copyOf ? draftOf(copyOf, false) : blankDraft('', ownShop)),
  )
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
  // Opened by a press, or held open because the cursor has been in one of its fields.
  const [headOpen, setHeadOpen] = useState(false)
  const [confirm, setConfirm] = useState<Confirm>(startConfirm ? 'post' : null)
  const [busy, setBusy] = useState(false)
  const goToField = useGoToField(form, busy)
  // `cells`: the field behind each short line a refused post lists, in the order of the list.
  const [error, setError] = useState<(Said & { cells?: (RefusedCell | undefined)[] }) | null>(null)
  // The last post was refused for lack of stock: the warning under the message must not say the same again.
  const [lackedStock, setLackedStock] = useState(false)
  // What a post refused for stock says of the sale itself, under its first short line (ERPCO-993).
  const [keptNote, setKeptNote] = useState<string>()
  const [marks, setRefused] = useState<Refused[]>([])
  // What a short line may still take follows the other lines as they are typed (GH #1795).
  const refused = leftNow(marks, draft.lines)
  const [notice, setNotice] = useState<string | null>(null)
  const [warehouses, setWarehouses] = useState<WarehouseName[]>([])
  // What is typed here is kept on the device, so a reload does not lose it (decision 222).
  const keeping = useKeptForm(keptId)
  const { keys } = keeping.form
  const [panel, setPanel] = useState<null | 'payment' | 'refund' | 'oldAdvance' | 'movements' | 'creditNote' | 'structure'>(
    startPanel ?? null,
  )
  /** The PDF a phone has open over the form (GH #895): the posted document's, or the draft's preview. */
  const [showing, setShowing] = useState<null | { what: 'posted' | 'draft'; paper: Paper }>(null)
  const printForm = usePrintForm()
  const phone = usePhone()
  const [pay, setPay] = useState<Paying | null>(null)
  /** The payment just taken here, whose receipt is offered. */
  // `sale` holds the screen after a sale over the counter, whichever way it was paid, until it is closed (GH #1590,
  // ERPCO-1018); `of` is null when no money was taken, and the invoice is printed in the receipt's place.
  const [paid, setPaid] = useState<{ of: ReceiptOf | null; sale?: { change?: Change; close: boolean } } | null>(null)
  /** What the post question says a shop's sale on credit will leave owed. */
  const [owing, setOwing] = useState<{ left: string; currency: string } | null>(null)
  /** The payment window opened by that question's answer, after the post; `close` when the document closes with it. */
  const [afterPost, setAfterPost] = useState<{ close: boolean } | null>(null)
  /** A refusal that one button answers: another shop's retail buyer. */
  const [fix, setFix] = useState<Said | null>(null)
  const [swapped, setSwapped] = useState(false)
  const payRefusal = usePayRefusal()
  const recordNamed = useRecordNamed()
  const totalChanged = useTotalChanged()
  // Money that a customer named at the counter paid, and that did not get recorded after the sale was posted.
  const [unrecorded, setUnrecorded] = useState<Unrecorded | null>(null)

  // A new invoice starts with the shop there is no doubt about, and with that shop's retail buyer.
  const presets = useRef<{ warehouses?: WarehouseName[]; buyers?: RetailBuyer[]; done?: boolean }>({ done: restored !== null })
  function preset() {
    const { warehouses: list, buyers, done } = presets.current
    if (initial || copyOf || done || !list || !buyers) return
    presets.current.done = true
    const active = list.filter((warehouse) => warehouse.isActive !== false)
    const only = active.length === 1 && ownWarehouses(user, active).length === 1 ? active[0].id : ''
    setDraft((current) => {
      const warehouseId = current.warehouseId || only
      const buyer = current.customerId ? undefined : buyerOfShop(buyers, warehouseId)
      if (warehouseId === current.warehouseId && !buyer) return current
      return { ...current, warehouseId, ...(buyer && { customerId: buyer.id, customerLabel: buyer.name }) }
    })
    setSaved((current) => withShop(current, only, (warehouseId) => buyerOfShop(buyers, warehouseId)?.id))
  }
  const retail = useRetailBuyers((list) => {
    presets.current.buyers = list
    preset()
  })

  // A posted document and a credit note are closed to edits for everyone.
  const closed = detail !== null && (detail.status === 'posted' || detail.kind === 'credit_note')
  // Without sales.write the server refuses a save and a mark: a draft opens locked too (GH #1178).
  const mayWrite = can(user, 'sales.write')
  const readOnly = closed || !mayWrite
  const { book } = useSeries(readOnly ? [] : draft.lines.map((line) => line.productId))
  const changed = snapshot(draft) !== saved
  // One box at the top says what a press found empty and what the server refused in a field (GH #822).
  const gaps = useAsked(missingFields(draft, book).map((gap) => ({ ...gap, id: gapId(gap, draft) })))
  const [pressed, setPressed] = useState<'save' | 'post'>('save')
  const [footnote, setFootnote] = useState<Said>()
  useUnsavedChanges(changed && !readOnly)
  // In a window of its own nothing this form opens takes its place, so what was typed stays where it is.
  const documentWindow = useDocumentWindow()
  // A credit note corrects its invoice's prices and has no list of its own.
  const creditNote = detail?.kind === 'credit_note'
  const prices = usePriceList({
    draft,
    setDraft,
    setSaved,
    editable: !readOnly,
    isNew: initial === null && copyOf === null && detail === null && restored === null,
    savedName: (detail ?? copyOf)?.priceListName,
    isCopy: copyOf !== null && detail === null,
    storedCustomer: detail?.customerId ?? null,
    storedList: detail?.priceListId,
    today: companyToday,
  })
  const priced = prices.explained(gaps.left)
  // A press that lacked a field names the short goods beside it, not one fault at a time (ERPCO-1025).
  const [nameShorts, setNameShorts] = useState(false)
  const listed = nameShorts ? withShortWords(intl, format, draft, refused, can(user, 'inventory.write')) : refused
  const wrong = documentProblems(intl, draft, priced.fields, listed, HEADER_ORDER, priced.said)
  const problems = useDocumentProblems(form, wrong, {
    busy,
    heading: intl.formatMessage(message(pressed === 'post' ? 'validation.summary.notPosted' : 'validation.summary.notSaved')),
    note: footnote,
    tab,
    onTab: setTab,
  })
  const posted = detail?.status === 'posted'
  // Counts the payments recorded here, so the line under the totals asks again.
  const [payments, setPayments] = useState(0)
  // A credit note owes nothing of its own, and payments are a permission of their own.
  const paymentState = usePaymentState(
    posted && detail.kind === 'invoice' && can(user, 'payments.read') ? detail.id : null,
    payments,
  )
  // A posted credit note says what became of its invoice's money (ERPCO-804).
  const correctedState = usePaymentState(
    posted && detail.kind === 'credit_note' && can(user, 'payments.read') ? (detail.correctsInvoiceId ?? null) : null,
    payments,
  )
  const returnOwed =
    correctedState !== null &&
    'receivable' in correctedState &&
    can(user, 'payments.refund') &&
    isNegative(correctedState.receivable.outstanding)
  // Money taken in advance on the order this invoice was made from. The server leaves it out without payments.read.
  const heldForDraft = useHeldForDraft(detail)
  const usedFromOrder = useUsedFromOrder(
    posted && detail.kind === 'invoice' && can(user, 'payments.read') ? (detail.orderId ?? null) : null,
    detail?.id,
    payments,
  )
  const [takingBack, setTakingBack] = useState<{ use: OpeningAdvanceUse; currency: string } | null>(null)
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
    message(
      creditDraft
        ? can(user, 'sales.credit')
          ? 'form.readonly.creditDraft'
          : 'form.readonly.creditDraft.noRight'
        : can(user, 'sales.credit')
          ? 'form.readonly'
          : 'form.readonly.noCredit',
    ),
  )
  const marked = detail?.status === 'draft' && detail.markedForDeletion === true
  // The employee is chosen where the document can be posted from (ERPCO-548).
  const postable = !posted && !marked && mayPost
  const employee = useEmployeeChoice(postable)
  const corrected = useCorrectedInvoice(detail?.kind === 'credit_note' ? (detail.correctsInvoiceId ?? null) : null)
  const soldBy = corrected?.employeeName ?? null
  // A stored, unchanged document shows its own amounts; anything typed since is priced by the server.
  const live = !readOnly && (detail === null || changed)
  const preview = usePreview(draft, live)
  // Whoever may post the sale is told of a short line as it is typed (ERPCO-993).
  // Not while a request is in flight: the post's own save must not be counted against the sale.
  useLiveShortage(draft, !busy && !readOnly && mayPost && !marked && detail?.kind !== 'credit_note', book, (shorts) =>
    setRefused((current) => withShorts(current, shorts)),
  )
  // A stored document says itself whether it carries VAT. A new one follows today's status until its lines are priced for its date.
  const payerToday = useVatPayerToday(initial === null)
  const vatFree = !((live ? (preview.payer ?? detail?.isVatPayer) : detail?.isVatPayer) ?? payerToday ?? true)
  const noVat = vatFree
    ? intl.formatMessage(message(closed ? 'form.noVat.total.closed' : 'form.noVat.total'))
    : undefined

  useEffect(() => {
    const abort = new AbortController()
    listWarehouses(abort.signal).then(
      (list) => {
        if (abort.signal.aborted) return
        setWarehouses(list)
        presets.current.warehouses = list
        preset()
      },
      () => undefined,
    )
    return () => abort.abort()
    // Once, for the form as it opened.
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [])

  useEffect(() => {
    if (!notice) return
    const timer = setTimeout(() => setNotice(null), NOTICE_TIME)
    return () => clearTimeout(timer)
  }, [notice])

  function edit(patch: Partial<Draft>) {
    setNotice(null)
    setFix(null)
    // A mark goes when its own value changes; the other wrong lines stay marked (decision 174).
    setRefused((current) => stillRefused(current, draft, { ...draft, ...patch }))
    setDraft((current) => ({ ...current, ...patch }))
  }

  // A draft carries no buyer name (it is written at posting), so a reopened one is looked up.
  const names = useRecordNames('customer', draft.customerLabel === '' ? [draft.customerId] : [])
  const returning = startPanel === 'creditNote' && panel === 'creditNote'
  useDocumentName(returning ? null : (detail?.id ?? null), {
    number: returning ? null : detail?.number,
    party: draft.customerLabel || names[draft.customerId] || detail?.buyerName || detail?.customerName || undefined,
    date: !returning && draft.issueDate ? formatDate(draft.issueDate, format) : undefined,
  })

  // A window shown again may hold what has since changed: the list posted it, or another window did (decision 122). A form
  // with nothing typed reads it again; one with typed values keeps them, and the server refuses a save of an old version.
  const { visit } = useWindowState()
  const readAt = useRef(visit)
  const reread = useEffectEvent((signal: AbortSignal) => {
    if (!documentWindow || !detail || changed || busy) return
    setPayments((previous) => previous + 1)
    getInvoice(detail.id, signal).then(
      (next) => !signal.aborted && apply(next),
      () => undefined, // what is on screen stays, and the next action says what is wrong
    )
  })
  const apply = useEffectEvent((next: InvoiceDetail) => {
    if (!changed && !busy && JSON.stringify(next) !== JSON.stringify(detail)) show(next)
  })
  useEffect(() => {
    if (readAt.current === visit) return
    readAt.current = visit
    const abort = new AbortController()
    reread(abort.signal)
    return () => abort.abort()
  }, [visit])

  // The retail buyer chosen on this document, if it is one, and the buyer of its warehouse, which makes that a shop.
  const standing = retailBuyer(retail.buyers, draft.customerId)
  const shopBuyer = buyerOfShop(retail.buyers, draft.warehouseId)

  // A new sale whose walk-in buyer is filled in goes on with the goods, so the cursor waits there (GH #1590). Once only, not
  // on a phone, whose keyboard would cover the screen, and never out of a field the person is already in.
  const readyForGoods =
    initial === null && copyOf === null && detail === null && restored === null && !phone && !readOnly && standing !== undefined
  const cursorPlaced = useRef(false)
  useEffect(() => {
    if (!readyForGoods || cursorPlaced.current) return
    cursorPlaced.current = true
    if (document.activeElement?.matches('input, select, textarea')) return
    form.current?.querySelector<HTMLInputElement>('.document-lines tbody input')?.focus()
  }, [readyForGoods])
  const stillOwed =
    posted && paymentState !== null && 'receivable' in paymentState && isPositive(paymentState.receivable.outstanding)
  // A retail sale is never on credit: one that owes money had its payment taken back.
  const unpaidRetail = stillOwed && standing !== undefined
  const customerChoice = useShopChoice(retail.buyers, shopBuyer)
  // The payment window's list has no shop's own buyer: it is there to name somebody else.
  const namedChoice = useShopChoice(retail.buyers, undefined)
  const warehouseName = (id: string) => warehouses.find((warehouse) => warehouse.id === id)?.name ?? ''
  const { admin, nameFor } = useRetailAdmin()
  const [makingShop, setMakingShop] = useState(false)
  // An admin whose shop has no buyer yet is offered one, where the box is still empty. Only a warehouse of the kind "shop":
  // one press would make any other a shop without asking, so that stays on the warehouses page (ERPCO-752).
  const ofShopKind = warehouses.find((warehouse) => warehouse.id === draft.warehouseId)?.kind === 'shop'
  const newBuyerName = admin && !draft.customerId && !shopBuyer && ofShopKind ? nameFor(warehouseName(draft.warehouseId)) : null

  async function makeShop() {
    const warehouseId = draft.warehouseId
    setError(null)
    setMakingShop(true)
    try {
      await offerRetailBuyer(warehouseId, true)
      const made = buyerOfShop(await retail.reload(), warehouseId)
      if (!made) return
      setDraft((current) =>
        current.warehouseId === warehouseId && !current.customerId
          ? { ...current, customerId: made.id, customerLabel: made.name }
          : current,
      )
      setNotice(intl.formatMessage(message('retail.admin.created'), { name: made.name }))
    } catch (cause) {
      setError(reason(cause))
    } finally {
      setMakingShop(false)
    }
  }

  /** The buyer goes with the warehouse: a named customer chosen by hand stays, a retail buyer or an empty field follows. */
  function placed(warehouseId: string) {
    // An invoice made from an order keeps the order's customer.
    if ((detail?.orderId ?? null) !== null || (draft.customerId && !standing)) {
      edit({ warehouseId })
      return
    }
    const next = buyerOfShop(retail.buyers, warehouseId)
    edit({ warehouseId, customerId: next?.id ?? '', customerLabel: next?.name ?? '' })
    setSwapped(standing !== undefined && next !== undefined && next.id !== standing.id)
  }

  function show(next: InvoiceDetail, from = draft): Draft {
    setDetail(next)
    const fresh = draftOf(next)
    // The name already on screen stays while the customer is the same.
    if (fresh.customerLabel === '' && fresh.customerId === from.customerId) fresh.customerLabel = from.customerLabel
    setDraft(fresh)
    setSaved(snapshot(fresh))
    prices.settled()
    return fresh
  }

  /** Names what is missing before anything is sent; true when the draft can be saved. */
  function complete(): boolean {
    if (gaps.ask()) return true
    setNotice(null)
    problems.raise()
    return false
  }

  /** A new press: what the last one said is over. */
  function pressedFor(action: 'save' | 'post') {
    setPressed(action)
    setFootnote(undefined)
    setRefused([])
    setNameShorts(false)
    gaps.ask([])
  }

  /** What the server refused in one field or several goes to the box at the top, and the cursor to the first. */
  function boxed(faults: Refused[], said: Said) {
    setRefused(faults)
    setFootnote(said)
    problems.raise()
  }

  /** Asks before posting; an incomplete draft is told what it lacks instead. */
  async function ask(action: 'post' | 'postClose') {
    setError(null)
    setFix(null)
    setOwing(null)
    const short = shortMarks(refused)
    pressedFor('post')
    if ((!detail || changed) && !complete()) {
      // Nothing is sent, so what the live check said of the goods still stands, and is named with the rest.
      setRefused(short)
      setNameShorts(true)
      return
    }
    const close = action === 'postClose'
    const invoice = detail?.kind !== 'credit_note'
    // The shop's buyers say which question this is: a press made before they arrive waits for them (GH #1583).
    let buyers = retail.buyers
    if (invoice && !retail.read) {
      setBusy(true)
      buyers = await retail.reload().catch(() => retail.buyers)
      setBusy(false)
    }
    // The goods are asked for before any money is counted, in posting's own words (ERPCO-801).
    if (invoice) {
      setLackedStock(false)
      setKeptNote(undefined)
      // Nothing is typed or pressed again while the server is asked.
      setBusy(true)
      // An unchanged draft is checked as stored, which names the sale in the refusal as posting does.
      const short = await (detail && !changed ? draftShortage(detail.id) : saleShortage(inputOf(draft, detail?.version, book)))
      setBusy(false)
      if (short) return markRefused(short, draft)
    }
    // Its own shop's retail buyer owes nothing: the money is taken in the question itself.
    if (invoice && retailBuyer(buyers, draft.customerId)?.warehouseId === draft.warehouseId && can(user, 'payments.write')) {
      void withFigures(close, (figures) => setPay({ close, ...figures }))
    } else if (invoice && sellsOnCredit(buyers, draft.warehouseId, draft.customerId)) {
      void withFigures(close, (figures) => {
        const left = leftOwed(figures, can(user, 'payments.read'))
        if (left !== null) setOwing({ left, currency: figures.currency })
        setConfirm(action)
      })
    } else setConfirm(action)
  }

  /** Hands on what there is to pay; an invoice with nothing left gets the ordinary question instead. */
  async function withFigures(close: boolean, then: (figures: PayFigures) => void) {
    const fromOrder = (detail?.orderId ?? null) !== null
    const shown = live ? preview.priced : detail
    const ordinary = () => setConfirm(close ? 'postClose' : 'post')
    // The total on screen is the question's, but what an order's money already paid is the server's to say, about the stored invoice.
    if (!fromOrder && shown?.gross !== undefined && shown.currency !== undefined) {
      if (above(shown.gross)) then({ total: shown.gross, currency: shown.currency, toPay: shown.gross })
      else ordinary()
      return
    }
    setBusy(true)
    try {
      let target = detail
      if (!target || changed) target = (await save()).next
      if (fromOrder) {
        target = await getInvoice(target.id)
        show(target)
      }
      const figures = payFigures(target)
      if (figures) then(figures)
      else ordinary()
    } catch (cause) {
      saveRefused(cause, draft)
    } finally {
      setBusy(false)
    }
  }

  /** Writes the form: a create (POST) for a new draft, an update (PUT with the version) for a stored one. */
  async function save(patch?: Partial<Draft>): Promise<{ next: InvoiceDetail; shown: Draft }> {
    const edited = patch ? { ...draft, ...patch } : draft
    const input = inputOf(edited, detail?.version, book)
    const next = detail
      ? await updateInvoice(detail.id, input)
      : await keys.run(`create:${JSON.stringify(input)}`, (key) => createInvoice(input, key))
    // Drawn, and so kept on the device, before anything else is sent: a page killed while the post is on its way must not
    // offer this sale back as one that was never saved.
    let shown = edited
    flushSync(() => {
      shown = show(next, edited)
    })
    return { next, shown }
  }

  /**
   * A refused save: what points at a field goes to the box, the rest to the message. `posting` is what was to be posted,
   * when the save was the first step of a post: then a closed period is said as a refused post says it.
   */
  function saveRefused(cause: unknown, posting?: Draft) {
    const words = posting ? postReason(posting) : reason
    const said = words(cause)
    const faults = fieldFaults(intl, words, cause, draft, said)
    if (faults.length > 0 && detail?.kind !== 'credit_note') boxed(faults, said)
    else setError(inSentence(said, (failed) => saveFailure(intl, failed)))
  }

  async function onSave() {
    setError(null)
    setLackedStock(false)
    const short = shortMarks(refused)
    pressedFor('save')
    if (!complete()) return setRefused(short)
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

  /**
   * Posts, with the money of a retail invoice when there is some. Answers what the payment window has to say, if it stays.
   * `take` opens the ordinary payment window once a sale on credit is posted: only a retail buyer's money goes with a post.
   * `named` is a customer chosen in the payment window: saved on the sale, which is posted before their money is recorded.
   */
  async function onPost(
    close: boolean,
    payment?: PostPayment,
    take = false,
    change?: Change,
    named?: Named,
  ): Promise<PayRefusal | null> {
    setConfirm(null)
    setError(null)
    setFix(null)
    setLackedStock(false)
    pressedFor('post')
    if ((!detail || changed) && !complete()) {
      setPay(null)
      return null
    }
    setBusy(true)
    let target: InvoiceDetail | null = detail
    // The rows on screen, which the answer to a save replaces.
    let shown = draft
    const patch = named && { customerId: named.id, customerLabel: named.name }
    // The window stays although the sale's customer is no longer the shop's buyer.
    if (named) setPay((current) => current && { ...current, named: true })
    try {
      if (!target || changed || (patch && target.customerId !== patch.customerId)) ({ next: target, shown } = await save(patch))
    } catch (cause) {
      setPay(null)
      saveRefused(cause, { ...draft, ...patch })
      setBusy(false)
      return null
    }
    const moved = named && totalChanged(target.gross, named, target.currency)
    if (moved) {
      setBusy(false)
      return moved
    }
    const { id, version } = target
    const { employeeId } = employee
    // Only the shop's own buyer's money goes with the post.
    const sent = named ? undefined : payment
    try {
      // Another name, or other money, is another request: it must not meet the key of the refused or lost one.
      await keys.run(`post:${id}:${version}${employeeId ? `:${employeeId}` : ''}${paymentKey(sent)}`, (key) =>
        postInvoice(id, version, key, employeeId, sent),
      )
      // Recorded: nothing to go on with, also when the form closes before it is drawn as posted.
      keeping.form.drop()
    } catch (cause) {
      // A named customer's money does not go with the post, yet a lost answer keeps their window: the next press asks the same
      // post again and then records it, instead of dropping what was typed.
      const kept = sent || (named && answerLost(cause)) ? payRefusal(cause, target.currency) : null
      if (kept) {
        setBusy(false)
        return { ...kept, said: keptAsDraft(intl, closedSale(kept.said, cause, shown), cause, target.kind) }
      }
      setPay(null)
      if (employee.refused(cause)) {
        setBusy(false)
        return null
      }
      await postRefused(cause, target, shown, close)
      return null
    }
    const later = named && payment ? await recordNamed(keys, id, payment, employeeId, target.currency) : undefined
    setPay(null)
    const missed = later?.unrecorded
    // A sale over the counter stays on screen after its post: money was recorded, or it is the sale of a shop.
    const sold = !take && !missed && target.kind === 'invoice'
    const held = sold && (payment !== undefined || buyerOfShop(retail.buyers, target.warehouseId) !== undefined)
    const owes = !take && !missed && (await owesAfter(target))
    if (close && !take && !held && !missed && !owes) {
      onClose()
      return null
    }
    // Posted from here on: the form turns read-only even if reading the number back fails.
    show({ ...target, status: 'posted' })
    if (held) {
      const of = later?.payment ? { payment: later.payment } : sent ? { invoiceId: id } : null
      setPaid({ of, sale: { change: payment?.method === 'cash' ? change : undefined, close } })
    }
    try {
      show(await getInvoice(id))
    } catch (cause) {
      setError(inSentence(reason(cause), (said) => intl.formatMessage(message('form.loadFailed'), { reason: said })))
    } finally {
      setBusy(false)
    }
    // Money is to be given back for the return just posted: its window opens with no further press.
    if (owes) setPanel('refund')
    // The sale is posted and owed: the ordinary payment window takes the money from here, saying what went wrong.
    if (missed) setUnrecorded(missed)
    if (take || missed) {
      setAfterPost({ close })
      setPanel('payment')
    }
    return null
  }

  /** A posted return that leaves money to give back stays on screen, for whoever may give it (ERPCO-804). */
  async function owesAfter(posting: InvoiceDetail) {
    const invoiceId = posting.kind === 'credit_note' ? posting.correctsInvoiceId : null
    if (!invoiceId || !can(user, 'payments.read') || !can(user, 'payments.refund')) return false
    return getReceivable(invoiceId).then(
      (receivable) => isNegative(receivable.outstanding ?? ''),
      () => false,
    )
  }

  /** Says why the post was refused; the retail refusals also do what answers them. */
  async function postRefused(cause: unknown, target: InvoiceDetail, sent: Draft, close: boolean) {
    const code = cause instanceof ProblemError ? cause.code : undefined
    const { said } = postRefusal(intl, reason, cause, sent, can(user, 'inventory.write'))
    const kept = (words: Said) => keptAsDraft(intl, words, cause, target.kind)
    const notPosted = (key: MessageKey, values?: Record<string, string>): Said =>
      kept({ text: intl.formatMessage(message('form.postError'), { reason: intl.formatMessage(message(key), values) }) })
    if (code === 'sales.retail_nothing_to_pay') {
      setConfirm(close ? 'postClose' : 'post')
    } else if (code === 'sales.retail_buyer_full_payment_required' && can(user, 'payments.write')) {
      // The screen did not know the buyer for a retail one: read them again, and take the money.
      const buyers = await retail.reload().catch(() => [])
      const figures = payFigures(target)
      if (retailBuyer(buyers, sent.customerId) && figures) setPay({ close, ...figures })
      else setError(kept(said))
    } else if (code === 'sales.retail_buyer_full_payment_required') {
      setError(notPosted('retail.noPaymentRight'))
    } else if (code === 'sales.payment_not_allowed_on_posted') {
      // An answer was lost and the choice changed since: what is recorded is what the screen must show.
      // It is posted, so this is not said as a refused post.
      setError(reason(cause))
      await getInvoice(target.id).then(show, () => undefined)
    } else if (code === 'sales.retail_buyer_other_shop' && standing) {
      const other = notPosted('retail.otherShop', {
        buyerShop: warehouseName(standing.warehouseId),
        shop: warehouseName(sent.warehouseId),
      })
      if (target.orderId || !buyerOfShop(retail.buyers, sent.warehouseId)) setError(other)
      else setFix(other)
    } else markRefused(cause, sent, target.kind)
    setBusy(false)
  }

  /** A refused sale or return dated in the closed period is named by its date and buyer. */
  function closedSale(said: Said, cause: unknown, sent: Draft): Said {
    const party = sent.customerLabel || names[sent.customerId] || detail?.buyerName || detail?.customerName
    return closedNamed(intl, format, said, cause, { date: sent.issueDate, party })
  }

  /** The words of a failure of what was to be posted, for its message and for the field it points at. */
  function postReason(sent: Draft) {
    return (failed: unknown, unit?: string | null) => closedSale(reason(failed, unit), failed, sent)
  }

  /** Marks every line a refusal names (decision 174) and says it; `posting` is the kind of the draft a post was refused for. */
  function markRefused(cause: unknown, sent: Draft, posting?: InvoiceDetail['kind']) {
    // A credit note's draft is fixed, so the sale's "change the date to today" is no way out of it.
    const inForm =
      posting === 'credit_note' && cause instanceof ProblemError && cause.code === 'sales.date_not_today'
        ? (failed: unknown) => ({ ...reason(failed), text: intl.formatMessage(message('credit.dateNotToday')) })
        : posting
          ? postReason(sent)
          : reason
    const { said, refused, itemCells, faults, lead } = postRefusal(intl, inForm, cause, sent, can(user, 'inventory.write'))
    setLackedStock(cause instanceof ProblemError && cause.code === 'inventory.insufficient_stock')
    const cells = refusedCells(cause, sent)
    const marks = cells.length > 1 || !refused ? cells : [refused]
    // A short line's mark carries what is said under the line, in place of the bare one on its quantity.
    const shorts = shortCells(cause, sent, refused)
    setRefused(withShorts(marks, shorts))
    // Short stock is said under its lines, with what to do there: no window opens over them (ERPCO-993).
    if (shorts.length > 0 && cause instanceof ProblemError && cause.code === 'inventory.insufficient_stock') {
      setKeptNote(posting ? keptAsDraft(intl, { text: '' }, cause, posting).next : undefined)
      setTab('products')
      goToField(shorts[0].key, 'quantity')
      return
    }
    const words = posting ? keptAsDraft(intl, closedSale(said, cause, sent), cause, posting) : said
    // A credit note's refusals keep the window (the drawing of GH #822).
    if (faults.length > 0 && posting !== 'credit_note') boxed(faults, lead ? { ...words, next: [lead, words.next].filter(Boolean).join(' ') } : words)
    else setError({ ...words, cells: itemCells })
  }

  /** No window says it for a short stock: what to do, and that a refused sale is kept, stand under the first short line. */
  function shortNext() {
    const figures = refused.flatMap((mark) => ('key' in mark && mark.short ? [mark.short] : []))
    // A short series has its own advice among the line's words.
    const goods = figures.filter((short) => !short.series)
    const noneLeft = goods.every((short) => Number(short.available) <= 0)
    const advice = noneLeft ? 'form.availability.next.none' : shortStockAdvice(can(user, 'inventory.write'))
    return [changed ? undefined : keptNote, goods.length > 0 ? intl.formatMessage(message(advice)) : undefined].filter(Boolean).join(' ')
  }

  /** A click on a listed short line closes the message and goes to that line's field. */
  function goToCell(index: number) {
    const cell = error?.cells?.[index]
    if (!cell) return
    setError(null)
    setTab('products')
    goToField(cell.key, cell.field)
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
  const kept = useKeeping(keeping, {
    active: !readOnly && detail?.kind !== 'credit_note',
    done: detail?.status === 'posted',
    dirty: changed,
    stored: detail !== null,
    make: (pending) => ({
      kind: 'sale',
      // The walk-in buyer does not tell one sale from another.
      who: retailBuyer(retail.buyers, draft.customerId) ? '' : draft.customerLabel || standing?.name || names[draft.customerId] || '',
      count: draft.lines.filter((line) => !isBlankLine(line)).length,
      sum: totals && currency ? { amount: totals.gross, currency } : undefined,
      data: keptSale(draft, detail, changed, pending ? '' : companyToday),
    }),
  })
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

  // A phone's open sale has short lines (ERPCO-964); what may only be read stays in full.
  const folds = phone && !readOnly
  // What has to be seen keeps the header's fields on screen: none can be hidden with a fault or a changed price type in it.
  const headNeeded =
    !draft.warehouseId ||
    prices.changed ||
    prices.missed !== null ||
    prices.failure !== null ||
    prices.canUpdate ||
    wrong.some((problem) => FOLDED_HEAD.includes(problem.id)) ||
    refused.some((one) => FOLDED_HEAD.includes(one.field))
  const headFolded = folds && !headNeeded && !headOpen
  const headWords = [
    formatDate(draft.issueDate, format),
    draft.saleDate !== draft.issueDate &&
      draft.saleDate &&
      `${intl.formatMessage(message('form.field.saleDate'))}: ${formatDate(draft.saleDate, format)}`,
    warehouses.find((warehouse) => warehouse.id === draft.warehouseId)?.name,
    prices.shown && prices.name,
  ]
    .filter(Boolean)
    .join(' · ')
  const tabs: [Tab, string][] = [
    // A phone's sale draws no empty line, so none is counted there.
    ['products', intl.formatMessage(message('form.tab.products'), { n: folds ? draft.lines.filter((line) => !isBlankLine(line)).length : draft.lines.length })],
    ['extra', intl.formatMessage(message('form.tab.extra'))],
  ]

  // The credit note has its own keys while it is shown in this form's place.
  useDocumentKeys(
    form,
    panel === 'creditNote'
      ? {}
      : {
          postClose: postOff || busy || !mayPost ? undefined : () => void ask('postClose'),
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
        kept={kept}
      />
      {/* A new sale with nothing typed in it offers what was left half-made. */}
      {initial === null && copyOf === null && detail === null && restored === null && !changed && !readOnly && (
        <KeptStrips kind="sale" except={keeping.form.id} onRestore={onRestore} onElsewhere={documentWindow?.close} />
      )}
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
        // A retail sale's own band carries the button, so the bar draws no second one.
        moneyOwed={returnOwed || (unpaidRetail && can(user, 'payments.write'))}
        onTakePayment={stillOwed && !unpaidRetail && can(user, 'payments.write') ? () => setPanel('payment') : undefined}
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
        above={
          postable ? (
            <>
              <BarSum
                label={intl.formatMessage(message('sales.column.total'))}
                amount={totals && currency ? <MoneyText amount={totals.gross} currency={currency} /> : missing}
                lines={draft.lines.filter((line) => !isBlankLine(line)).length}
                form={form}
              />
              <EmployeeBar choice={employee} />
            </>
          ) : undefined
        }
        // Only what the member's rights allow: the server refuses the rest on saving (GH #919).
        createItems={[
          ...(can(user, 'payments.write')
            ? [{ id: 'payment', label: 'payment.title' as const, onChoose: () => setPanel('payment') }]
            : []),
          ...(mayCredit && can(user, 'sales.credit')
            ? [
                {
                  id: 'creditNote',
                  label: 'form.basedOn.creditNote' as const,
                  onChoose: () =>
                    documentWindow && detail
                      ? documentWindow.open({ type: 'credit_note', id: null, returnOf: detail.id })
                      : setPanel('creditNote'),
                },
              ]
            : []),
        ]}
        onPostClose={() => void ask('postClose')}
        onPost={() => void ask('post')}
        onSave={() => void onSave()}
        paper={detail?.kind !== 'credit_note' ? 'invoice' : priceChange ? 'price' : 'return'}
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
      {confirm === 'leave' && (
        <LeaveDialog
          onLeave={() => {
            keeping.form.drop()
            onClose()
          }}
          onStay={() => setConfirm(null)}
        />
      )}
      {confirm === 'openOrder' && orderId && (
        <LeaveDialog
          onLeave={() => {
            keeping.form.drop()
            onOpenOrder?.(orderId)
          }}
          onStay={() => setConfirm(null)}
        />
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
          notice={
            <>
              <ClosedDateNotice date={draft.issueDate} creditNote={detail?.kind === 'credit_note'} />
              {noVat && <p className="muted">{noVat}</p>}
            </>
          }
          // Nothing is made from a credit note, so its question promises no correction.
          consequence={detail?.kind === 'credit_note' ? 'journal.post.confirm.creditNote' : 'journal.post.confirm'}
          debt={
            owing
              ? {
                  ...owing,
                  customer: draft.customerLabel || names[draft.customerId] || missing,
                  customerId: can(user, 'payments.read') ? draft.customerId : undefined,
                  onTake: can(user, 'payments.write')
                    ? () => void onPost(confirm === 'postClose', undefined, true)
                    : undefined,
                }
              : undefined
          }
          onConfirm={() => void onPost(confirm === 'postClose')}
          onCancel={() => setConfirm(null)}
        />
      )}
      {error && (
        <ConfirmDialog
          title={intl.formatMessage(message('dialog.error'))}
          message={<ProblemText said={error} onItem={error.cells ? goToCell : undefined} />}
          cancelLabel={intl.formatMessage(message('dialog.ok'))}
          onCancel={() => setError(null)}
        />
      )}
      {notice && (
        <p role="status" className="toast">
          {notice}
        </p>
      )}
      {paid && (
        <PaidNotice
          of={paid.of}
          change={paid.sale?.change}
          focusClose={paid.sale !== undefined}
          onNewSale={detail?.kind === 'invoice' && mayWrite ? onNewSale : undefined}
          onPrintInvoice={() => void onPrint()}
          onClose={() => {
            setPaid(null)
            if (paid.sale?.close) onClose()
          }}
        />
      )}
      {/* A posted credit note is corrected by nothing of its own, so it says nothing about a correction. */}
      {closed && !(posted && detail.kind === 'credit_note') && <LockedNotice>{lockedReason}</LockedNotice>}
      {fix && shopBuyer && (
        <RetailFix
          said={fix}
          buyer={shopBuyer}
          disabled={busy}
          onUse={() => edit({ customerId: shopBuyer.id, customerLabel: shopBuyer.name })}
        />
      )}
      {pay && (standing || pay.named) && (
        <RetailPayDialog
          customer={standing?.name ?? ''}
          shop={warehouseName(draft.warehouseId)}
          issueDate={draft.issueDate}
          currency={pay.currency}
          total={pay.total}
          advance={pay.advance}
          toPay={pay.toPay}
          note="journal.post.confirm"
          employee={employee}
          warehouseId={draft.warehouseId}
          // An invoice made from an order keeps the order's customer.
          naming={(detail?.orderId ?? null) === null && can(user, 'sales.write') ? namedChoice : undefined}
          onPost={(payment, change, named) => onPost(pay.close, payment, false, change, named)}
          onClose={() => setPay(null)}
        />
      )}
      {unpaidRetail && (
        <RetailUnpaid onTake={can(user, 'payments.write') ? () => setPanel('payment') : undefined} />
      )}
      {detail && correctedState && 'receivable' in correctedState && (
        <ReturnMoney
          note={detail}
          receivable={correctedState.receivable}
          retail={retailBuyer(retail.buyers, detail.customerId) !== undefined}
          onRefund={can(user, 'payments.refund') ? () => setPanel('refund') : undefined}
        />
      )}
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
      {/* Advances from the old program are the whole company's: a member limited to some shops is not told of them. */}
      {detail && posted && detail.kind === 'invoice' && can(user, 'payments.read') && !isLimited(user) && (
        <OldAdvanceMoney
          customerId={detail.customerId}
          invoiceId={detail.id}
          owes={paymentState !== null && 'receivable' in paymentState && isPositive(paymentState.receivable.outstanding)}
          version={payments}
          onUse={can(user, 'payments.reverse') ? () => setPanel('oldAdvance') : undefined}
          onTakeBack={can(user, 'payments.reverse') ? (use, of) => setTakingBack({ use, currency: of }) : undefined}
        />
      )}
      {/* The server compares the stored draft, so the warning waits while what is on screen differs from it. */}
      {detail && detail.kind === 'invoice' && detail.status === 'draft' && !changed && !(lackedStock && error) && (
        <AvailabilityWarning
          invoiceId={detail.id}
          refused={lackedStock}
          underLines={refused.some((mark) => 'key' in mark && mark.short !== undefined)}
          unitOf={(productId) => {
            const line = draft.lines.find((row) => row.productId === productId)
            return line ? unitOfLine(line) : null
          }}
        />
      )}
      {panel === 'payment' && detail && (
        <PaymentDialog
          invoiceId={detail.id}
          number={detail.number}
          warehouseId={detail.warehouseId}
          keys={keys}
          afterPost={afterPost !== null}
          unrecorded={unrecorded}
          // A lost or refused answer can leave the balance old (the money arrived, or someone else paid): read it again.
          onClose={() => {
            setPanel(null)
            setPayments((previous) => previous + 1)
            // Left owed right after the post: the sale still says it is done.
            if (afterPost) setPaid({ of: null, sale: { close: afterPost.close } })
            setAfterPost(null)
            setUnrecorded(null)
          }}
          onPaid={(payment) => {
            setPanel(null)
            setUnrecorded(null)
            setPayments((previous) => previous + 1)
            setPaid({ of: { payment }, sale: afterPost ? { close: afterPost.close } : undefined })
            setAfterPost(null)
          }}
        />
      )}
      {panel === 'oldAdvance' && detail && (
        <OldAdvanceDialog
          customerId={detail.customerId}
          invoiceId={detail.id}
          number={detail.number ?? missing}
          keys={keys}
          // As with a payment: a lost or refused answer can leave the balance old.
          onClose={() => {
            setPanel(null)
            setPayments((previous) => previous + 1)
          }}
          onPaid={() => {
            setPanel(null)
            setPayments((previous) => previous + 1)
            setNotice(intl.formatMessage(message('oldAdvance.saved')))
          }}
        />
      )}
      {takingBack && detail && (
        <OrderMoneyTakeBack
          use={takingBack.use}
          currency={takingBack.currency}
          invoiceNumber={detail.number}
          keys={keys}
          hint="oldAdvance.takeBack.note"
          onClose={() => {
            setTakingBack(null)
            setPayments((previous) => previous + 1)
          }}
          onTakenBack={() => {
            setTakingBack(null)
            setPayments((previous) => previous + 1)
            setNotice(intl.formatMessage(message('order.money.takeBack.done')))
          }}
        />
      )}
      {panel === 'refund' && detail && (
        <RefundDialog
          // A credit note's money is its invoice's.
          invoiceId={creditNote ? detail.correctsInvoiceId! : detail.id}
          number={creditNote ? corrected?.number : detail.number}
          warehouseId={detail.warehouseId}
          orderId={creditNote ? corrected?.orderId : detail.orderId}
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

      {problems.alert}
      <HeldPriceNotes prices={prices} date={draft.issueDate} />

      {/* What is on its way replaces the draft when it is answered, so nothing is edited meanwhile. The tabs stay usable. */}
      <fieldset className="form-body" disabled={busy}>
        <div
          className="document-fields invoice-header"
          data-head-folded={headFolded || undefined}
          onFocus={(event) => {
            if (folds && event.target.closest(FOLDED_HEAD_FIELDS)) setHeadOpen(true)
          }}
        >
          {!detail || detail.status === 'draft' ? (
            <PendingField className="field-number" label={intl.formatMessage(message('form.field.number'))} />
          ) : (
            <label className="field-number">
              {intl.formatMessage(message('form.field.number'))}
              <input type="text" readOnly value={detail.number ?? missing} />
            </label>
          )}
          <div className={`field-wide retail-customer${retail.buyers.length > 0 ? ' retail-wide' : ''}`}>
            <label data-field="customer">
              {intl.formatMessage(message('form.field.customer'))}
              <ReferenceSelect
                entity="customer"
                ariaLabel={intl.formatMessage(message('form.field.customer'))}
                value={draft.customerId}
                label={draft.customerLabel || standing?.name || names[draft.customerId] || ''}
                // An invoice made from an order keeps the order's customer; the server refuses another.
                disabled={readOnly || orderId !== null}
                arrange={customerChoice}
                inputProps={fix ? { 'aria-invalid': true } : undefined}
                onChange={(customerId, customerLabel) => {
                  setSwapped(false)
                  edit({ customerId, customerLabel })
                }}
              />
            </label>
            {!readOnly && orderId === null && (
              <RetailHint
                text={
                  swapped
                    ? 'retail.swapped'
                    : detail === null && !draft.warehouseId && !draft.customerId && retail.buyers.some((buyer) => buyer.offered)
                      ? 'retail.pickWarehouse'
                      : null
                }
              />
            )}
            {!readOnly && orderId === null && newBuyerName && (
              <button type="button" className="link-button retail-create" disabled={makingShop} onClick={() => void makeShop()}>
                {intl.formatMessage(message('retail.admin.createNamed'), { name: newBuyerName })}
              </button>
            )}
          </div>
          {folds && !headNeeded && (
            <button
              type="button"
              className="journal-button field-wide head-fold"
              aria-expanded={!headFolded}
              onClick={() => setHeadOpen(headFolded)}
            >
              <span>{headWords}</span>
              {headFolded ? <ChevronRight /> : <ChevronDown />}
            </button>
          )}
          <label data-field="date">
            {intl.formatMessage(message('form.field.issueDate'))}
            <input
              type="date"
              aria-label={intl.formatMessage(message('form.field.issueDate'))}
              {...ownDay}
              value={draft.issueDate}
              disabled={readOnly}
              aria-invalid={refused.some((one) => one.field === 'date') || undefined}
              onChange={(event) => {
                prices.dateChanged()
                edit({ issueDate: event.target.value })
              }} />
            {problems.under('date')}
          </label>
          <label className="field-warehouse" data-field="warehouse">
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
                placed(warehouseId)
              }}
            />
          </label>
          <label data-field="saleDate">
            {intl.formatMessage(message('form.field.saleDate'))}
            <input
              type="date"
              aria-label={intl.formatMessage(message('form.field.saleDate'))}
              {...ownDay}
              value={draft.saleDate}
              disabled={readOnly}
              aria-invalid={refused.some((one) => one.field === 'saleDate') || undefined}
              onChange={(event) => edit({ saleDate: event.target.value })}
            />
            {problems.under('saleDate')}
          </label>
          {!creditNote && (
            <PriceListField prices={prices} invalid={refused.some((one) => one.field === 'priceList')}>
              {problems.under('priceList')}
            </PriceListField>
          )}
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
                  onClick={() => (changed && !readOnly && !documentWindow ? setConfirm('openOrder') : onOpenOrder(orderId))}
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
          <div className="sale-lines" role="tabpanel" id={`${tabIds}panel-products`} aria-labelledby={`${tabIds}tab-products`}>
            {/* A phone has no room for it, and the total already says there is no VAT (ERPCO-1026). */}
            {vatFree && !closed && !phone && (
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
              refused={[...refused, ...missingCells(gaps.left, draft)]}
              shortNext={shortNext()}
              vatFree={vatFree}
              onChange={(lines) => edit({ lines })}
              onProduct={prices.productChosen}
              priceHint={prices.hint}
              priceLock={prices.lock}
              series={{ book, warehouseId: draft.warehouseId }}
              stockWarehouseId={priceChange ? undefined : draft.warehouseId}
              priceAt={creditNote ? undefined : { listId: draft.priceListId, on: draft.issueDate }}
              fold={folds ? { keep: (error?.cells ?? []).flatMap((cell) => (cell ? [cell.key] : [])) } : undefined}
            />
          </div>
        )}

        {tab === 'extra' && (
          <div role="tabpanel" id={`${tabIds}panel-extra`} aria-labelledby={`${tabIds}tab-extra`} className="document-fields">
            <label>
              {intl.formatMessage(message('form.field.dueDate'))}
              <input type="date" value={draft.dueDate} disabled={readOnly} onChange={(event) => edit({ dueDate: event.target.value })} />
            </label>
            <label data-field="exemptionBasis">
              {intl.formatMessage(message('form.field.exemptionBasis'))}
              <input
                type="text"
                aria-label={intl.formatMessage(message('form.field.exemptionBasis'))}
                value={draft.exemptionBasis}
                disabled={readOnly}
                aria-invalid={refused.some((one) => one.field === 'exemptionBasis') || undefined}
                onChange={(event) => edit({ exemptionBasis: event.target.value })}
              />
              {problems.under('exemptionBasis')}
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

/** Why the customer field holds what it holds; the line is announced, so it stays in place while empty. */
