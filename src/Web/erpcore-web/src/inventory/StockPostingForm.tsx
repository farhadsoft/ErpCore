import { useEffect, useEffectEvent, useId, useRef, useState } from 'react'
import { FormattedMessage, useIntl } from 'react-intl'
import { ForbiddenError } from '../auth/apiFetch'
import { useAuth } from '../auth/AuthProvider'
import { can, isLimited, onlyWarehouse, ownWarehouses } from '../auth/session'
import { useDocumentName, useDocumentWindow } from '../components/documentWindows'
import { useWindowState } from '../components/windowContext'
import { withTrace } from './withTrace'
import { productText } from '../catalog/productText'
import type { ConfirmDetail } from '../components/ConfirmDialog'
import { LeaveDialog } from '../components/LeaveDialog'
import { useShownRefusal } from '../components/useShownRefusal'
import { DecimalInput } from '../documents/DecimalInput'
import { DocumentHeading, FormButton, useDocumentKeys } from '../documents/DocumentChrome'
import { LineToolbar, useLineTable } from '../documents/LineTable'
import { PendingField } from '../documents/PendingField'
import { ReferenceSelect } from '../documents/ReferenceSelect'
import { useAsked } from '../documents/useAsked'
import { WarehouseSelect } from '../documents/WarehouseSelect'
import type { SelectionRow } from '../components/SelectionDialog'
import { useDisplayFormat } from '../i18n/displayFormat'
import { formatAmount, formatDate, formatMoney, formatQuantity } from '../i18n/format'
import { addDecimals, multiplyAndRound } from '../journal/decimal'
import { MarkConfirm } from '../journal/MarkConfirm'
import { PostConfirm } from '../journal/PostConfirm'
import { PayAfterReceipt } from '../payables/PayAfterReceipt'
import { WarnIcon } from '../journal/ZeroCostNote'
import { message, type MessageKey } from '../i18n/locale'
import { normalizeDecimal } from '../metadata/fields'
import { useCompanyDate, useOwnDayOnly } from '../today'
import { ProblemError, type MovedBy } from '../metadata/api'
import { answerLost } from '../sales/actionKeys'
import { KeptStrips } from '../kept/KeptStrips'
import { readKeptOpening, type KeptOpening } from '../kept/opening'
import { ownerOf, type KeptEntry } from '../kept/store'
import { useKeeping, useKeptForm } from '../kept/useKeptForm'
import { getCompany } from '../settings/api'
import { useUnsavedChanges } from '../unsaved'
import {
  createStockDraft,
  getStockDraft,
  keepsDrafts,
  markStockDraft,
  postStock,
  postStockDraft,
  saveStockDraft,
  type DocumentKind,
  type PostedStock,
  type PostingInput,
  type StockDraft,
  type StockDraftInput,
} from './api'
import { PostedPrint } from './PostedPrint'
import { StockDocumentView } from './StockDocumentView'
import { lastWarehouse, rememberWarehouse } from './lastWarehouse'
import { LineCode, QuantityEntry } from './LineProduct'
import { LineStock, neededOf, useLineStock } from './lineStock'
import { useInventoryFailure } from './useInventoryFailure'
import { blankLine, contentOf, holds, isBlank, NONE, type Choice, type LineDraft } from './stockDraft'
import { focusCell, refusedRows, type StockCell } from './stockRows'
import { useStockDraft, type StoredDraft } from './useStockDraft'
import { movedByText } from './movedByText'
import { useAverageCosts } from './averageCost'
import { SalePriceNote, useSalePrices } from './salePrice'
import { ProblemText } from '../components/ProblemText'
import { inSentence, type Said } from '../i18n/useProblemTitle'
import { Banner, LoadError, LockedNotice, saveFailure, Skeleton } from '../components/states'
import { usePhone } from '../components/usePhone'
import { EmployeeBar, EmployeeDialogs, EmployeeSelect } from '../employees/EmployeePicker'
import { pinnedBar } from '../components/pinnedBar'
import { BarSum } from '../documents/BarSum'
import { FillingNotes } from '../documents/FillingNotes'
import { closedNamed } from '../documents/postRefusal'
import { useEmployeeChoice } from '../employees/useEmployeeChoice'
import { listWarehouses, type WarehouseName } from '../sales/api'
import {
  named,
  NO_SERIES,
  seriesBody,
  seriesFault,
  seriesKey,
  takenElsewhere,
  type ProductSeries,
} from '../series/series'
import { SeriesField } from '../series/SeriesField'
import { useSeries } from '../series/useSeries'
import { useVatWords } from '../sales/useVatWords'

/** One thing that stops the post: a field left empty, one warehouse chosen twice, or a number of a line that will not do.
 * Opening stock also has a date of its own, and takes each product once. */
type Fault =
  | { id: string; kind: 'gap'; name: string }
  | { id: string; kind: 'noQuantity' | 'noUnitCost' | 'noSeries'; key: string }
  | { id: string; kind: 'sameWarehouse' | 'dateLate' | 'dateEarly' | 'futureDate' | 'oldDate' }
  | { id: string; kind: 'quantity' | 'unitCost'; line: number; key: string; typed: string }
  | { id: string; kind: 'duplicate'; line: number; key: string; first: number; product: string }
  | { id: string; kind: 'switchedOff'; line: number; key: string; series: string }

/** One line of the list of what to put right; with a cell, a click goes to it. */
type ToFix = { id: string; text: string; cell?: StockCell }

/** Where a link from a document leads: a section of the menu and an item in it. */
export type OpenItem = (sectionId: string, itemId: string, recordId?: string) => void

/** The first day the server takes for opening stock. */
const FIRST_AS_OF = '2000-01-01'

/** What the server's columns hold. */
const SUPPLIER_NUMBER_MAX = 64
const COMMENT_MAX = 500

// A service has no stock: the server refuses it with `inventory.product_not_stocked`.
const STOCKED = { field: 'kind', value: 'goods' }

/** The earliest date the server takes for a receipt. */
const EARLIEST_DATE = '2000-01-01'

/** A receipt dated further back than this is confirmed with its own warning: the year or month may be mistyped. */
const FAR_BACK_DAYS = 31

const daysBetween = (from: string, to: string) => (Date.parse(to) - Date.parse(from)) / 86_400_000

const isZero = (value: string) => !/[1-9]/.test(value)

/**
 * The numbers of the lines that cost 0, when the server warns of it: a receipt by its unit cost, an issue or a transfer by
 * what left the warehouse.
 */
function freeLines(kind: DocumentKind, answer: PostedStock): number[] {
  const receipt = kind === 'receipt'
  if (!answer.warnings?.includes(receipt ? 'unit_cost_zero' : 'issue_cost_zero')) return []
  const perLine = receipt ? answer.movements : answer.movements.filter((movement) => movement.quantity.startsWith('-'))
  return perLine.flatMap((movement, index) => {
    const cost = receipt ? movement.unitCost : movement.totalCost?.amount
    return cost != null && isZero(cost) ? [index + 1] : []
  })
}

// The columns keep four decimals; a fifth would be rounded away without a word.
const DECIMAL = /^\d{1,14}(\.\d{1,4})?$/
// Above zero, but finer than the columns keep.
const TOO_FINE = /^(?=.*[1-9])\d+\.\d{5,}$/

const TITLES: Record<DocumentKind, MessageKey> = {
  receipt: 'nav.item.goodsReceipt',
  issue: 'nav.item.goodsIssue',
  transfer: 'nav.item.transfer',
  opening: 'nav.item.openingStock',
}

/** How long "Saved" stays on the screen, in milliseconds. */
const NOTICE_TIME = 5000

type FormProps = { kind: DocumentKind; onClose: () => void; openItem?: OpenItem }

/**
 * A new Mədaxil, Məxaric, Yerdəyişmə or opening stock, or with `draftId` a saved receipt or transfer that is not posted yet
 * (ERPCO-832). An issue and opening stock are posted at once: the server keeps no draft of them. "New" starts the next one from
 * scratch; "Close" and "Post and close" go back to the journal.
 */
