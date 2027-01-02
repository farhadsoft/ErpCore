import { useEffect, useEffectEvent, useRef, useState } from 'react'
import { useIntl } from 'react-intl'
import { ForbiddenError } from '../auth/apiFetch'
import { withTrace } from './withTrace'
import { ProductName } from '../catalog/ProductName'
import { useDocumentName, useDocumentWindow } from '../components/documentWindows'
import { LeaveDialog } from '../components/LeaveDialog'
import { useWindowState } from '../components/windowContext'
import { useShownRefusal } from '../components/useShownRefusal'
import { DecimalInput } from '../documents/DecimalInput'
import { DocumentHeading, FormButton, useDocumentKeys } from '../documents/DocumentChrome'
import { matchesSearch } from '../documents/foldSearch'
import { newLineKey } from '../documents/draft'
import { LineToolbar, useLineTable } from '../documents/LineTable'
import { ReferenceSelect } from '../documents/ReferenceSelect'
import { WarehouseSelect } from '../documents/WarehouseSelect'
import { useDisplayFormat } from '../i18n/displayFormat'
import { formatDate, formatTrimmedQuantity, trimZeros } from '../i18n/format'
import { message, type MessageKey } from '../i18n/locale'
import { ProblemError } from '../metadata/api'
import { PendingField } from '../documents/PendingField'
import { useAsked } from '../documents/useAsked'
import { PostConfirm } from '../journal/PostConfirm'
import { CountAsk, CountUnpostedBox } from './CountUnposted'
import { useUnpostedCheck } from './useUnpostedCheck'
import { CountTransfersBox, useOpenTransfers } from './CountTransfers'
import { CountDifferences, CountSub } from './CountDifferences'
import { expectedQuantity, useExpected } from './countExpected'
import { byGoodsName, loadCountGoods, type CountGoods } from './useCountGoods'
import { usePhone } from '../components/usePhone'
import { EmployeeBar, EmployeeDialogs, EmployeeSelect } from '../employees/EmployeePicker'
import { pinnedBar } from '../components/pinnedBar'
import { useEmployeeChoice } from '../employees/useEmployeeChoice'
import { normalizeDecimal } from '../metadata/fields'
import { useRecordSummaries } from '../metadata/useRecordNames'
import { quantityText } from '../reporting/quantityText'
import { ActionKeys } from '../sales/actionKeys'
import { useUnsavedChanges } from '../unsaved'
import { createCount, getCount, postCount, reloadCount, setCountLines, type Count, type CountLineInput } from './api'
import { useInventoryFailure } from './useInventoryFailure'
import { ProblemText } from '../components/ProblemText'
import { inSentence, type Said } from '../i18n/useProblemTitle'
import { LineCode, QuantityEntry } from './LineProduct'
import { SeriesField } from '../series/SeriesField'
import { SeriesText } from '../series/SeriesText'
import {
  countFault,
  isZero,
  named,
  NO_SERIES,
  seriesBody,
  seriesIdentity,
  unnamed,
  type ProductSeries,
  type SeriesValue,
} from '../series/series'
import { useSeries, type SeriesBook } from '../series/useSeries'
import { productText } from '../catalog/productText'
import { focusCell, refusedRows, type StockCell } from './stockRows'
import { useSeriesNames } from '../series/useSeriesNames'
import { useWarehouses } from './useWarehouses'
import { LoadError, LockedNotice, Skeleton, saveFailure } from '../components/states'
import { useAuth } from '../auth/AuthProvider'
import { can, onlyWarehouse, isLimited } from '../auth/session'

type Props = {
  /** The stored count to open; null starts a new one. */
  id: string | null
  onClose: () => void
  /** The member may not write stock: a draft is shown, not edited. */
  viewOnly?: boolean
  /** Opens a record of another screen in its own window. */
  openItem?: (sectionId: string, itemId: string, recordId?: string) => void
}

type LineDraft = {
  key: string
  productId: string
  productLabel: string
  countedQuantity: string
  series: SeriesValue
  /** Said by the product's picker; a stored line's are read from the product. */
  unit?: string
  code?: string
  /** The line says its product as text: a stored one, or one the warehouse gave (ERPCO-805). A new one has the picker. */
  listed?: boolean
  /** The warehouse gave the line, series and all: nothing more is read of its product until it is counted without one. */
  filled?: boolean
  /** The stock without a series of a product whose other stock has one. */
  unsplit?: boolean
}
type Draft = { warehouseId: string; lines: LineDraft[] }
type Confirm = 'leave' | 'post' | 'postClose' | null
/** `lines` are in the order on screen; `counted` are the same in the stored count's order, which the post's pointers count. */
type Saved = { count: Count; lines: LineDraft[]; counted: LineDraft[] }

// A new line has no quantity: a count of 1 nobody typed would adjust stock.
const blankLine = (): LineDraft => ({
  key: newLineKey(),
  productId: '',
  productLabel: '',
  countedQuantity: '',
  series: NO_SERIES,
})

/** `ownShop` is the warehouse a new count starts with, for a member limited to one. */
function draftOf(count: Count | null, ownShop = ''): Draft {
  if (!count) return { warehouseId: ownShop, lines: [blankLine()] }
  return {
    warehouseId: count.warehouseId,
    lines: count.lines.map((line) => ({
      key: newLineKey(),
      productId: line.productId,
      productLabel: '',
      countedQuantity: trimZeros(line.countedQuantity),
      series: { id: line.characteristicId ?? '', name: '', none: !line.characteristicId },
      listed: true,
    })),
  }
}

const inputOf = (lines: LineDraft[], book?: SeriesBook): CountLineInput[] =>
  lines.map((line) => ({
    productId: line.productId,
    ...seriesBody(book?.get(line.productId), line.series),
    countedQuantity: normalizeDecimal(line.countedQuantity.trim()),
  }))

/** A line left empty is not counted (ERPCO-805): it is not sent, and its stock does not change. 0 is a count of none. */
const isCounted = (line: LineDraft) => line.countedQuantity.trim() !== ''

const STOCKED = { field: 'kind', value: 'goods' }

/** The most lines the server takes on one count. */
const MAX_LINES = 500
/** What is wrong with a line of a refused count and what to do, by the code of the line's fault. */
const COUNT_FAULTS: Record<string, MessageKey> = {
  'inventory.product_not_found': 'count.fault.product_not_found',
  'inventory.product_not_stocked': 'count.fault.product_not_stocked',
  'inventory.characteristics_off': 'count.fault.characteristics_off',
  'inventory.characteristic_not_tracked': 'count.fault.characteristic_not_tracked',
  'inventory.characteristic_not_found': 'count.fault.characteristic_not_found',
  'inventory.characteristic_required': 'count.fault.characteristic_required',
  'inventory.characteristic_inactive': 'count.fault.characteristic_inactive',
  'inventory.count_moved': 'count.fault.count_moved',
  // Only a save is refused for these.
  'inventory.count_too_large': 'count.fault.count_too_large',
  'inventory.count_negative': 'count.fault.count_negative',
  'inventory.count_twice': 'count.fault.count_twice',
  'catalog.characteristics_not_tracked': 'count.fault.characteristic_not_tracked',
  'catalog.characteristic_invalid': 'count.fault.series_invalid',
  'catalog.characteristic_inactive': 'count.fault.series_off',
  'catalog.characteristic_stale': 'count.fault.series_stale',
}
/** A save refuses a line with no series whatever its quantity, so there it is not told to correct one. */
const COUNT_SAVE_FAULTS: Record<string, MessageKey> = {
  ...COUNT_FAULTS,
  'inventory.characteristic_required': 'count.fault.characteristic_required_save',
}
/** What one line is told: the sentence, and the facts it names (`first` is the key of the line this one repeats). */
type Reason = { worded: MessageKey; max?: string; first?: string }
/** The field a click on a listed fault goes to; the product where the line has to be removed. */
const COUNT_FAULT_FIELDS: Record<string, StockCell['field']> = {
  'inventory.characteristic_required': 'series',
  'inventory.characteristic_inactive': 'quantity',
  'inventory.count_moved': 'quantity',
  'inventory.count_too_large': 'quantity',
  'inventory.count_negative': 'quantity',
  'catalog.characteristic_invalid': 'series',
  'catalog.characteristic_inactive': 'series',
  'catalog.characteristic_stale': 'series',
}

/**
 * The lines a refusal speaks of, in the order of the rows on screen (decision 174), with what each is told where the server says it
 * line by line. `counted` are the lines its line numbers count: what a save sent, or the stored count's order for a post.
 */
function refusedLines(
  cause: unknown,
  onScreen: readonly LineDraft[],
  counted: readonly LineDraft[] = onScreen,
  sentences: Record<string, MessageKey> = COUNT_FAULTS,
) {
  const faulty = (cause instanceof ProblemError ? (cause.lineFaults ?? []) : []).flatMap(({ index, code, max, first }) => {
    const line = counted[index]
    const worded = sentences[code]
    if (!line || !worded) return []
    const reason: Reason = { worded, max, first: first ? counted[first - 1]?.key : undefined }
    return [{ key: line.key, field: COUNT_FAULT_FIELDS[code] ?? ('productId' as const), reason }]
  })
  const row = (key: string) => onScreen.findIndex((line) => line.key === key)
  const inRows = <T extends StockCell>(cells: T[]) => cells.sort((a, b) => row(a.key) - row(b.key))
  if (faulty.length === 0) return { cells: inRows(refusedRows(cause, onScreen, counted)), reasons: undefined }
  const cells = inRows(faulty)
  return { cells, reasons: cells.map((cell) => cell.reason) }
}

/** The lines of the warehouse's goods that the form does not have yet. */
function missingLines(goods: readonly CountGoods[], lines: readonly LineDraft[], book: SeriesBook): LineDraft[] {
  const has = (one: CountGoods) =>
    lines.some((line) => {
      if (line.productId !== one.productId) return false
      const series = book.get(line.productId)
      const name = line.series.name.trim()
      const id = line.series.id || (series && name ? named(series.list, name)?.id : undefined)
      // A typed name that no series has yet is none of the warehouse's lines.
      return id ? id === one.seriesId : one.seriesId === null && name === ''
    })
  const split = new Set(goods.filter((one) => one.seriesId !== null).map((one) => one.productId))
  return goods
    .filter((one) => !has(one))
    .map((one) => ({
      key: newLineKey(),
      productId: one.productId,
      productLabel: one.name,
      countedQuantity: '',
      series: { id: one.seriesId ?? '', name: one.series ?? '', none: one.seriesId === null },
      unit: one.unit || undefined,
      code: one.code,
      listed: true,
      filled: true,
      unsplit: one.seriesId === null && split.has(one.productId),
    }))
}

/**
 * What a save would store, so a line left empty changes nothing. Nor does the order of the lines: the server answers in
 * its own, and the screen's is by name.
 */
const snapshot = (draft: Draft) =>
  JSON.stringify([draft.warehouseId, inputOf(draft.lines.filter(isCounted)).map((line) => JSON.stringify(line)).sort()])

/** Whether the server refused the warehouse itself: one that was switched off meanwhile. */
const refusesWarehouse = (cause: unknown) => cause instanceof ProblemError && '/warehouseId' in cause.errors