export function StockPostingForm({
  kind,
  onClose,
  openItem,
  draftId = null,
  kept = null,
}: FormProps & {
  draftId?: string | null
  /** The entry kept on this device that the form goes on with: opening stock only. */
  kept?: string | null
}) {
  const [document, setDocument] = useState(0)
  const [keptId, setKeptId] = useState(kept)
  const here = useDocumentWindow()
  const { visit } = useWindowState()
  // The draft to read; `n` tells one reading from the next.
  const [draft, setDraft] = useState(draftId ? { id: draftId, n: 0 } : null)
  // What was recorded here, and how often the window had been shown by then.
  const [stored, setStored] = useState<{ id: string; visit: number } | null>(null)
  // Somebody else posted the draft: there is nothing here to tell of it, so its document is shown at once.
  const [gone, setGone] = useState<string | null>(null)
  // In a window, a new document has a window of its own, and the recorded one keeps this one (decision 175).
  const onNew = () => {
    if (here) return here.open({ type: kind, id: null })
    setKeptId(null)
    setDraft(null)
    setGone(null)
    setDocument((n) => n + 1)
  }
  // The form says what was posted until the window is left. Shown again, it is the stored document, with its actions.
  const shownId = gone ?? (here && stored && visit > stored.visit ? stored.id : null)
  if (shownId) return <StockDocumentView kind={kind} id={shownId} openItem={openItem} onCreate={onNew} onClose={onClose} />
  const editor = {
    kind,
    openItem,
    onNew,
    onClose,
    onRecorded: (id: string) => setStored({ id, visit }),
    onReread: (id: string) => setDraft((current) => ({ id, n: (current?.n ?? 0) + 1 })),
    onGone: setGone,
    keptId,
    onRestore: (entry: KeptEntry) => {
      setKeptId(entry.id)
      setDocument((n) => n + 1)
    },
  }
  return draft ? <DraftEditor key={`draft${draft.n}`} id={draft.id} {...editor} /> : <PostingEditor key={document} {...editor} />
}

type EditorProps = FormProps & {
  onNew: () => void
  onRecorded: (id: string) => void
  /** The draft was changed by somebody else, and nothing is typed here: it is read again. */
  onReread: (id: string) => void
  /** The draft was posted by somebody else. */
  onGone: (id: string) => void
  keptId: string | null
  onRestore: (entry: KeptEntry) => void
}

/** Reads the draft, then hands it to the editor. */
function DraftEditor({ id, ...editor }: EditorProps & { id: string }) {
  const intl = useIntl()
  const { stored, posted, failure, retry } = useStockDraft(id)
  // Kept as first read: the names are read again with the window, and the form holds what was typed meanwhile.
  const [initial, setInitial] = useState<StoredDraft | null>(null)
  if (stored && !initial) setInitial(stored)
  const { onGone, onClose } = editor
  useEffect(() => {
    if (posted) onGone(id)
  }, [posted, id, onGone])

  if (initial) return <PostingEditor {...editor} initial={initial} />
  if (!failure) return <Skeleton />
  return (
    <section className="records document">
      <button type="button" className="journal-button" onClick={onClose}>
        {intl.formatMessage(message('form.close'))}
      </button>
      <LoadError
        text={intl.formatMessage(message('form.loadFailed'), { reason: failure.text })}
        cause={failure.cause}
        onRetry={retry}
      />
    </section>
  )
}

function PostingEditor({
  kind,
  onNew,
  onClose,
  openItem,
  onRecorded,
  onReread,
  onGone,
  keptId,
  onRestore,
  initial,
}: EditorProps & { initial?: StoredDraft }) {
  const intl = useIntl()
  const format = useDisplayFormat()
  const reason = useInventoryFailure()
  const { user } = useAuth()
  const opening = kind === 'opening'
  // The company's date, never the device's.
  const { today, retry: readToday } = useCompanyDate(undefined, opening || kind === 'receipt')
  // `null` until the user touches the date: a receipt then shows the company's today.
  const [restored] = useState(() => (opening ? readKeptOpening(ownerOf(user), keptId) : null))
  const [typedDate, setTypedDate] = useState<string | null>(restored?.typedDate ?? null)
  // Opening stock's date is typed, never offered: it means the start of that day.
  const asOf = typedDate ?? ''
  // Lines the server refused because their product has already moved in the warehouse, or has goods on the way to it.
  const [moved, setMoved] = useState<string[]>([])
  const [onTheWay, setOnTheWay] = useState(false)
  const [movedBy, setMovedBy] = useState<MovedBy>({})

  // A member limited to one shop starts with it (GH #620): a form they have not touched holds nothing to lose.
  const ownShop = onlyWarehouse(user)
  const [warehouse, setWarehouse] = useState<Choice>(
    () => restored?.warehouse ?? initial?.fields.warehouse ?? (ownShop ? { id: ownShop, label: '' } : NONE),
  )
  const [target, setTarget] = useState(initial?.fields.target ?? NONE)
  const [supplier, setSupplier] = useState(initial?.fields.supplier ?? NONE)
  const [supplierNumber, setSupplierNumber] = useState(initial?.fields.supplierNumber ?? '')
  const [comment, setComment] = useState(initial?.fields.comment ?? '')
  const ids = useId()
  const phone = usePhone()
  // A phone adds goods by one button under the lines and takes a line out by its own ✕ (ERPCO-946); opening stock keeps
  // the table's toolbar, as the desk does.
  const tap = phone && !opening
  const [lines, setLines] = useState<LineDraft[]>(() => {
    const first = restored?.lines ?? initial?.fields.lines ?? [blankLine()]
    return tap ? first.filter((line) => !isBlank(line)) : first
  })
  // A new receipt or issue on a phone starts with the warehouse last chosen there; a transfer keeps both fields empty.
  const owner = `${user?.userId ?? ''}.${user?.tenantId ?? ''}`
  const remembers = tap && (kind === 'receipt' || kind === 'issue')
  const [kept] = useState(() => (remembers && !initial && !ownShop ? lastWarehouse(owner) : ''))
  // The remembered warehouse, once it is known to be one this member may still choose.
  const [prefilled, setPrefilled] = useState('')
  const here = useDocumentWindow()
  const { visit } = useWindowState()
  // The draft as the server last answered it, and what the form held then; null until the first save.
  const [draft, setDraft] = useState<StockDraft | null>(initial?.draft ?? null)
  const [savedContent, setSavedContent] = useState(() => (initial ? contentOf(initial.fields) : ''))
  // What was sent since the last answered save and never answered: the server may hold any of it.
  const lost = useRef<StockDraftInput[]>([])
  // A post without a draft got no answer: the document may be in the books. A draft made now would post it a second time, so
  // there is no save any more, whatever a later try answers; only the same post, under the same source key.
  const [postLost, setPostLost] = useState(false)
  const [marking, setMarking] = useState(false)
  const [notice, setNotice] = useState<string | null>(null)
  // Which press the list of what to put right belongs to: a draft may lack what a posted document may not.
  const [asking, setAsking] = useState<'save' | 'post'>('post')
  const { book } = useSeries(lines.map((line) => line.productId))
  // Goods coming in may name a new series; goods going out take one the warehouse has.
  const seriesMode = kind === 'receipt' || kind === 'opening' ? 'receive' : 'pick'
  const [confirming, setConfirming] = useState<'post' | 'postClose' | null>(null)
  // What is under way: the line beside the buttons names it.
  const [doing, setDoing] = useState<'save' | 'post' | null>(null)
  const busy = doing !== null
  // A receipt's costs are in the company's own currency; without it they print with none.
  const [currency, setCurrency] = useState('')
  // `cells`: the lines a refusal speaks of, in the order of its list.
  const [error, setError] = useState<(Said & { cells?: StockCell[] }) | null>(null)
  // A refusal for lack of stock is a banner: nothing was posted, and the figures are in its sentence.
  const [short, setShort] = useState(false)
  // `posted`: recorded now; `recorded`: the server says it already was; `forbidden`: this user may not post. Each ends the form.
  const [end, setEnd] = useState<'posted' | 'recorded' | 'forbidden' | null>(null)
  const [answer, setAnswer] = useState<PostedStock | null>(null)
  // The recorded document that can be printed from here; none when the window closes with the post.
  const [paperId, setPaperId] = useState<string | null>(null)
  const [printNotices, setPrintNotices] = useState<HTMLElement | null>(null)
  // One source key for the life of the document: the server records it once, whatever is retried.
  const [sourceKey] = useState(() => restored?.sourceKey ?? `web:${kind}:${crypto.randomUUID()}`)
  // Opening stock has no draft on the server, so the device keeps what is typed (decision 222).
  const keeping = useKeptForm(keptId)
  const { keys } = keeping.form
  // `busy` only shows on the next render; a second click on the confirm button can arrive before it.
  const sending = useRef(false)
  const dateBox = useRef<HTMLInputElement>(null)
  // "Post and close" was confirmed: the window goes once the post is recorded, and stays to show any other answer.
  const closing = useRef(false)
  // "Close" was pressed on a filled document: ask before it is dropped.
  const [leaving, setLeaving] = useState(false)
  const form = useRef<HTMLElement>(null)
  // Nothing is chosen on a document that can no longer be posted (ERPCO-548).
  const draftEmployee = initial?.draft.employeeId ? { id: initial.draft.employeeId, name: initial.draft.employeeName ?? '' } : null
  const choice = useEmployeeChoice(end === null && !(initial && !can(user, 'inventory.write')), draftEmployee)
  // Another employee was picked here since the last save. The name shown on opening is nobody's change.
  const [picked, setPicked] = useState(false)
  const employee: typeof choice = {
    ...choice,
    choose: (id) => {
      if (id !== choice.employeeId) setPicked(true)
      choice.choose(id)
    },
  }

  const receipt = kind === 'receipt'
  const transfer = kind === 'transfer'
  // Goods go out of the chosen warehouse: its stock is always said, with no tick (decision 206).
  const leaves = transfer || kind === 'issue'
  // The server takes a comment on these two only.
  const commented = receipt || kind === 'issue'
  // The list of suppliers needs a right of its own; without it the receipt is posted without a supplier.
  const picksSupplier = receipt && can(user, 'parties.read')
  // A saved receipt keeps its date (ERPCO-1071). A member limited to shops writes a receipt on today's date only (decision 94).
  const keptDate = receipt && !isLimited(user) ? (draft?.savedOn ?? null) : null
  const dated = typedDate ?? keptDate
  // Only a receipt has a date to choose; empty while the server has not said what today is.
  const chosenDate = receipt ? (dated ?? today) : ''
  const ownDay = useOwnDayOnly(today)
  const farBack = chosenDate !== '' && today !== '' && daysBetween(chosenDate, today) > FAR_BACK_DAYS
  // A receipt and opening stock take the cost as typed; the others leave at the average.
  const costed = receipt || opening
  const filled =
    typedDate !== null ||
    warehouse.id !== (prefilled || ownShop) ||
    target.id !== '' ||
    supplier.id !== '' ||
    supplierNumber.trim() !== '' ||
    comment.trim() !== '' ||
    lines.some((line) => line.productId || line.quantity.trim() || line.unitCost.trim())
  const content = contentOf({ warehouse, target, supplier, supplierNumber, comment, lines })
  const redated = receipt && typedDate !== null && typedDate !== draft?.savedOn
  const changed = draft ? content !== savedContent || picked || redated : filled
  const savable = keepsDrafts(kind)
  // A draft can be opened with the right to read stock; changing and posting it takes the right to write.
  const viewOnly = draft !== null && !can(user, 'inventory.write')
  const unsaved = changed && end === null && !viewOnly
  const marked = draft?.deletionMarked === true
  useUnsavedChanges(unsaved)
  const onDevice = useKeeping(keeping, {
    active: opening,
    done: end === 'posted' || end === 'recorded',
    dirty: changed,
    stored: false,
    make: () => ({
      kind: 'opening',
      who: warehouse.label,
      count: lines.filter((line) => !isBlank(line)).length,
      data: { sourceKey, typedDate, warehouse, lines } satisfies KeptOpening,
    }),
  })
  useEffect(() => {
    if (!notice) return
    const timer = setTimeout(() => setNotice(null), NOTICE_TIME)
    return () => clearTimeout(timer)
  }, [notice])
  // The prefilled shop is known by its id only: its name is read once. A remembered warehouse is taken only if it is still
  // in use and this member's to choose.
  const prefill = useEffectEvent((list: readonly WarehouseName[]) => {
    if (ownShop) {
      const name = list.find((candidate) => candidate.id === ownShop)?.name
      if (name) setWarehouse((current) => (current.id === ownShop && !current.label ? { id: ownShop, label: name } : current))
      return
    }
    const found = ownWarehouses(user, list).find((candidate) => candidate.id === kept && candidate.isActive !== false)
    if (!found) return
    setPrefilled(found.id)
    setWarehouse((current) => (current.id ? current : { id: found.id, label: found.name }))
  })
  useEffect(() => {
    if (!ownShop && !kept) return
    const abort = new AbortController()
    listWarehouses(abort.signal).then(
      (list) => !abort.signal.aborted && prefill(list),
      () => undefined,
    )
    return () => abort.abort()
  }, [ownShop, kept])

  useEffect(() => {
    if (!costed) return
    const abort = new AbortController()
    getCompany(abort.signal).then(
      (company) => !abort.signal.aborted && setCurrency(company.baseCurrency),
      () => undefined,
    )
    return () => abort.abort()
  }, [costed])

  const shown = (value: string) => formatQuantity(value, format)
  const words = useVatWords(costed)
  const text = (key: MessageKey) => intl.formatMessage(message(words(key)))

  /** A lack-of-stock refusal speaks of the lines and the warehouse they leave: once either changes, it is no longer true. */
  function dropShortage() {
    if (moved.length > 0) {
      setMoved([])
      setError(null)
    }
    if (!short && !error?.cells) return
    setShort(false)
    setError(null)
  }

  const editLine = (key: string, patch: Partial<LineDraft>) => {
    dropShortage()
    setLines((current) => current.map((line) => (line.key === key ? { ...line, ...patch } : line)))
  }

  /** "Product (line 2)": what a line's field is called, on screen readers and in the list of what is missing. */
  const atLine = (key: MessageKey, line: number) =>
    intl.formatMessage(message('form.required.line'), { field: text(key), line })

  // On a phone a line with nothing typed into it is not part of the document.
  const sent = tap ? lines.filter((line) => !isBlank(line)) : lines

  const input = (): PostingInput => ({
    warehouseId: warehouse.id,
    ...(opening ? { asOf } : { targetWarehouseId: transfer ? target.id : null }),
    lines: sent.map((line) => ({
      productId: line.productId,
      quantity: normalizeDecimal(line.quantity.trim()),
      unitCost: costed ? normalizeDecimal(line.unitCost.trim()) : null,
      ...seriesBody(book.get(line.productId), line.series),
    })),
    sourceKey,
    // Only a chosen or a saved date is sent: an untouched one is the server's today, also when midnight passed with the form open.
    ...(receipt && dated ? { documentDate: dated } : {}),
    ...(supplier.id ? { supplierId: supplier.id } : {}),
    ...(supplierNumber.trim() ? { supplierDocumentNumber: supplierNumber.trim() } : {}),
    ...(comment.trim() ? { comment: comment.trim() } : {}),
    ...(employee.employeeId ? { employeeId: employee.employeeId } : {}),
  })

  // The price of a receipt against what the warehouse's stock costs (decision 209): only for who may see costs.
  const priceNote = useAverageCosts(
    lines.map((line) => line.productId),
    warehouse.id,
    receipt && end === null && !viewOnly && can(user, 'inventory.read') && can(user, 'inventory.cost.read'),
    currency,
  )
  const salePriceNote = useSalePrices(lines, today, receipt)

  /** The lines as the question before posting shows them. */
  const postedLines = () => ({
    lines: input().lines.map((line, index) => {
      const { key, productId, productLabel, unit, code, series, unitCost } = sent[index]
      const note = priceNote(productId, unitCost)
      return {
        key,
        name: productLabel,
        series: book.get(productId) ? series.name.trim() : null,
        code: code ?? null,
        unit: unit ?? null,
        quantity: line.quantity,
        unitCost: line.unitCost ?? undefined,
        warning: [note?.far ? note.said : null, salePriceNote(productId, unitCost)].filter(Boolean).join(' · ') || undefined,
      }
    }),
    // With a cost this user may not see, the question names none: half of them would read as all.
    cost: costed && !lines.some((line) => line.costKept) ? { currency } : undefined,
  })

  /** A line's cost as the server will round it; null while a figure is missing or will not do. */
  const amountOf = (line: LineDraft) => {
    const quantity = normalizeDecimal(line.quantity.trim())
    const unitCost = normalizeDecimal(line.unitCost.trim())
    return DECIMAL.test(quantity) && DECIMAL.test(unitCost) ? multiplyAndRound(quantity, unitCost, 2) : null
  }
  const money = (amount: string) => (currency ? formatMoney(amount, currency, format) : formatAmount(amount, format))
  const amounts = lines.map(amountOf)
  // A receipt shows one sum, what the books will say; only to who may see costs (ERPCO-807).
  const summed = opening || (receipt && can(user, 'inventory.cost.read'))
  const sumLabel = text(opening ? 'journal.column.totalCost' : 'journal.column.amountNet')
  // A line of a receipt nothing was typed into yet takes nothing from the sum of the others.
  const counted = receipt ? amounts.filter((_, index) => !isBlank(lines[index])) : amounts
  const total = counted.length > 0 && counted.every((amount) => amount !== null) ? addDecimals(counted) : null
  const totalText = total === null ? '—' : money(total)
  const filledLines = lines.filter((line) => line.productId).length

  /** What stops the post as the document stands now. */
  function faults(): Fault[] {
    const found: Fault[] = []
    const gap = (id: string, name: string) => found.push({ id, kind: 'gap', name })
    if (opening) {
      if (!asOf) gap('date', text('journal.column.date'))
      else if (today && asOf > today) found.push({ id: 'dateLate', kind: 'dateLate' })
      else if (asOf < FIRST_AS_OF) found.push({ id: 'dateEarly', kind: 'dateEarly' })
    }
    if (!warehouse.id) gap('warehouse', text(transfer ? 'posting.from' : 'form.field.warehouse'))
    if (transfer && !target.id) gap('target', text('posting.to'))
    // It cannot be added after posting. The server takes a receipt without one: from other clients and from a member who has no list to pick from.
    if (picksSupplier && !supplier.id) gap('supplier', text('form.field.supplier'))
    if (receipt && typedDate === '') gap('date', text('journal.column.date'))
    else if (today && chosenDate > today) found.push({ id: 'futureDate', kind: 'futureDate' })
    else if (chosenDate && chosenDate < EARLIEST_DATE) found.push({ id: 'oldDate', kind: 'oldDate' })
    if (sent.length === 0) gap('lines', text('form.required.lines'))
    input().lines.forEach((line, index) => {
      const own = sent[index]
      // The row's number as on screen.
      const n = lines.indexOf(own) + 1
      const { key } = own
      if (!line.productId) gap(`product:${key}`, atLine('form.line.product', n))
      else if (opening) {
        // One line a product, or one a series of a product kept by series.
        const sameAs = (other: (typeof lines)[number]) =>
          other.productId === line.productId &&
          (!book.get(line.productId) || seriesKey(other.series.name) === seriesKey(own.series.name))
        const first = lines.findIndex(sameAs)
        if (first < n - 1) {
          found.push({ id: `duplicate:${key}`, kind: 'duplicate', line: n, key, first: first + 1, product: own.productLabel })
        }
      }
      const series = book.get(line.productId)
      if (series) {
        const fault = seriesFault(series, own.series, seriesMode)
        if (fault === 'missing') found.push({ id: `series:${key}`, kind: 'noSeries', key })
        else if (fault) {
          const name = named(series.list, own.series.name)!.value
          found.push({ id: `switchedOff:${key}`, kind: 'switchedOff', line: n, key, series: name })
        }
      }
      // With a product to name, an empty box is its own entry and a click goes to it; with none it joins "Fill in".
      const empty = (field: 'quantity' | 'unitCost', kind: 'noQuantity' | 'noUnitCost', name: MessageKey) => {
        if (line.productId) found.push({ id: `${field}:${key}`, kind, key })
        else gap(`${field}:${key}`, atLine(name, n))
      }
      if (!line.quantity) empty('quantity', 'noQuantity', 'posting.quantity')
      else if (!DECIMAL.test(line.quantity) || !/[1-9]/.test(line.quantity)) {
        found.push({ id: `badQuantity:${key}`, kind: 'quantity', line: n, key, typed: own.quantity.trim() })
      }
      if (!costed) return
      if (own.costKept) return
      if (!line.unitCost) empty('unitCost', 'noUnitCost', 'posting.unitCost')
      // Opening stock has no free goods: its cost is above zero.
      else if (!DECIMAL.test(line.unitCost) || (opening && !/[1-9]/.test(line.unitCost))) {
        found.push({ id: `badUnitCost:${key}`, kind: 'unitCost', line: n, key, typed: own.unitCost.trim() })
      }
    })
    if (transfer && target.id !== '' && target.id === warehouse.id) found.push({ id: 'sameWarehouse', kind: 'sameWarehouse' })
    return found
  }

  /** What stops a save: the server takes a draft with a gap in it, but not without a warehouse or with a number that is none. */
  function saveFaults(): Fault[] {
    const found: Fault[] = []
    if (!warehouse.id) found.push({ id: 'warehouse', kind: 'gap', name: text(transfer ? 'posting.from' : 'form.field.warehouse') })
    lines.forEach((line, index) => {
      if (isBlank(line)) return
      const { key } = line
      if (!line.productId) found.push({ id: `product:${key}`, kind: 'gap', name: atLine('form.line.product', index + 1) })
      for (const kind of ['quantity', 'unitCost'] as const) {
        const typed = line[kind].trim()
        if (typed && !DECIMAL.test(normalizeDecimal(typed))) found.push({ id: `${kind}:${key}`, kind, line: index + 1, key, typed })
      }
    })
    if (transfer && target.id !== '' && target.id === warehouse.id) found.push({ id: 'sameWarehouse', kind: 'sameWarehouse' })
    return found
  }

  const toPost = useAsked(faults())
  const toSave = useAsked(savable ? saveFaults() : [])
  const wrong = asking === 'save' ? toSave : toPost
  const gaps = wrong.left.flatMap((fault) => (fault.kind === 'gap' ? [fault.name] : []))
  /** "Line 2, Sugar, P-1": how a list names a row, with what the row holds where a product is chosen. */
  const rowOf = (key: string) => {
    const index = lines.findIndex((line) => line.key === key)
    const line = lines[index]
    const product = line?.productId ? productText({ name: line.productLabel, code: line.code ?? null, unit: null }, '') : ''
    return { line: index + 1, product, hasProduct: product ? 'yes' : 'no' }
  }
  const sentence = (id: MessageKey, key: string, values?: Record<string, string>) =>
    intl.formatMessage(message(words(id)), { ...rowOf(key), ...values })
  // Everything to put right at once; a fault of a line has its own entry (decision 174).
  const toFix: ToFix[] = [
    ...(gaps.length > 0 ? [{ id: 'gaps', text: intl.formatMessage(message('form.required'), { fields: gaps.join(', ') }) }] : []),
    ...wrong.left.flatMap((fault): ToFix[] => {
      const { id } = fault
      switch (fault.kind) {
        case 'noQuantity':
          return [{ id, text: sentence('stockRefusal.noQuantity', fault.key), cell: { key: fault.key, field: 'quantity' } }]
        case 'noUnitCost':
          return [{ id, text: sentence('stockRefusal.noUnitCost', fault.key), cell: { key: fault.key, field: 'unitCost' } }]
        case 'noSeries':
          return [{ id, text: sentence('stockRefusal.noSeries', fault.key), cell: { key: fault.key, field: 'series' } }]
        case 'sameWarehouse':
          return [{ id, text: text('posting.sameWarehouse') }]
        case 'futureDate':
          return [{ id, text: text('refusal.inventory.date_in_future') }]
        case 'oldDate':
          return [{ id, text: text('refusal.inventory.date_before_floor') }]
        case 'dateLate':
          return [{ id, text: text('openingStock.fault.dateLate') }]
        case 'dateEarly':
          return [{ id, text: text('openingStock.fault.dateEarly') }]
        case 'quantity':
          return [
            {
              id,
              text: sentence('stockRefusal.quantity', fault.key, { typed: fault.typed }),
              cell: { key: fault.key, field: 'quantity' },
            },
          ]
        case 'unitCost':
          return [
            {
              id,
              text: sentence(opening ? 'stockRefusal.openingCost' : 'stockRefusal.unitCost', fault.key, { typed: fault.typed }),
              cell: { key: fault.key, field: 'unitCost' },
            },
          ]
        case 'duplicate':
          return [
            {
              id,
              text: intl.formatMessage(message('openingStock.fault.duplicate'), { ...fault }),
              cell: { key: fault.key, field: 'productId' },
            },
          ]
        case 'switchedOff':
          return [
            {
              id,
              text: sentence('stockRefusal.named', fault.key, {
                reason: intl.formatMessage(message('series.switchedOff'), { series: fault.series }),
              }),
              cell: { key: fault.key, field: 'series' },
            },
          ]
        default:
          return []
      }
    }),
  ]
  // With no row to go to, a receipt, issue or transfer says it all in one sentence; opening stock always lists.
  const listed = opening || toFix.some((fault) => fault.cell)
  const bad = (kind: 'quantity' | 'unitCost', key: string) => wrong.left.some((fault) => fault.kind === kind && fault.key === key)
  const noteAt = (kind: 'quantity' | 'unitCost', key: string) => {
    if (!opening || !wrong.left.some((fault) => fault.kind === kind && fault.key === key)) return null
    const typed = normalizeDecimal(lines.find((line) => line.key === key)?.[kind].trim() ?? '')
    return text(TOO_FINE.test(typed) ? 'openingStock.note.decimals' : 'openingStock.note.positive')
  }
  /** A switched-off name is said at once; a missing series only once the post was asked for. */
  const seriesNote = (line: LineDraft, series: ProductSeries) => {
    const fault = seriesFault(series, line.series, seriesMode)
    if (fault === 'switchedOff') {
      return intl.formatMessage(message('series.switchedOff'), { series: named(series.list, line.series.name)!.value })
    }
    return fault === 'missing' && wrong.left.some((found) => found.id === `series:${line.key}`) ? text('series.missing') : null
  }
  const lateDate = opening && wrong.left.some((fault) => fault.kind === 'dateLate')
  // A line with its own facts says them after its number (decision 174); any other is named by number and product.
  const cellText = ({ key, own }: StockCell) =>
    own
      ? sentence('lineRefusal.item', key, { reason: reason(own, lines.find((line) => line.key === key)?.unit).text })
      : sentence('stockRefusal.row', key)
  const alert = error && { ...error, items: error.cells?.map(cellText) ?? error.items }
  const [holdRefusal, showRefusal] = useShownRefusal(error)

  function goToRow(index: number) {
    const cell = error?.cells?.[index]
    if (cell) focusCell(form.current, cell)
  }

  /** Asks before posting; an incomplete document is told what it lacks instead. */
  function ask(action: 'post' | 'postClose') {
    setError(null)
    setNotice(null)
    setAsking('post')
    // An untouched date is read again, so the form and the question show the day the server will give the receipt.
    if (receipt && typedDate === null) readToday()
    setMoved([])
    if (toPost.ask()) setConfirming(action)
    else showRefusal()
  }

  const draftInput = (saved: LineDraft[]): StockDraftInput => ({
    kind: transfer ? 'transfer' : 'receipt',
    warehouseId: warehouse.id,
    targetWarehouseId: (transfer && target.id) || null,
    supplierId: supplier.id || null,
    supplierDocumentNumber: supplierNumber.trim() || null,
    comment: comment.trim() || null,
    employeeId: employee.employeeId ?? null,
    ...(receipt && dated ? { documentDate: dated } : {}),
    lines: saved.map((line) => ({
      // The id makes the server keep a cost this user may not see, so it goes only with such a line.
      ...(line.costKept && line.id ? { id: line.id } : {}),
      productId: line.productId,
      quantity: normalizeDecimal(line.quantity.trim()) || null,
      unitCost: (receipt && normalizeDecimal(line.unitCost.trim())) || null,
      ...(line.stateId ? { stateId: line.stateId } : {}),
      ...seriesBody(book.get(line.productId), line.series),
    })),
  })

  /** Stores what is on screen and answers with the draft the server now holds. */
  async function save(): Promise<StockDraft> {
    const saved = lines.filter((line) => !isBlank(line))
    const body = draftInput(saved)
    const create = (input: StockDraftInput) => keys.run(JSON.stringify(input), (key) => createStockDraft(input, key))
    let now = draft
    const first = lost.current.at(0)
    // The first save may have made a draft before its answer was lost: the same request gives that one, not a second.
    if (!now && first && JSON.stringify(first) !== JSON.stringify(body)) {
      now = await create(first).catch((cause: unknown) => {
        if (answerLost(cause)) throw cause
        return null
      })
      lost.current = []
      if (now) setDraft(now)
    }
    let next: StockDraft
    try {
      next = now ? await replace(now, body) : await create(body)
    } catch (cause) {
      if (answerLost(cause)) lost.current.push(body)
      throw cause
    }
    lost.current = []
    setPicked(false)
    if (next.employeeId) choice.keep({ id: next.employeeId, name: next.employeeName ?? '' })
    setDraft(next)
    // A date box left empty now shows the date the server gave.
    if (typedDate === '') setTypedDate(null)
    setSavedContent(content)
    // Each save gives the lines new ids, in the order they were sent.
    const ids = new Map(saved.map((line, index) => [line.key, next.lines[index]?.id]))
    setLines((current) => current.map((line) => ({ ...line, id: ids.get(line.key) })))
    return next
  }

  /** An older version is refused. When it is older only because of our own save whose answer was lost, the save goes on. */
  async function replace(now: StockDraft, body: StockDraftInput): Promise<StockDraft> {
    try {
      return await saveStockDraft(now.id, body, now.version)
    } catch (cause) {
      const sent = lost.current
      const stale = cause instanceof ProblemError && cause.code === 'inventory.draft_stale'
      if (!stale || sent.length === 0 || body.lines.some((line) => line.id)) throw cause
      const stored = await getStockDraft(now.id).catch(() => null)
      if (!stored || !sent.some((one) => holds(stored, one))) throw cause
      return saveStockDraft(now.id, body, stored.version)
    }
  }

  /** Somebody posted the draft meanwhile, or this form did and never heard of it. */
  function endsPosted(cause: unknown): boolean {
    if (!(cause instanceof ProblemError)) return false
    if (cause.code !== 'inventory.already_posted' && cause.code !== 'inventory.draft_posted') return false
    setEnd('recorded')
    if (draft) onRecorded(draft.id)
    return true
  }

  function saveRefused(cause: unknown) {
    if (endsPosted(cause) || employee.refused(cause)) return
    const cells = refusedRows(cause, lines.filter((line) => !isBlank(line)))
    const said = inSentence(reason(cause), (words) => saveFailure(intl, words))
    setError({ ...withTrace(said, cause), ...(cells.length > 0 ? { cells } : {}) })
  }

  async function onSave() {
    if (sending.current) return
    setError(null)
    setShort(false)
    setMoved([])
    setNotice(null)
    setAsking('save')
    if (!toSave.ask()) return showRefusal()
    if (!draft || changed || lost.current.length > 0) {
      sending.current = true
      setDoing('save')
      try {
        await save()
      } catch (cause) {
        return saveRefused(cause)
      } finally {
        sending.current = false
        setDoing(null)
      }
    }
    setNotice(text('form.saved'))
  }

  async function onMark(value: boolean) {
    setMarking(false)
    if (!draft || sending.current) return
    setError(null)
    setNotice(null)
    sending.current = true
    setDoing('save')
    try {
      const next = await markStockDraft(draft.id, value)
      // The mark asks for no version. One further on than our own means a colleague saved: ours stays, so that a save is refused.
      setDraft({ ...next, version: next.version <= draft.version + 1 ? next.version : draft.version })
    } catch (cause) {
      if (!endsPosted(cause)) {
        setError(inSentence(reason(cause), (said) => intl.formatMessage(message('journal.mark.failed'), { reason: said })))
      }
    } finally {
      sending.current = false
      setDoing(null)
    }
  }

  /** Posts what is saved: nothing of the form but the date and the employee. */
  async function postDraft(stored: StockDraft): Promise<PostedStock> {
    const body = {
      version: stored.version,
      ...(employee.employeeId ? { employeeId: employee.employeeId } : {}),
      ...(receipt && dated ? { documentDate: dated } : {}),
    }
    return keys.run(JSON.stringify({ id: stored.id, ...body }), (key) => postStockDraft(stored.id, body, key))
  }

  async function post(close: boolean) {
    if (sending.current) return
    sending.current = true
    closing.current = close
    setConfirming(null)
    setError(null)
    setShort(false)
    setMoved([])
    setDoing('post')
    const body = input()
    // The save before the post failed: the document is not posted for sure, and the message says what was not saved.
    // A first save whose answer was lost may have made a draft: then it is that draft that is posted, not a second document.
    let saving = lost.current.length > 0 || (draft !== null && changed)
    let direct = false
    try {
      // A retry of the same content replays the stored answer; changed content takes a new key and meets the source key instead.
      let result: PostedStock
      const stored = saving ? await save() : draft
      saving = false
      if (stored) {
        result = await postDraft(stored)
      } else {
        direct = true
        result = await keys.run(JSON.stringify(body), (idempotencyKey) => postStock(kind, body, idempotencyKey))
      }
      // Recorded: nothing to go on with.
      keeping.form.drop()
      setAnswer(result)
      setEnd('posted')
      if (result.documentId && !close) {
        setPaperId(result.documentId)
        onRecorded(result.documentId)
      }
    } catch (cause) {
      if (direct && answerLost(cause)) setPostLost(true)
      if (saving) {
        saveRefused(cause)
      } else if (endsPosted(cause)) {
        // Said by the form's own line.
      } else if (!employee.refused(cause)) {
        const notReceived = cause instanceof ProblemError && cause.code === 'inventory.opening_stock_not_received'
        if (cause instanceof ProblemError && (cause.code === 'inventory.opening_stock_moved' || notReceived)) {
          setOnTheWay(notReceived)
          setMovedBy(cause.movedBy ?? {})
          // The server names every such line by its place in what was sent.
          setMoved(
            Object.keys(cause.errors).flatMap((pointer) => {
              const found = /^\/lines\/(\d+)\//.exec(pointer)
              const line = found && sent[Number(found[1])]
              return line ? [line.key] : []
            }),
          )
        }
        if (cause instanceof ForbiddenError) setEnd('forbidden')
        setShort(cause instanceof ProblemError && cause.shortage !== undefined)
        const answered =
          cause instanceof ForbiddenError ||
          (cause instanceof ProblemError && cause.status < 500 && cause.code !== 'idempotency.in_progress')
        // A shortage counts in the unit of the line that is short.
        const lacked = cause instanceof ProblemError ? cause.shortage?.productId : undefined
        const worded = inSentence(reason(cause, lines.find((line) => line.productId === lacked)?.unit), (said) =>
          intl.formatMessage(message(answered ? 'form.postError' : 'posting.unknownOutcome'), {
            reason: said,
            journal: text(TITLES[kind]),
          }),
        )
        // Only a receipt's date is chosen, so only its refusal can say "change the date".
        const failed = receipt
          ? closedNamed(intl, format, worded, cause, { name: text(TITLES[kind]), date: chosenDate, party: supplier.label })
          : worded
        const cells = refusedRows(cause, sent)
        setError({ ...withTrace(failed, cause), ...(cells.length > 0 ? { cells } : {}) })
      }
    }
    sending.current = false
    setDoing(null)
  }

  const title = answer?.number ? `${text(TITLES[kind])} ${answer.number}` : text(TITLES[kind])
  const date = answer?.documentDate ? formatDate(answer.documentDate, format) : null
  const locked = busy || end !== null || viewOnly
  const posted = end === 'posted'
  const recorded = posted || end === 'recorded'
  // Decision 229: a draft's date of another day is kept, said, and changed by the user alone.
  const otherDay = end === null && !viewOnly && today !== '' && keptDate !== today && chosenDate === keptDate ? keptDate : null
  // While the document is being entered only; a refusal reads again, as the stock may be what it is about.
  const stockOf = useLineStock(
    lines.map((line) => line.productId),
    leaves && end === null && !viewOnly && warehouse.id !== '' && can(user, 'inventory.read'),
    error,
  )
  const saveReason = postLost ? text('stockDraft.postLost') : null
  const markedReason = marked ? text('journal.reason.markedNoPost') : null
  // Where this document is listed once it is recorded: its own journal.
  const journal = { journal: text(TITLES[kind]) }
  // Recorded, the window is that document's: opening it from the journal shows this window.
  useDocumentName(answer?.documentId ?? draft?.id ?? null, {
    number: answer?.number,
    party: supplier.label || warehouse.label || undefined,
    date: date ?? (chosenDate ? formatDate(chosenDate, format) : undefined),
    posted: recorded,
  })

  // After the render that shows it posted, so the window no longer counts as unsaved work when it is closed.
  useEffect(() => {
    if (!posted || !closing.current) return
    closing.current = false
    onClose()
  }, [posted, onClose])

  // Shown again with nothing typed, a draft that somebody changed is read again, and one that was posted is its document
  // (decision 122). With something typed it stays, and the server refuses a save over the other one.
  const readAt = useRef(visit)
  const settle = useEffectEvent((version: number | null) => {
    if (!draft || changed || busy || end !== null) return
    if (version === null) onGone(draft.id)
    else if (version !== draft.version) onReread(draft.id)
  })
  const reread = useEffectEvent((signal: AbortSignal) => {
    if (!here || !draft || changed || busy || end !== null) return
    getStockDraft(draft.id, signal).then(
      (next) => !signal.aborted && settle(next.version),
      (cause: unknown) =>
        !signal.aborted && cause instanceof ProblemError && cause.code === 'inventory.draft_posted' && settle(null),
    )
  })
  useEffect(() => {
    if (readAt.current === visit) return
    readAt.current = visit
    const abort = new AbortController()
    reread(abort.signal)
    return () => abort.abort()
  }, [visit])

  const leave = () => (unsaved ? setLeaving(true) : onClose())

  useDocumentKeys(form, {
    postClose: locked || marked ? undefined : () => ask('postClose'),
    // An issue and opening stock have no draft; the key is still taken, so the page is never "saved".
    save: () => {
      if (savable && !locked && !postLost) void onSave()
    },
    close: leave,
  })

  /** What a question says it is about. */
  const facts: ConfirmDetail[] = [
    [text('confirm.detail.document'), title],
    [text('journal.column.date'), opening || chosenDate ? formatDate(opening ? asOf : chosenDate, format) : null],
    [text(transfer ? 'posting.from' : 'form.field.warehouse'), warehouse.label],
    [text('posting.to'), transfer ? target.label : null],
    [text('form.field.supplier'), supplier.label || null],
    [text('form.field.supplierDocument'), supplierNumber.trim() || null],
    [text('form.field.comment'), comment.trim() || null],
    [text('employee.label'), employee.name],
  ]

  const table = useLineTable({
    keys: lines.map((line) => line.key),
    readOnly: end !== null || viewOnly,
    onAdd: () => setLines((current) => [...current, blankLine()]),
    onRemove: (key) => {
      dropShortage()
      setLines((current) => current.filter((line) => line.key !== key))
    },
  })

  // The list gives the focus back to the button a frame after it closes: the quantity takes it after that.
  const focusQuantity = (key: string) =>
    requestAnimationFrame(() =>
      requestAnimationFrame(() => {
        const box = form.current?.querySelector<HTMLInputElement>(`tr[data-line="${key}"] [data-field="quantity"] input`)
        box?.focus()
        box?.scrollIntoView?.({ block: 'center' })
      }),
    )

  /** A phone's line is made by the choice of its product, so none waits empty. */
  function addGoods(productId: string, productLabel: string, row?: SelectionRow) {
    const line = { ...blankLine(), productId, productLabel, unit: row?.unitCode, code: row?.code }
    dropShortage()
    setLines((current) => [...current, line])
    focusQuantity(line.key)
  }

  function removeLine(key: string) {
    dropShortage()
    setLines((current) => current.filter((line) => line.key !== key))
    // The button that was pressed is gone with its line.
    form.current?.querySelector<HTMLElement>('.line-add button')?.focus({ preventScroll: true })
  }

  /** The first note of a receipt: a wide screen has it over the refusals, a phone folded with the others. */
  const startHint = receipt && !recorded && (
    <p className="form-hint">
      {can(user, 'inventory.opening') ? (
        <FormattedMessage
          id="openingStock.hint.receipt"
          values={{
            link: (words) =>
              openItem ? (
                <button type="button" onClick={() => openItem('warehouse', 'warehouse.opening')}>
                  {words}
                </button>
              ) : (
                words
              ),
          }}
        />
      ) : (
        text('openingStock.hint.receiptNoRight')
      )}
    </p>
  )

  return (
    <section className="records document" aria-busy={busy} ref={form}>
      <DocumentHeading
        title={title}
        date={date}
        status={
          recorded
            ? { state: 'posted', text: text('sales.status.posted') }
            : marked
              ? { state: 'marked', text: text('journal.marked') }
              : { state: 'draft', text: text('sales.status.draft') }
        }
        unsaved={unsaved}
        saved={draft && !recorded ? text('stockDraft.saved') : undefined}
        kept={onDevice}
      />
      {opening && restored === null && !filled && end === null && (
        <KeptStrips kind="opening" except={keeping.form.id} onRestore={onRestore} onElsewhere={here?.close} />
      )}

      <div className="journal-toolbar list-toolbar" role="toolbar" aria-label={title}>
        {/* A recorded document cannot be posted again: its posting buttons are gone and "New" is the main action. */}
        {recorded ? (
          <>
            <button type="button" className="journal-button primary" onClick={onNew}>
              + {text('journal.action.create')}
            </button>
            {paperId && (kind === 'receipt' || kind === 'transfer') && (
              <PostedPrint kind={kind} id={paperId} notices={printNotices} />
            )}
          </>
        ) : viewOnly ? null : (
          <>
            <span className="document-primary" ref={pinnedBar}>
              {/* The bar on a phone says what the totals block under the lines says. */}
              {phone && (summed && can(user, 'inventory.cost.read') ? <BarSum label={sumLabel} amount={totalText} lines={filledLines} form={form} /> : <BarSum lines={filledLines} />)}
              {phone && <EmployeeBar choice={employee} />}
              <FormButton text={text('form.action.postClose')} shortcut="postClose" primary busy={locked} offReason={markedReason} onClick={() => ask('postClose')} />
              {savable && <FormButton text={text('form.action.save')} shortcut="save" busy={locked} offReason={saveReason} onClick={() => void onSave()} />}
            </span>
            <FormButton text={text('journal.action.post')} busy={locked} offReason={markedReason} onClick={() => ask('post')} />
            {draft && (
              <FormButton
                text={text(marked ? 'journal.action.unmark' : 'journal.action.markDeleted')}
                busy={locked}
                onClick={() => (marked ? void onMark(false) : setMarking(true))}
              />
            )}
          </>
        )}
        <span className="posting-progress muted" aria-live="polite">
          {doing ? text(doing === 'save' ? 'transit.saving' : 'posting.progress') : ''}
        </span>
        <span className="journal-toolbar-end">
          <FormButton text={text('form.close')} shortcut="close" onClick={leave} />
        </span>
      </div>
      {paperId && <div ref={setPrintNotices} />}

      {!phone && startHint}

      {!recorded && !viewOnly && (
        <EmployeeDialogs choice={employee} warehouseId={warehouse.id} place={warehouse.label || undefined} />
      )}
      {leaving && (
        <LeaveDialog
          onLeave={() => {
            keeping.form.drop()
            onClose()
          }}
          onStay={() => setLeaving(false)}
        />
      )}
      {confirming && (
        <PostConfirm
          details={facts}
          lines={postedLines()}
          consequence={
            opening
              ? 'openingStock.confirm'
              : transfer
                ? 'posting.confirm.transfer'
                : // A receipt can be cancelled afterwards by who holds the right (ERPCO-752, point 6).
                  kind === 'receipt' && can(user, 'inventory.receipt.cancel')
                  ? farBack
                    ? 'posting.confirm.receiptFarBack'
                    : 'posting.confirm.receipt'
                  : farBack
                    ? 'posting.confirm.farBack'
                    : 'posting.confirm.ledger'
          }
          onConfirm={() => void post(confirming === 'postClose')}
          onCancel={() => setConfirming(null)}
        />
      )}
      {marking && <MarkConfirm details={facts} onConfirm={() => void onMark(true)} onCancel={() => setMarking(false)} />}
      {viewOnly && <LockedNotice>{text('stockDraft.viewOnly')}</LockedNotice>}
      {notice && (
        <p role="status" className="toast">
          {notice}
        </p>
      )}
      {toFix.length > 0 && !error && !listed && (
        <p role="alert" className="error" ref={holdRefusal}>
          {toFix.map((fault, i) => (i < toFix.length - 1 ? fault.text.replace(/\.$/, '') : fault.text)).join('. ')}
        </p>
      )}
      {toFix.length > 0 && !error && listed && (
        <div role="alert" className="error refusal-list" ref={holdRefusal}>
          <p>{text(asking === 'save' ? 'stockDraft.fix' : 'openingStock.fix')}</p>
          <ul>
            {toFix.map(({ id, text: said, cell }) => (
              <li key={id}>
                {cell ? (
                  <button type="button" onClick={() => focusCell(form.current, cell)}>
                    {said}
                  </button>
                ) : (
                  said
                )}
              </li>
            ))}
          </ul>
        </div>
      )}
      {moved.length > 0 && (
        <Banner role="alert">
          <div className="refusal-list">
            <p>{text(onTheWay ? 'openingStock.notReceived.intro' : 'openingStock.moved.intro')}</p>
            <ul>
              {lines.map((line, index) =>
                moved.includes(line.key) ? (
                  <li key={line.key}>
                    {intl.formatMessage(message('openingStock.moved.line'), {
                      line: index + 1,
                      product: line.productLabel,
                      warehouse: warehouse.label,
                    })}
                    <div>{movedByText(intl, movedBy[line.productId])}</div>
                  </li>
                ) : null,
              )}
            </ul>
            <p>
              {text(onTheWay ? 'openingStock.notReceived.next' : 'openingStock.moved.next')}{' '}
              {openItem && (
                <button type="button" onClick={() => openItem('warehouse', 'warehouse.movements')}>
                  {text('openingStock.moved.link')}
                </button>
              )}
            </p>
          </div>
        </Banner>
      )}
      {alert &&
        moved.length === 0 &&
        (short ? (
          <Banner role="alert" ref={holdRefusal}>
            <ProblemText said={alert} onItem={goToRow} />
          </Banner>
        ) : (
          <div role="alert" className="error form-refusal" ref={holdRefusal}>
            <ProblemText said={alert} onItem={alert.cells && goToRow} />
          </div>
        ))}
      {end === 'recorded' && (
        <p role="alert" className="error">
          {intl.formatMessage(message('posting.alreadyPosted'), journal)}
        </p>
      )}
      {posted && (
        <p role="status" className="muted">
          {intl.formatMessage(message('posting.done'), journal)}
        </p>
      )}
      {posted && receipt && supplier.id && <PayAfterReceipt supplierId={supplier.id} />}
      {answer &&
        freeLines(kind, answer).map((place) => {
          // The server counts what it was sent, which has no blank row; the row is named by its number on screen (decision 174).
          const own = lines.filter((line) => !isBlank(line))[place - 1]
          return (
            <Banner key={place} role="alert">
              <WarnIcon />
              {intl.formatMessage(message(receipt ? 'stockDoc.zeroCost.receipt' : 'stockDoc.zeroCost.issue'), {
                line: own ? lines.indexOf(own) + 1 : place,
                product: productText({ name: own?.productLabel ?? '', code: own?.code ?? null, unit: null }, text('sales.missing')),
              })}
            </Banner>
          )
        })}
      <FillingNotes>
        {phone && startHint}
        {!costed && <p className="muted">{text('posting.averageCost')}</p>}
        {opening && !recorded && <p className="muted">{text('openingStock.date.hint')}</p>}
        {costed && !recorded && <p className="muted">{text('posting.unitCost.hint')}</p>}

        {picksSupplier && !recorded && (
          <p className="muted" id={`${ids}supplier`}>
            {text('posting.supplier.hint')}
          </p>
        )}
        {commented && !recorded && (
          <p className="muted" id={`${ids}comment`}>
            {text('form.field.comment.hint')}
          </p>
        )}
      </FillingNotes>

      {/* Locked while a request is out, so what is on screen stays what was sent. */}
      {otherDay && (
        <p className="state-banner kept-date">
          {intl.formatMessage(message('stockDraft.savedDate'), { date: formatDate(otherDay, format) })}
          <button
            type="button"
            disabled={busy}
            onClick={() => {
              setError(null)
              setTypedDate(today)
              dateBox.current?.focus()
            }}
          >
            {text('stockDraft.useToday')}
          </button>
        </p>
      )}
      <fieldset className="form-body" disabled={locked}>
        <div className="document-fields">
          {/* The server gives both when it posts, so until then there is no box for either. */}
          {answer?.number ? (
            <label>
              {text('journal.column.number')}
              <input type="text" readOnly value={answer.number} />
            </label>
          ) : (
            !recorded && <PendingField label={text('journal.column.number')} />
          )}
          {opening && !recorded ? (
            <label>
              {text('journal.column.date')}
              <input
                type="date"
                aria-label={text('journal.column.date')}
                aria-invalid={lateDate || undefined}
                min={FIRST_AS_OF}
                max={today || undefined}
                value={asOf}
                onChange={(event) => setTypedDate(event.target.value)}
              />
              {lateDate && (
                <small className="field-note">
                  {intl.formatMessage(message('openingStock.note.dateLate'), { today: formatDate(today, format) })}
                </small>
              )}
            </label>
          ) : date ? (
            <label>
              {text('journal.column.date')}
              <input type="text" readOnly value={date} />
            </label>
          ) : receipt && !recorded ? (
            <label>
              {text('journal.column.date')}
              <input
                ref={dateBox}
                type="date"
                value={chosenDate}
                min={EARLIEST_DATE}
                max={today || undefined}
                {...ownDay}
                onChange={(event) => {
                  setError(null)
                  setTypedDate(event.target.value)
                }}
              />
            </label>
          ) : (
            !recorded && <PendingField label={text('journal.column.date')} />
          )}
          <label>
            {text(transfer ? 'posting.from' : 'form.field.warehouse')}
            <WarehouseSelect
              ariaLabel={text(transfer ? 'posting.from' : 'form.field.warehouse')}
              value={warehouse.id}
              label={warehouse.label}
              disabled={locked}
              activeOnly
              onChange={(id, label) => {
                dropShortage()
                setWarehouse({ id, label })
                if (remembers && id) rememberWarehouse(owner, id)
              }}
            />
            {prefilled && warehouse.id === prefilled && !recorded && <small className="muted">{text('posting.lastWarehouse')}</small>}
          </label>
          {transfer && (
            <label>
              {text('posting.to')}
              <WarehouseSelect
                ariaLabel={text('posting.to')}
                value={target.id}
                label={target.label}
                disabled={locked}
                activeOnly
                anyWarehouse
                onChange={(id, label) => setTarget({ id, label })}
              />
            </label>
          )}
          {picksSupplier && (
            <label>
              {text('form.field.supplier')}
              <ReferenceSelect
                entity="supplier"
                ariaLabel={text('form.field.supplier')}
                value={supplier.id}
                label={supplier.label}
                disabled={locked}
                onChange={(id, label) => {
                  setError(null)
                  setSupplier({ id, label })
                }}
              />
            </label>
          )}
          {receipt && !picksSupplier && supplier.label && (
            <label>
              {text('form.field.supplier')}
              <input type="text" readOnly value={supplier.label} />
            </label>
          )}
          {receipt && (
            <label>
              {text('form.field.supplierDocument')}
              <input
                type="text"
                maxLength={SUPPLIER_NUMBER_MAX}
                value={supplierNumber}
                onChange={(event) => setSupplierNumber(event.target.value)}
              />
            </label>
          )}
          {commented && (
            <label>
              {text('form.field.comment')}
              <input
                type="text"
                maxLength={COMMENT_MAX}
                aria-describedby={recorded ? undefined : `${ids}comment`}
                value={comment}
                onChange={(event) => setComment(event.target.value)}
              />
            </label>
          )}
          {!phone && !recorded && !viewOnly && <EmployeeSelect choice={employee} warehouseId={warehouse.id} />}
          {answer?.employeeName && (
            <label>
              {text('employee.label')}
              <input type="text" readOnly value={answer.employeeName} />
            </label>
          )}
        </div>

        <div className="line-panel">
          {!tap && (
            <LineToolbar
              table={table}
              removeName={intl.formatMessage(message('form.line.remove'), {
                product: lines.find((line) => line.key === table.current)?.productLabel || text('form.line.noProduct'),
              })}
            />
          )}
        <table className="document-lines" data-cards {...table.tableProps}>
          <thead>
            <tr>
              <th>{text('form.line.no')}</th>
              <th>{text('form.line.product')}</th>
              <th className="amount">{text('posting.quantity')}</th>
              {costed && <th className="amount">{text('posting.unitCost')}</th>}
              {summed && <th className="amount">{sumLabel}</th>}
              {tap && !table.readOnly && (
                <th>
                  <span className="visually-hidden">{text('form.line.delete')}</span>
                </th>
              )}
            </tr>
          </thead>
          <tbody>
            {lines.map((line, index) => {
              const n = index + 1
              const duplicate = wrong.left.find((fault) => fault.kind === 'duplicate' && fault.key === line.key)
              const badQuantity = noteAt('quantity', line.key)
              const badUnitCost = noteAt('unitCost', line.key)
              const amount = amounts[index]
              const series = book.get(line.productId)
              const price = priceNote(line.productId, line.unitCost)
              const aboveSale = salePriceNote(line.productId, line.unitCost)
              const priceSaid = (price || aboveSale) && (
                <>
                  {price && (
                    <small id={`${ids}price${line.key}`} className={price.far ? 'line-stock price-far' : 'line-stock'}>
                      {price.said}
                    </small>
                  )}
                  {aboveSale && (
                    <SalePriceNote id={`${ids}sale${line.key}`} said={aboveSale} productId={line.productId} openItem={openItem} />
                  )}
                </>
              )
              return (
                <tr key={line.key} {...table.rowProps(line.key)} data-refused={error?.cells?.some((cell) => cell.key === line.key) || undefined}>
                  <td data-card="index">{n}</td>
                  <td data-card="title" data-field="productId" data-label={text('form.line.product')}>
                    {/* A phone's card names its goods; another product is another line. */}
                    {tap && line.productId ? (
                      <strong className="line-name">{line.productLabel}</strong>
                    ) : (
                      <ReferenceSelect
                        entity="product"
                        only={STOCKED}
                        ariaLabel={atLine('form.line.product', n)}
                        value={line.productId}
                        label={line.productLabel}
                        disabled={locked}
                        forLine
                        stockAt={{ warehouseId: warehouse.id, needed: leaves ? line.quantity : undefined, always: leaves }}
                        onChange={(productId, productLabel, row) =>
                          editLine(line.key, {
                            productId,
                            productLabel,
                            unit: row?.unitCode,
                            code: row?.code,
                            ...(productId === line.productId ? {} : { series: NO_SERIES, stateId: undefined, costKept: undefined, costHidden: undefined }),
                          })
                        }
                      />
                    )}
                    <LineCode code={line.code} />
                    {series && (
                      <SeriesField
                        series={series}
                        mode={seriesMode}
                        warehouseId={warehouse.id}
                        unit={line.unit}
                        value={line.series}
                        ariaLabel={atLine('series.label', n)}
                        disabled={locked}
                        note={seriesNote(line, series)}
                        // A series' stock counts New goods only, so a line of another state is measured against none of it.
                        needed={line.stateId ? undefined : line.quantity}
                        taken={
                          seriesMode === 'pick' && !line.stateId
                            ? takenElsewhere(
                                lines.map((one) => ({
                                  productId: one.productId,
                                  seriesId: one.stateId ? undefined : one.series.id,
                                  quantity: one.quantity,
                                })),
                                index,
                              )
                            : undefined
                        }
                        leftHidden={end !== null || viewOnly || !!line.stateId}
                        onChange={(value) => editLine(line.key, { series: value })}
                      />
                    )}
                    {duplicate?.kind === 'duplicate' && (
                      <small className="field-note">
                        {intl.formatMessage(message('openingStock.note.duplicate'), { first: duplicate.first })}
                      </small>
                    )}
                    {moved.includes(line.key) && <small className="field-note">{text(onTheWay ? 'openingStock.note.notReceived' : 'openingStock.note.moved')}</small>}
                  </td>
                  <td className="amount" data-field="quantity" data-label={text('posting.quantity')}>
                    <QuantityEntry unit={line.unit}>
                      {(unitId) => (
                        <DecimalInput
                          label={atLine('posting.quantity', n)}
                          describedBy={unitId}
                          invalid={bad('quantity', line.key)}
                          value={line.quantity}
                          disabled={locked}
                          show={shown}
                          onChange={(quantity) => editLine(line.key, { quantity })}
                        />
                      )}
                    </QuantityEntry>
                    {badQuantity && <small className="field-note">{badQuantity}</small>}
                    <LineStock
                      stock={stockOf(line.productId, warehouse.id)}
                      warehouse={warehouse.label}
                      needed={neededOf(lines, line.productId)}
                      unit={line.unit}
                    />
                  </td>
                  {costed && (
                    <td className="amount" data-field="unitCost" data-label={text('posting.unitCost')} data-price-far={price?.far || !!aboveSale || undefined}>
                      <DecimalInput
                        label={atLine('posting.unitCost', n)}
                        describedBy={[line.costKept && `${ids}cost${line.key}`, price && `${ids}price${line.key}`, aboveSale && `${ids}sale${line.key}`].filter(Boolean).join(' ') || undefined}
                        invalid={bad('unitCost', line.key)}
                        value={line.unitCost}
                        disabled={locked}
                        show={shown}
                        onChange={(unitCost) => editLine(line.key, { unitCost, costKept: (!unitCost.trim() && line.costHidden) || undefined })}
                      />
                      {line.costKept && (
                        <small className="muted" id={`${ids}cost${line.key}`}>
                          {text('stockDraft.costKept')}
                        </small>
                      )}
                      {badUnitCost && <small className="field-note">{badUnitCost}</small>}
                      {!phone && priceSaid}
                    </td>
                  )}
                  {/* A phone's card has it across, not in the half the price takes. */}
                  {phone && priceSaid && <td data-card="entry">{priceSaid}</td>}
                  {summed && (
                    <td className="amount" data-label={sumLabel}>
                      {amount === null ? '—' : money(amount)}
                    </td>
                  )}
                  {tap && !table.readOnly && (
                    <td data-card="remove">
                      <button
                        type="button"
                        className="journal-button"
                        aria-label={intl.formatMessage(message('form.line.remove'), {
                          product: line.productLabel || text('form.line.noProduct'),
                        })}
                        onClick={() => removeLine(line.key)}
                      >
                        <span aria-hidden="true">✕</span>
                      </button>
                    </td>
                  )}
                </tr>
              )
            })}
          </tbody>
        </table>
          {tap && !table.readOnly && (
            <div className="line-add">
              <ReferenceSelect
                entity="product"
                only={STOCKED}
                forLine
                ariaLabel={text('form.line.product')}
                value=""
                label=""
                disabled={locked}
                stockAt={{ warehouseId: warehouse.id, always: leaves }}
                opener={{ text: text('count.find.add'), className: 'journal-button' }}
                onChange={addGoods}
              />
              {lines.length === 0 && <p className="muted">{text('posting.addGoods.hint')}</p>}
            </div>
          )}
        </div>
        {summed && (
          <div className="document-foot">
            <dl className="document-totals">
              <dt>{sumLabel}</dt>
              <dd>{totalText}</dd>
            </dl>
          </div>
        )}
      </fieldset>
    </section>
  )
}