/** Loads the count, then hands it to the editor; a new count needs no load. */
export function CountForm({ id, onClose, viewOnly = false, openItem }: Props) {
  const intl = useIntl()
  const reason = useInventoryFailure()
  const [loaded, setLoaded] = useState<Count | null>(null)
  const [failed, setFailed] = useState<{ reason: string; cause: unknown } | null>(null)
  const [attempt, setAttempt] = useState(0)

  useEffect(() => {
    if (!id) return
    const abort = new AbortController()
    getCount(id, abort.signal).then(
      (count) => !abort.signal.aborted && setLoaded(count),
      (cause: unknown) => !abort.signal.aborted && setFailed({ reason: reason(cause).text, cause }),
    )
    return () => abort.abort()
    // The failure text reads the locale; a language change must not reload the count.
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [id, attempt])

  if (failed) {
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
  if (id && !loaded) {
    return (
      <Skeleton />
    )
  }
  return <CountEditor initial={loaded} onClose={onClose} viewOnly={viewOnly} openItem={openItem} />
}

type Fault =
  | { id: string; name: string }
  | { id: string; key: string; typed: string }
  | { id: string; key: string; first: number }
  | { id: string; said: string }
  // A line's series: not chosen, or chosen wrongly with why.
  | { id: string; line: string; reason: string | null }

type EditorProps = { initial: Count | null; onClose: () => void; viewOnly: boolean; openItem: Props['openItem'] }

function CountEditor({ initial, onClose, viewOnly, openItem }: EditorProps) {
  const intl = useIntl()
  const format = useDisplayFormat()
  const reason = useInventoryFailure()
  const warehouses = useWarehouses()
  // The last choice, by name: one created in the selection window is not in the list loaded with the form.
  const [picked, setPicked] = useState<{ id: string; name: string } | null>(null)
  const form = useRef<HTMLElement>(null)

  const [count, setCount] = useState<Count | null>(initial)
  const { user } = useAuth()
  const ownShop = onlyWarehouse(user)
  const [draft, setDraft] = useState<Draft>(() => draftOf(initial, ownShop))
  const [saved, setSaved] = useState(() => snapshot(draftOf(initial, ownShop)))
  // A stored count comes in the server's order: its lines are put by name once their names are read.
  const [unordered, setUnordered] = useState(initial !== null)
  // One key per create attempt of the same body: a retry after a lost answer replays that draft, an edited body is new.
  const [keys] = useState(() => new ActionKeys())
  const [confirm, setConfirm] = useState<Confirm>(null)
  const [busy, setBusy] = useState(false)
  // The warehouse is being read for its goods: as busy as a save, but nothing is being posted.
  const [reading, setReading] = useState(false)
  const working = busy || reading
  // "Show only the uncounted": the lines that were counted when it was ticked. A line does not go while it is being typed.
  const [hidden, setHidden] = useState<ReadonlySet<string> | null>(null)
  // What is typed to find goods in the list (ERPCO-947). It only hides rows.
  const [find, setFind] = useState('')
  // The lines given their product while the list was searched: they stay, whatever they are called.
  const [chosen, setChosen] = useState<ReadonlySet<string>>(new Set())
  // `cells`: the lines a refusal speaks of, in the order of its list.
  // `reasons`: what is wrong with each of those lines, for a refusal that says it line by line.
  const [error, setError] = useState<(Said & { cells?: StockCell[]; reasons?: Reason[]; warehouse?: boolean }) | null>(null)
  const [notice, setNotice] = useState<string | null>(null)
  // The lines of the products the last refused post named: their stock moved after they were counted.
  const [moved, setMoved] = useState<string[]>([])
  // The lines told of their series: their box stays, whatever is typed into it.
  const [boxed, setBoxed] = useState<ReadonlySet<string>>(new Set())

  const posted = count?.status === 'posted'
  // Nothing on screen can be changed: the count is posted, or the member may not write stock (GH #980).
  const readOnly = posted || viewOnly
  const warehouseName =
    picked?.id === draft.warehouseId
      ? picked.name
      : (warehouses.find((warehouse) => warehouse.id === draft.warehouseId)?.name ?? '')
  const changed = snapshot(draft) !== saved
  useUnsavedChanges(changed && !readOnly)
  // Who counted is chosen until the count is posted (ERPCO-548).
  const employee = useEmployeeChoice(!readOnly)
  const phone = usePhone()

  // A count carries no product names, so they are looked up; a read-only one shows each code and unit too.
  const [attempt, setAttempt] = useState(0)
  const [failedAttempt, setFailedAttempt] = useState<number | null>(null)
  const products = useRecordSummaries(
    'product',
    draft.lines.filter((line) => line.productId && (readOnly || !line.productLabel)).map((line) => line.productId),
    attempt,
    setFailedAttempt,
  )
  // What of each product is kept by series; a count that cannot be changed only reads the names.
  const productIds = draft.lines.map((line) => line.productId)
  // A line the warehouse gave says its own series; one counted without any is read, as it may be told to choose one.
  const asking = draft.lines
    .filter((line) => !line.filled || (isCounted(line) && !line.series.id))
    .map((line) => line.productId)
  const { book, reload } = useSeries(readOnly ? [] : asking, { unnamed: true })
  const seriesNames = useSeriesNames(readOnly ? draft.lines.filter((line) => line.series.id).map((line) => line.productId) : [])
  const seriesName = (line: LineDraft) =>
    line.series.id
      ? line.series.name ||
        (book.get(line.productId)?.list.find((one) => one.id === line.series.id)?.value ?? seriesNames.get(line.series.id) ?? null)
      : line.series.name.trim() || null
  /** The stock without a series in the counted warehouse; null where it cannot be told. */
  const unnamedOf = (series: ProductSeries) =>
    // Another's warehouse is not split for a member limited to their own, so nothing can be told of it.
    draft.warehouseId && (!isLimited(user) || user?.warehouseIds?.includes(draft.warehouseId))
      ? unnamed(series, (warehouseId) => warehouseId === draft.warehouseId)
      : null
  // A line of a reopened count has no name or unit until its product is read: the question before posting waits (GH #990).
  const unread = draft.lines.some(
    (line) =>
      line.productId &&
      ((!line.productLabel && !products[line.productId]) ||
        (line.series.id && !seriesName(line) && can(user, 'catalog.read'))),
  )
  const nameOf = (line: LineDraft) => line.productLabel || products[line.productId]?.name || ''
  const codeOf = (line: LineDraft) => line.code ?? products[line.productId]?.code ?? null
  /** The lines by name, as the warehouse gives them; one with no product yet stays last. */
  const byName = (lines: readonly LineDraft[]) => {
    const namedBy = (line: LineDraft) => ({ name: nameOf(line), code: codeOf(line) ?? '', series: seriesName(line) })
    return [...lines].sort(
      (a, b) => Number(!a.productId) - Number(!b.productId) || byGoodsName(namedBy(a), namedBy(b)),
    )
  }
  if (unordered && !unread) {
    setUnordered(false)
    setDraft((current) => ({ ...current, lines: byName(current.lines) }))
  }
  const unitOf = (line: LineDraft) => line.unit ?? products[line.productId]?.unit ?? null
  const stored = ({ productId, series }: LineDraft) =>
    count?.lines.find((line) => line.productId === productId && (line.characteristicId ?? '') === series.id)
  const shown = (quantity: string) => formatTrimmedQuantity(quantity, format)
  const counted = (quantity: string, productId: string) =>
    quantityText(intl, format, quantity, products[productId]?.unit ?? null)
  const missing = intl.formatMessage(message('sales.missing'))
  const countedLines = draft.lines.filter(isCounted)
  const lineCount = draft.lines.filter((line) => line.productId || isCounted(line)).length
  const progress =
    !readOnly && lineCount > 0
      ? intl.formatMessage(message('count.progress'), { done: countedLines.length, total: lineCount })
      : null
  // A count that cannot be changed has no search box, so nothing typed before posting hides its lines.
  const wanted = readOnly ? '' : find.trim()
  const found = (line: LineDraft) =>
    !wanted || !line.productId || chosen.has(line.key) || matchesSearch(`${nameOf(line)} ${codeOf(line) ?? ''}`, wanted)
  const visible = draft.lines.filter((line) => !hidden?.has(line.key) && found(line))
  const goodsCount = draft.lines.filter((line) => line.productId).length
  const searchable = !readOnly && (goodsCount > 1 || find !== '')
  /** The series a line's product has in text, and "No series" for the rest of a product that has some. */
  const seriesSaid = (line: LineDraft) => {
    if (!line.series.id && !line.series.name.trim() && (line.unsplit || (book.get(line.productId) && line.series.none))) {
      return intl.formatMessage(message('series.none'))
    }
    const name = seriesName(line)
    return name && intl.formatMessage(message('series.value'), { series: name })
  }
  const nameIn = (line: LineDraft) => ({
    key: line.key,
    name: nameOf(line) || missing,
    code: codeOf(line),
    series: seriesSaid(line),
  })
  const questioned = confirm === 'post' || confirm === 'postClose'
  // ERPCO-805: the expected quantities are read only for the question, in one read of the warehouse.
  const expected = useExpected(questioned ? draft.warehouseId : '')
  // The warnings are of the goods counted. On the form a line added by hand is warned about before its quantity, one
  // the warehouse gave only once it is counted.
  const warned = draft.lines
    .filter((line) => isCounted(line) || (!questioned && !line.filled))
    .map((line) => line.productId)
  // Decision 148: whoever can post this count is told what is not posted yet and holds its goods.
  const unposted = useUnpostedCheck(draft.warehouseId, warned, !readOnly)
  // Decision 57: and of the goods on the way to and from this warehouse.
  const transfers = useOpenTransfers(draft.warehouseId, warned, !readOnly)
  const onOpenDocument =
    openItem && can(user, 'sales.read')
      ? (kind: 'invoice' | 'credit_note', documentId: string) =>
          openItem('sales', kind === 'credit_note' ? 'sales.returns' : 'sales.documents', documentId)
      : undefined

  function edit(patch: Partial<Draft>) {
    setNotice(null)
    setConfirm(null)
    // The list of rows is of the lines as they were refused, and a refused warehouse is no longer the one in the box.
    setError((current) => (current?.cells || (current?.warehouse && 'warehouseId' in patch) ? null : current))
    setDraft((current) => ({ ...current, ...patch }))
  }

  const editLine = (key: string, patch: Partial<LineDraft>) =>
    edit({ lines: draft.lines.map((line) => (line.key === key ? { ...line, ...patch } : line)) })

  /** "Product (line 2)": what a line's field is called, on screen readers and in the list of what is missing. */
  const atLine = (key: 'form.line.product' | 'count.counted' | 'count.recounted' | 'series.label', line: number) =>
    intl.formatMessage(message('form.required.line'), { field: intl.formatMessage(message(key)), line })

  /** The lines as the question before posting shows them: how many, and what was counted of each. */
  const postedLines = () => ({
    counted: true,
    lines: inputOf(countedLines).map((line, index) => {
      const typed = countedLines[index]
      const kept = Boolean(book.get(typed.productId))
      return {
        key: typed.key,
        name: nameOf(typed),
        code: codeOf(typed),
        unit: unitOf(typed),
        quantity: line.countedQuantity,
        series: kept || readOnly || typed.filled ? seriesName(typed) : null,
        unsplit: kept && !seriesName(typed) && !typed.series.id,
      }
    }),
  })

  /** What stops the save as the draft stands now: a field left empty, or a counted quantity that will not do. */
  function faults(): Fault[] {
    const found: Fault[] = []
    const gap = (id: string, name: string) => found.push({ id, name })
    if (!draft.warehouseId) gap('warehouse', intl.formatMessage(message('form.field.warehouse')))
    const said = (id: string, text: string) => found.push({ id, said: text })
    if (countedLines.length === 0) said('nothing', intl.formatMessage(message('count.nothing')))
    else if (countedLines.length > MAX_LINES) {
      const filled = countedLines.length
      said('tooMany', intl.formatMessage(message('count.tooMany'), { max: MAX_LINES, filled, extra: filled - MAX_LINES }))
    }
    draft.lines.forEach((line, index) => {
      if (!isCounted(line)) return
      const quantity = normalizeDecimal(line.countedQuantity.trim())
      if (!line.productId) gap(`product:${line.key}`, atLine('form.line.product', index + 1))
      // The column keeps four decimals; a fifth would be rounded away without a word.
      if (!/^\d+(\.\d{1,4})?$/.test(quantity)) {
        found.push({ id: `badCounted:${line.key}`, key: line.key, typed: line.countedQuantity.trim() })
      }

      const series = book.get(line.productId)
      // A product without series is counted on one line (decision 174: the screen names the row, the server does not). Null is
      // "not kept by series"; undefined is not read yet, and then the server's answer stands.
      if (series === null) {
        const first = draft.lines.findIndex((other) => isCounted(other) && other.productId === line.productId)
        if (first < index) found.push({ id: `twice:${line.key}`, key: line.key, first: first + 1 })
      }
      if (!series) return
      const wrongSeries = (id: string, reason: string) => found.push({ id: `${id}:${line.key}`, line: line.key, reason })
      const fault = countFault(line.series, unnamedOf(series), quantity)
      if (fault === 'missing') found.push({ id: `series:${line.key}`, line: line.key, reason: null })
      else if (fault === 'countDownOnly') wrongSeries('seriesDown', intl.formatMessage(message('series.countDownOnly')))
      const identity = seriesIdentity(line.series)
      const first = draft.lines.findIndex(
        (other) => isCounted(other) && other.productId === line.productId && seriesIdentity(other.series) === identity,
      )
      if (identity !== null && first < index) {
        wrongSeries('seriesTaken', intl.formatMessage(message('series.taken'), { line: first + 1 }))
      }
    })
    return found
  }

  const wrong = useAsked(faults())
  const gaps = wrong.left.flatMap((fault) => ('name' in fault ? [fault.name] : []))
  const invalid = wrong.left.flatMap((fault) => ('typed' in fault ? [fault] : []))
  const twice = wrong.left.flatMap((fault) => ('first' in fault ? [fault] : []))
  const refused = wrong.left.flatMap((fault) => ('said' in fault ? [fault.said] : []))
  const badSeries = wrong.left.flatMap((fault) => ('line' in fault ? [fault] : []))
  /** "Line 2, Sugar, P-1": how a list names a row, with what the row holds where a product is chosen. */
  const rowOf = (key: string) => {
    const index = draft.lines.findIndex((line) => line.key === key)
    const line = draft.lines[index]
    const product = line?.productId ? productText({ name: nameOf(line), code: codeOf(line), unit: null }, '') : ''
    return { line: index + 1, product, hasProduct: product ? 'yes' : 'no' }
  }
  const lacking = [
    gaps.length > 0 && intl.formatMessage(message('form.required'), { fields: gaps.join(', ') }),
    ...refused,
  ]
    .filter(Boolean)
    .map((said) => String(said).replace(/\.$/, ''))
    .join('. ')
  // A wrong number and a product on two lines are listed line by line, with the product (decision 174).
  const rowFaults: { text: string; cell: StockCell }[] = [
    ...invalid.map((fault) => ({
      text: intl.formatMessage(message('stockRefusal.counted'), { ...rowOf(fault.key), typed: fault.typed }),
      cell: { key: fault.key, field: 'quantity' as const },
    })),
    ...twice.map((fault) => ({
      text: intl.formatMessage(message('stockRefusal.countedTwice'), { ...rowOf(fault.key), first: fault.first }),
      cell: { key: fault.key, field: 'productId' as const },
    })),
    ...badSeries.map((fault) => ({
      text: fault.reason
        ? intl.formatMessage(message('stockRefusal.named'), { ...rowOf(fault.line), reason: fault.reason })
        : intl.formatMessage(message('stockRefusal.noSeries'), rowOf(fault.line)),
      cell: { key: fault.line, field: 'series' as const },
    })),
  ]
  // By row, whatever kind the fault is (decision 174).
  const rowNumber = (key: string) => draft.lines.findIndex((line) => line.key === key)
  rowFaults.sort((a, b) => rowNumber(a.cell.key) - rowNumber(b.cell.key))
  const listed: (Said & { cells?: StockCell[] }) | null =
    rowFaults.length > 0
      ? {
          text: [lacking, intl.formatMessage(message('stockRefusal.fix'))].filter(Boolean).join('. '),
          items: rowFaults.map((fault) => fault.text),
          cells: rowFaults.map((fault) => fault.cell),
        }
      : lacking
        ? { text: lacking }
        : null
  const alert = error
    ? {
        ...error,
        items:
          error.cells?.map(({ key, own }, index) => {
            const told = error.reasons?.[index]
            if (told) {
              const line = draft.lines.find((one) => one.key === key)
              const row = rowOf(key)
              const product = [row.product, line && seriesSaid(line)].filter(Boolean).join(', ')
              const why = intl.formatMessage(message(told.worded), {
                ...(told.max ? { max: formatTrimmedQuantity(told.max, format) } : {}),
                ...(told.first ? { first: rowOf(told.first).line } : {}),
              })
              return intl.formatMessage(message('stockRefusal.named'), { ...row, product, reason: why })
            }
            if (!own) return intl.formatMessage(message('stockRefusal.row'), rowOf(key))
            const line = draft.lines.find((one) => one.key === key)
            return intl.formatMessage(message('lineRefusal.item'), { ...rowOf(key), reason: reason(own, line && unitOf(line)).text })
          }) ?? error.items,
      }
    : listed
  /** Puts the cursor in a line's field, showing the line first where "only the uncounted" keeps it off the screen. */
  function toCell(cell: StockCell) {
    if (visible.some((line) => line.key === cell.key)) return focusCell(form.current, cell)
    showAll()
    setTimeout(() => focusCell(form.current, cell), 0)
  }
  /** Every line is on screen again: the search is emptied and "only the uncounted" unticked. */
  function showAll() {
    setHidden(null)
    setFind('')
  }
  function goToRow(index: number) {
    const cell = alert?.cells?.[index]
    if (cell) toCell(cell)
  }
  const [holdRefusal, showRefusal] = useShownRefusal(error)

  /** Names what is wrong before anything is sent; true when the draft can be saved. */
  function complete(): boolean {
    if (wrong.ask()) return true
    const told = faults().flatMap((fault) => (fault.id.startsWith('series') ? [fault.id.slice(fault.id.indexOf(':') + 1)] : []))
    setBoxed((current) => new Set([...current, ...told]))
    // What is wrong may stand on a line that is not shown.
    showAll()
    showRefusal()
    setNotice(null)
    return false
  }

  /** What the field of a line says is wrong with its series. */
  function seriesNote(key: string) {
    for (const fault of wrong.left) {
      if (fault.id === `series:${key}`) return intl.formatMessage(message('series.missing'))
      if ('line' in fault && fault.line === key) return fault.reason
    }
    return null
  }

  /**
   * Creates the count or replaces its lines. The answer orders lines by product, so the order on screen is kept.
   * `recounted` names the one line the person says they counted again, for this save only.
   */
  async function save(recounted?: string): Promise<Saved> {
    const typedLines = draft.lines.filter(isCounted)
    const lines = inputOf(typedLines, book)
    const sent = lines.map((line, index) => (typedLines[index].key === recounted ? { ...line, recounted: true } : line))
    const next = count
      ? await setCountLines(count.id, sent, count.version)
      : await keys.run(JSON.stringify({ warehouseId: draft.warehouseId, lines }), (idempotencyKey) =>
          createCount(draft.warehouseId, lines, idempotencyKey),
        )
    // A name typed anew is a series now: its id is read before the answer's lines are matched to those on screen.
    const added = typedLines.filter((line) => book.get(line.productId) && !line.series.id && line.series.name.trim())
    const reread = new Map(
      await Promise.all([...new Set(added.map((line) => line.productId))].map(async (id) => [id, await reload(id)] as const)),
    )
    const idOf = (line: LineDraft) =>
      line.series.id || (named((reread.get(line.productId) ?? book.get(line.productId))?.list ?? [], line.series.name)?.id ?? '')
    const left = [...typedLines]
    const take = (matches: (line: LineDraft) => boolean) => {
      const at = left.findIndex(matches)
      return at < 0 ? undefined : left.splice(at, 1)[0]
    }
    const fresh = draftOf(next)
    const same = fresh.lines.map((line) =>
      take((typed) => typed.productId === line.productId && idOf(typed) === line.series.id),
    )
    fresh.lines = fresh.lines.map((line, index) => {
      const typed = same[index] ?? take((candidate) => candidate.productId === line.productId)
      if (!typed) return line
      const name =
        typed.filled || (line.series.id && !typed.series.id && !reread.get(line.productId)) ? typed.series.name.trim() : ''
      return {
        ...line,
        key: typed.key,
        productLabel: typed.productLabel,
        unit: typed.unit,
        code: typed.code,
        listed: typed.listed,
        filled: typed.filled,
        unsplit: typed.unsplit,
        series: { ...line.series, name },
      }
    })
    const counted = [...fresh.lines]
    const position = (key: string) => draft.lines.findIndex((line) => line.key === key)
    // The lines not counted stay where they were: the server was not told of them.
    const onScreen = [...fresh.lines, ...draft.lines.filter((line) => !isCounted(line))]
    onScreen.sort((a, b) => position(a.key) - position(b.key))
    setCount(next)
    setDraft({ ...fresh, lines: onScreen })
    setSaved(snapshot(fresh))
    return { count: next, lines: onScreen.filter(isCounted), counted }
  }

  /** Adds a line for every product with stock in the warehouse, one per series; what is on the form stays. */
  async function fill() {
    setError(null)
    setNotice(null)
    setFind('')
    setReading(true)
    try {
      const goods = await loadCountGoods(draft.warehouseId, new AbortController().signal)
      if (goods.length === 0) {
        setNotice(intl.formatMessage(message('count.fill.empty'), { warehouse: warehouseName }))
      } else {
        const added = missingLines(goods, draft.lines, book)
        // An empty first line goes.
        const kept = draft.lines.filter((line) => line.productId || isCounted(line))
        if (added.length > 0) {
          edit({ lines: byName([...kept, ...added]) })
          // The names of a stored count may have arrived while this read ran: the next render sorts with them.
          setUnordered(true)
        }
      }
    } catch (cause) {
      setError(inSentence(reason(cause), (said) => said))
    } finally {
      setReading(false)
    }
  }

  /** A refused save, its lines listed by the rows on screen. */
  function showSaveRefusal(cause: unknown, traced = false) {
    const { cells, reasons } = refusedLines(cause, countedLines, countedLines, COUNT_SAVE_FAULTS)
    // The lines it speaks of may stand hidden behind the search or the filter.
    if (cells.length > 0) showAll()
    const why = reasons ? { text: intl.formatMessage(message('count.fault.lead')) } : reason(cause)
    const said = inSentence(why, (text) => saveFailure(intl, text))
    setError({
      ...(traced ? withTrace(said, cause) : said),
      ...(cells.length > 0 ? { cells } : {}),
      ...(reasons ? { reasons } : {}),
      warehouse: refusesWarehouse(cause),
    })
  }

  async function onSave(recounted?: string) {
    setConfirm(null)
    setError(null)
    if (!complete()) return
    setBusy(true)
    try {
      await save(recounted)
      if (recounted) setMoved((current) => current.filter((key) => key !== recounted))
      setNotice(intl.formatMessage(message('form.saved')))
    } catch (cause) {
      showSaveRefusal(cause)
    } finally {
      setBusy(false)
    }
  }

  /** Asks before posting; an incomplete draft is told what it lacks instead. */
  function ask(action: 'post' | 'postClose') {
    setError(null)
    if (!complete()) return
    // The question speaks of what is unposted now, not of what was when the lines were typed.
    unposted.again()
    setConfirm(action)
  }

  async function onPost(close: boolean) {
    setConfirm(null)
    setError(null)
    setNotice(null)
    setBusy(true)
    let target: Count
    let lines: LineDraft[]
    let counted: LineDraft[]
    try {
      // Posting cannot be undone, so what is on screen is saved first; a count changed elsewhere since it was opened is
      // refused by its version.
      ;({ count: target, lines, counted } = await save())
    } catch (cause) {
      showSaveRefusal(cause, true)
      setBusy(false)
      return
    }
    try {
      const answer = await postCount(target.id, target.version, employee.employeeId)
      // The parent may keep this form on screen after closing it; nothing may stay busy either way.
      if (!close) setCount(answer)
      setBusy(false)
      if (close) onClose()
      return
    } catch (cause) {
      if (employee.refused(cause)) {
        setBusy(false)
        return
      }
      // An answer under 500 says nothing was posted; no answer, or a server fault, leaves the outcome unknown.
      const answered =
        cause instanceof ForbiddenError || (cause instanceof ProblemError && cause.status < 500 && cause.code !== 'idempotency.in_progress')
      // Every faulty line at once (decision 174). The post sends no lines: the server numbers them in the stored count's order.
      const { cells, reasons } = refusedLines(cause, lines, counted)
      const stale = (cause instanceof ProblemError ? (cause.lineFaults ?? []) : []).flatMap(({ index, code }) =>
        code === 'inventory.count_moved' && counted[index] ? [counted[index].productId] : [],
      )
      const products = cause instanceof ProblemError ? (cause.moved ?? (stale.length > 0 ? stale : undefined)) : undefined
      if (products) {
        setMoved(lines.filter((line) => products.includes(line.productId)).map((line) => line.key))
        // "Recounted" stands on the line itself.
        showAll()
        // What is without a series moved too.
        products.forEach((productId) => void reload(productId))
      }
      // Posting a count has no idempotency key, so a lost answer is settled by looking, never by guessing: a count the
      // server already posted (also the refusal `inventory.count_posted` of a retry) becomes read-only, not "not posted".
      const alreadyPosted = cause instanceof ProblemError && cause.code === 'inventory.count_posted'
      if (!answered || alreadyPosted) {
        const now = await reloadCount(target.id).catch(() => null)
        if (now?.status === 'posted') {
          setCount(now)
          setBusy(false)
          if (close) onClose()
          return
        }
      }
      const journal = intl.formatMessage(message('nav.item.stocktaking'))
      // A shortage counts in the unit of the line that is short.
      const lacked = cause instanceof ProblemError ? cause.shortage?.productId : undefined
      const short = draft.lines.find((line) => line.productId === lacked)
      // A stored count keeps its warehouse, and warehouses are never deleted: the way out is to switch it on again.
      const off = refusesWarehouse(cause)
      const why =
        reasons
          ? { text: intl.formatMessage(message('count.fault.lead')) }
          : off && warehouseName
          ? { text: intl.formatMessage(message('count.warehouseOff'), { warehouse: warehouseName }) }
          : reason(cause, short && unitOf(short))
      const failed = inSentence(why, (said) =>
        intl.formatMessage(message(answered ? 'form.postError' : 'posting.unknownOutcome'), { reason: said, journal }),
      )
      if (cells.length > 0) showAll()
      setError({
        ...withTrace(failed, cause),
        ...(cells.length > 0 ? { cells } : {}),
        ...(reasons ? { reasons } : {}),
        warehouse: off,
      })
    }
    setBusy(false)
  }

  const name = intl.formatMessage(message(count ? 'nav.item.stocktaking' : 'count.title.new'))
  const title = count?.number ? `${name} ${count.number}` : name
  const documentDate = count?.documentDate ? formatDate(count.documentDate, format) : null
  useDocumentName(count?.id ?? null, {
    number: count?.number,
    party: warehouseName || undefined,
    date: documentDate ?? undefined,
    posted,
  })

  // A window shown again may hold what has since changed: saved or posted by someone else (decision 122). A count with
  // nothing typed reads it again; one with typed values keeps them, and the server refuses a save of an old version.
  const documentWindow = useDocumentWindow()
  const { visit } = useWindowState()
  const readAt = useRef(visit)
  const apply = useEffectEvent((next: Count) => {
    if (changed || working || (next.version === count?.version && next.status === count.status)) return
    const fresh = draftOf(next, ownShop)
    setCount(next)
    setDraft(fresh)
    setSaved(snapshot(fresh))
    setUnordered(true)
  })
  const reread = useEffectEvent((signal: AbortSignal) => {
    if (!documentWindow || !count || posted || changed || working) return
    getCount(count.id, signal).then(
      (next) => !signal.aborted && apply(next),
      () => undefined, // what is on screen stays, and the next action says what is wrong
    )
  })
  useEffect(() => {
    if (readAt.current === visit) return
    readAt.current = visit
    const abort = new AbortController()
    reread(abort.signal)
    return () => abort.abort()
  }, [visit])

  const warehouseFixed = intl.formatMessage(message('count.warehouseFixed'))
  // A new count can only be started in an active warehouse; a stored one shows its own, whatever its state.

  const leave = () => (changed && !readOnly ? setConfirm('leave') : onClose())
  const status = posted ? ('posted' as const) : ('draft' as const)

  useDocumentKeys(form, {
    postClose: readOnly || working ? undefined : () => ask('postClose'),
    save: () => {
      if (!readOnly && !working) void onSave()
    },
    close: leave,
  })

  const table = useLineTable({
    keys: visible.map((line) => line.key),
    readOnly,
    byColumn: true,
    onAdd: () => edit({ lines: [...draft.lines, blankLine()] }),
    onRemove: (key) => edit({ lines: draft.lines.filter((line) => line.key !== key) }),
  })
  const current = draft.lines.find((line) => line.key === table.current)
  const removeName = intl.formatMessage(message('form.line.remove'), {
    product: (current && nameOf(current)) || intl.formatMessage(message('form.line.noProduct')),
  })
  // A phone adds and deletes under the list (ERPCO-947), so the search box is the first thing over it.
  const under = phone && !readOnly
  // Under a long list the current line may be off the screen, so the phone's button says which one it removes.
  const currentNumber = draft.lines.findIndex((line) => line.key === table.current) + 1
  const deleteText = intl.formatMessage(message('form.line.delete'))
  const which = currentNumber > 0 ? ` (${intl.formatMessage(message('form.line.no'))} ${currentNumber})` : ''
  const deleteLabel = `${deleteText}${which}`
  const deleteName = `${removeName}${which}`
  const fillControls = (
    <>
      <button
        type="button"
        className="journal-button"
        disabled={!draft.warehouseId}
        aria-describedby={draft.warehouseId ? undefined : 'count-fill-first'}
        onClick={() => void fill()}
      >
        {intl.formatMessage(message('count.fill'))}
      </button>
      {!draft.warehouseId && (
        <span className="muted count-reason" id="count-fill-first">
          {intl.formatMessage(message('count.fill.first'))}
        </span>
      )}
    </>
  )
  const uncountedOnly = (
    <label>
      <input
        type="checkbox"
        checked={hidden !== null}
        onChange={(event) => setHidden(event.target.checked ? new Set(countedLines.map((line) => line.key)) : null)}
      />
      {intl.formatMessage(message('count.uncountedOnly'))}
    </label>
  )
  const findText = intl.formatMessage(message('count.find'))

  return (
    <section className="records document count-document" aria-busy={working} ref={form}>
      <DocumentHeading
        title={title}
        date={documentDate}
        status={{ state: status, text: intl.formatMessage(message(posted ? 'sales.status.posted' : 'sales.status.draft')) }}
        unsaved={changed && !readOnly}
      />

      <div className="journal-toolbar list-toolbar" role="toolbar" aria-label={title}>
        {/* A posted count cannot be changed or posted again, and a member without the right can do neither: no buttons. */}
        {!readOnly && (
          <>
            <span className="document-primary" ref={pinnedBar}>
              {phone && progress && <div className="bar-sum count-foot">{progress}</div>}
              {phone && <EmployeeBar choice={employee} />}
              <FormButton
                text={intl.formatMessage(message('form.action.postClose'))}
                shortcut="postClose"
                primary
                busy={working}
                onClick={() => ask('postClose')}
              />
              <FormButton text={intl.formatMessage(message('form.action.save'))} shortcut="save" busy={working} onClick={() => void onSave()} />
            </span>
            <FormButton text={intl.formatMessage(message('journal.action.post'))} busy={working} onClick={() => ask('post')} />
          </>
        )}
        <span className="posting-progress muted" aria-live="polite">
          {busy ? intl.formatMessage(message('posting.progress')) : reading ? intl.formatMessage(message('count.fill.reading')) : ''}
        </span>
        <span className="journal-toolbar-end">
          <FormButton text={intl.formatMessage(message('form.close'))} shortcut="close" onClick={leave} />
        </span>
      </div>

      {!readOnly && <EmployeeDialogs choice={employee} warehouseId={draft.warehouseId} place={warehouseName || undefined} />}
      {confirm === 'leave' && <LeaveDialog onLeave={onClose} onStay={() => setConfirm(null)} />}
      {(confirm === 'post' || confirm === 'postClose') && (
        <PostConfirm
          notice={
            <>
              {!unread && expected.goods === undefined && (
                <p role="status">{intl.formatMessage(message('count.ask.checking'))}</p>
              )}
              {!unread && expected.goods === null && (
                <p className="count-read-failed">
                  <span role="alert">{intl.formatMessage(message('count.ask.failed'))}</span>
                  <button type="button" className="journal-button" onClick={expected.again}>
                    {intl.formatMessage(message('count.unposted.retry'))}
                  </button>
                </p>
              )}
              {!unread && Array.isArray(expected.goods) && (
                <CountDifferences
                  lines={countedLines.map((line) => ({
                    ...nameIn(line),
                    unit: unitOf(line),
                    counted: normalizeDecimal(line.countedQuantity.trim()),
                    expected: expectedQuantity(
                      expected.goods as CountGoods[],
                      line.productId,
                      line.series,
                      // Of a line the warehouse gave, "no series" is the books' stock without one, never every series.
                      line.filled ? undefined : book.get(line.productId),
                    ),
                  }))}
                  uncounted={draft.lines.filter((line) => line.productId && !isCounted(line)).map(nameIn)}
                  onLine={(key) => {
                    setConfirm(null)
                    showAll()
                    // After the question has gone, so the cursor is not taken back by it.
                    setTimeout(() => focusCell(form.current, { key, field: 'quantity' }), 0)
                  }}
                />
              )}
              <CountAsk unposted={unposted} transfers={transfers} />
            </>
          }
          wide
          waiting={
            expected.goods === undefined ||
            expected.goods === null ||
            (unposted.on && unposted.fresh === undefined) ||
            (transfers.on && transfers.fresh === undefined)
          }
          title="count.post.title"
          details={[
            [intl.formatMessage(message('confirm.detail.document')), title],
            [
              intl.formatMessage(message('form.field.warehouse')),
              warehouseName,
            ],
            [intl.formatMessage(message('employee.label')), employee.name],
          ]}
          // Who may not read stock is asked as before: what was counted, with nothing to compare it with.
          lines={expected.goods === 'forbidden' ? postedLines() : undefined}
          pending={
            unread
              ? {
                  failed: failedAttempt === attempt,
                  onRetry: () => {
                    setAttempt(attempt + 1)
                    productIds.filter(Boolean).forEach((productId) => void reload(productId))
                  },
                }
              : undefined
          }
          consequence="count.post.confirm"
          onCancel={() => setConfirm(null)}
          onConfirm={() => void onPost(confirm === 'postClose')}
        />
      )}
      {alert && (
        <div role="alert" className="error form-refusal" ref={holdRefusal}>
          <ProblemText said={alert} onItem={alert.cells && goToRow} />
        </div>
      )}
      {notice && (
        <p role="status" className="muted">
          {notice}
        </p>
      )}
      {posted ? (
        <LockedNotice>{intl.formatMessage(message('count.readonly'))}</LockedNotice>
      ) : (
        !phone && <p className="muted">{intl.formatMessage(message('count.expectedPending'))}</p>
      )}

      {/* Locked while a request is out: its answer replaces the draft, so anything typed meanwhile would be lost. */}
      <fieldset className="form-body" disabled={working}>
        <div className="document-fields">
          {count?.number ? (
            <label>
              {intl.formatMessage(message('journal.column.number'))}
              <input type="text" readOnly value={count.number} />
            </label>
          ) : (
            !posted && <PendingField label={intl.formatMessage(message('journal.column.number'))} />
          )}
          {documentDate ? (
            <label>
              {intl.formatMessage(message('journal.column.date'))}
              <input type="text" readOnly value={documentDate} />
            </label>
          ) : (
            !posted && <PendingField label={intl.formatMessage(message('journal.column.date'))} />
          )}
          <label>
            {intl.formatMessage(message('form.field.warehouse'))}
            <WarehouseSelect
              ariaLabel={intl.formatMessage(message('form.field.warehouse'))}
              value={draft.warehouseId}
              label={warehouseName}
              disabled={count !== null}
              activeOnly
              inputProps={{
                title: count ? warehouseFixed : undefined,
                placeholder: intl.formatMessage(message('form.select.warehouse')),
                'aria-invalid': error?.warehouse || undefined,
              }}
              onChange={(warehouseId, name) => {
                setPicked({ id: warehouseId, name })
                if (warehouseId === draft.warehouseId) return
                // The goods the other warehouse gave and nobody counted are not this one's.
                const lines = draft.lines.filter((line) => !line.filled || isCounted(line))
                edit({ warehouseId, lines: lines.length > 0 ? lines : [blankLine()] })
              }}
            />
          </label>
          {!phone && !readOnly && <EmployeeSelect choice={employee} warehouseId={draft.warehouseId} />}
          {posted && count?.employeeName && (
            <label>
              {intl.formatMessage(message('employee.label'))}
              <input type="text" readOnly value={count.employeeName} />
            </label>
          )}
        </div>

        <CountUnpostedBox
          check={unposted}
          counted={draft.lines.map((line) => ({ id: line.productId, name: nameOf(line), unit: unitOf(line) }))}
          onOpen={onOpenDocument}
        />
        <CountTransfersBox
          check={transfers}
          warehouseId={draft.warehouseId}
          counted={draft.lines.map((line) => ({ id: line.productId, name: nameOf(line), unit: unitOf(line) }))}
        />

        <div className="line-panel">
          {!under && (
            <LineToolbar table={table} removeName={removeName} lead={fillControls}>
              {progress && (
                <span className="count-progress">
                  {uncountedOnly}
                  <strong>{progress}</strong>
                </span>
              )}
            </LineToolbar>
          )}
          {/* With no goods yet there is nothing to search: the way to start a count is on top. */}
          {under && goodsCount === 0 && <div className="line-toolbar">{fillControls}</div>}
          {(searchable || (under && progress)) && (
            <div className="count-find">
              {searchable && (
                <input
                  type="search"
                  aria-label={findText}
                  placeholder={findText}
                  autoComplete="off"
                  enterKeyHint="search"
                  value={find}
                  onChange={(event) => {
                    setFind(event.target.value)
                    setChosen(new Set())
                  }}
                  onKeyDown={(event) => {
                    // Escape empties the box; only an empty one lets it close the count.
                    if (event.key !== 'Escape' || !find) return
                    event.preventDefault()
                    setFind('')
                  }}
                />
              )}
              {under && progress && <span className="count-progress">{uncountedOnly}</span>}
              {wanted && (
                <p className="muted" role="status">
                  {intl.formatMessage(message('count.find.shown'), {
                    shown: visible.filter((line) => line.productId).length,
                    total: goodsCount,
                  })}
                </p>
              )}
            </div>
          )}
          {progress && <p className="muted count-hint">{intl.formatMessage(message('count.blankHint'))}</p>}
        <table className="document-lines count-lines" data-cards {...table.tableProps}>
          <thead>
            <tr>
              <th>{intl.formatMessage(message('form.line.no'))}</th>
              <th>{intl.formatMessage(message('form.line.product'))}</th>
              {posted && <th className="amount">{intl.formatMessage(message('count.expected'))}</th>}
              <th className="amount">{intl.formatMessage(message('count.counted'))}</th>
              {posted && <th className="amount">{intl.formatMessage(message('count.difference'))}</th>}
            </tr>
          </thead>
          <tbody>
            {visible.map((line) => {
              const booked = stored(line)
              const n = draft.lines.indexOf(line) + 1
              const stale = !readOnly && moved.includes(line.key)
              const series = readOnly ? null : book.get(line.productId)
              const without = series ? unnamedOf(series) : null
              const readName = readOnly && line.series.id ? seriesName(line) : null
              return (
                <tr key={line.key} {...table.rowProps(line.key)} data-refused={stale || error?.cells?.some((cell) => cell.key === line.key) ? 'quantity' : undefined}>
                  <td data-card="index">{n}</td>
                  <td data-card="title" data-field="productId" data-label={intl.formatMessage(message('form.line.product'))}>
                    {readOnly ? (
                      <>
                        <ProductName product={products[line.productId] ?? { name: line.productLabel, code: null, unit: null }} />
                        {readName && <SeriesText name={readName} />}
                      </>
                    ) : line.listed ? (
                      <>
                        <span className="count-name">{nameOf(line) || missing}</span>
                        {/* A series the save was refused for is chosen here; a settled one is only said. */}
                        {series && boxed.has(line.key) ? (
                          <>
                            <LineCode code={codeOf(line)} />
                            <SeriesField
                              series={series}
                              mode="count"
                              warehouseId={draft.warehouseId}
                              unit={unitOf(line) ?? undefined}
                              value={line.series}
                              ariaLabel={atLine('series.label', n)}
                              noSeries={without === null || !isZero(without)}
                              note={seriesNote(line.key)}
                              onChange={(value) => editLine(line.key, { series: value })}
                            />
                          </>
                        ) : (
                          <CountSub code={codeOf(line)} series={seriesSaid(line)} />
                        )}
                      </>
                    ) : (
                      <>
                        <ReferenceSelect
                          entity="product"
                          forLine
                          // Only goods are kept in stock: a service would be refused when the count is posted.
                          only={STOCKED}
                          // A phone's row has no column heading to say what the box is for.
                          inputProps={phone ? { placeholder: intl.formatMessage(message('form.line.product')) } : undefined}
                          ariaLabel={atLine('form.line.product', n)}
                          value={line.productId}
                          label={nameOf(line)}
                          onChange={(productId, productLabel, row) => {
                            if (wanted) setChosen((keys) => new Set([...keys, line.key]))
                            editLine(line.key, {
                              productId,
                              productLabel,
                              unit: row?.unitCode,
                              code: row?.code,
                              series: NO_SERIES,
                            })
                          }}
                        />
                        <LineCode code={codeOf(line)} />
                        {series && (
                          <SeriesField
                            series={series}
                            mode="count"
                            warehouseId={draft.warehouseId}
                            unit={unitOf(line) ?? undefined}
                            value={line.series}
                            ariaLabel={atLine('series.label', n)}
                            noSeries={without === null || !isZero(without)}
                            note={seriesNote(line.key)}
                            onChange={(value) => editLine(line.key, { series: value })}
                          />
                        )}
                      </>
                    )}
                  </td>
                  {posted && (
                    <td className="amount" data-label={intl.formatMessage(message('count.expected'))}>{booked?.expectedQuantity != null ? counted(booked.expectedQuantity, line.productId) : missing}</td>
                  )}
                  <td className="amount" data-field="quantity" data-label={intl.formatMessage(message('count.counted'))}>
                    {readOnly ? (
                      counted(line.countedQuantity, line.productId)
                    ) : (
                      <>
                        <QuantityEntry unit={unitOf(line)}>
                          {(unitId) => (
                            <DecimalInput
                              label={atLine('count.counted', n)}
                              describedBy={unitId}
                              invalid={stale || invalid.some((fault) => fault.key === line.key)}
                              value={line.countedQuantity}
                              show={shown}
                              onChange={(countedQuantity) => editLine(line.key, { countedQuantity })}
                            />
                          )}
                        </QuantityEntry>
                        {stale && (
                          <button
                            type="button"
                            className="journal-button"
                            aria-label={atLine('count.recounted', n)}
                            onClick={() => void onSave(line.key)}
                          >
                            {intl.formatMessage(message('count.recounted'))}
                          </button>
                        )}
                      </>
                    )}
                  </td>
                  {posted && (
                    <td className="amount" data-label={intl.formatMessage(message('count.difference'))}>
                      {booked?.difference != null ? counted(booked.difference, line.productId) : missing}
                    </td>
                  )}
                </tr>
              )
            })}
          </tbody>
        </table>
        {under && (
          <div className="line-toolbar count-add">
            {goodsCount > 0 && <p className="muted">{intl.formatMessage(message('count.find.missing'))}</p>}
            <button type="button" className="journal-button count-add-goods" aria-keyshortcuts="Insert" onClick={table.add}>
              {intl.formatMessage(message('count.find.add'))}
            </button>
            {goodsCount > 0 && fillControls}
            <button
              type="button"
              className="journal-button"
              aria-label={deleteName}
              disabled={table.current === null}
              onClick={table.remove}
            >
              {deleteLabel}
            </button>
          </div>
        )}
        </div>
      </fieldset>
    </section>
  )
}
