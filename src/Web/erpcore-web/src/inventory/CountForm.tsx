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
import { newLineKey } from '../documents/draft'
import { LineToolbar, useLineTable } from '../documents/LineTable'
import { ReferenceSelect } from '../documents/ReferenceSelect'
import { WarehouseSelect } from '../documents/WarehouseSelect'
import { useDisplayFormat } from '../i18n/displayFormat'
import { formatDate, formatTrimmedQuantity, trimZeros } from '../i18n/format'
import { message } from '../i18n/locale'
import { ProblemError } from '../metadata/api'
import { PendingField } from '../documents/PendingField'
import { useAsked } from '../documents/useAsked'
import { PostConfirm } from '../journal/PostConfirm'
import { CountAsk, CountUnpostedBox } from './CountUnposted'
import { useUnpostedCheck } from './useUnpostedCheck'
import { CountTransfersBox, useOpenTransfers } from './CountTransfers'
import { usePhone } from '../components/usePhone'
import { EmployeeBar, EmployeeDialogs, EmployeeSelect } from '../employees/EmployeePicker'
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
    })),
  }
}

const inputOf = (lines: LineDraft[], book?: SeriesBook): CountLineInput[] =>
  lines.map((line) => ({
    productId: line.productId,
    ...seriesBody(book?.get(line.productId), line.series),
    countedQuantity: normalizeDecimal(line.countedQuantity.trim()),
  }))

const snapshot = (draft: Draft) => JSON.stringify([draft.warehouseId, inputOf(draft.lines)])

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

type Fault = { id: string; name: string } | { id: string; key: string; typed: string } | { id: string; said: string; note: string }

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
  // One key per create attempt of the same body: a retry after a lost answer replays that draft, an edited body is new.
  const [keys] = useState(() => new ActionKeys())
  const [confirm, setConfirm] = useState<Confirm>(null)
  const [busy, setBusy] = useState(false)
  // `cells`: the lines a refusal speaks of, in the order of its list.
  const [error, setError] = useState<(Said & { cells?: StockCell[] }) | null>(null)
  const [notice, setNotice] = useState<string | null>(null)
  // The lines of the products the last refused post named: their stock moved after they were counted.
  const [moved, setMoved] = useState<string[]>([])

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
  const { book, reload } = useSeries(readOnly ? [] : productIds, { unnamed: true })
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
  const unitOf = (line: LineDraft) => line.unit ?? products[line.productId]?.unit ?? null
  const stored = ({ productId, series }: LineDraft) =>
    count?.lines.find((line) => line.productId === productId && (line.characteristicId ?? '') === series.id)
  const shown = (quantity: string) => formatTrimmedQuantity(quantity, format)
  const counted = (quantity: string, productId: string) =>
    quantityText(intl, format, quantity, products[productId]?.unit ?? null)
  const missing = intl.formatMessage(message('sales.missing'))
  // Decision 148: whoever can post this count is told what is not posted yet and holds its goods.
  const unposted = useUnpostedCheck(draft.warehouseId, draft.lines.map((line) => line.productId), !readOnly)
  // Decision 57: and of the goods on the way to and from this warehouse.
  const transfers = useOpenTransfers(draft.warehouseId, draft.lines.map((line) => line.productId), !readOnly)
  const onOpenDocument =
    openItem && can(user, 'sales.read')
      ? (kind: 'invoice' | 'credit_note', documentId: string) =>
          openItem('sales', kind === 'credit_note' ? 'sales.returns' : 'sales.documents', documentId)
      : undefined

  function edit(patch: Partial<Draft>) {
    setNotice(null)
    setConfirm(null)
    // The list of rows is of the lines as they were refused.
    setError((current) => (current?.cells ? null : current))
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
    lines: inputOf(draft.lines).map((line, index) => {
      const typed = draft.lines[index]
      const kept = Boolean(book.get(typed.productId))
      return {
        key: typed.key,
        name: nameOf(typed),
        code: codeOf(typed),
        unit: unitOf(typed),
        quantity: line.countedQuantity,
        series: kept || readOnly ? seriesName(typed) : null,
        unsplit: kept && !seriesName(typed) && !typed.series.id,
      }
    }),
  })

  /** What stops the save as the draft stands now: a field left empty, or a counted quantity that will not do. */
  function faults(): Fault[] {
    const found: Fault[] = []
    const gap = (id: string, name: string) => found.push({ id, name })
    if (!draft.warehouseId) gap('warehouse', intl.formatMessage(message('form.field.warehouse')))
    if (draft.lines.length === 0) gap('lines', intl.formatMessage(message('form.required.lines')))
    draft.lines.forEach((line, index) => {
      const quantity = normalizeDecimal(line.countedQuantity.trim())
      if (!line.productId) gap(`product:${line.key}`, atLine('form.line.product', index + 1))
      if (!quantity) gap(`counted:${line.key}`, atLine('count.counted', index + 1))
      // The column keeps four decimals; a fifth would be rounded away without a word.
      else if (!/^\d+(\.\d{1,4})?$/.test(quantity)) {
        found.push({ id: `badCounted:${line.key}`, key: line.key, typed: line.countedQuantity.trim() })
      }

      const series = book.get(line.productId)
      if (!series) return
      const said = (id: string, text: string) =>
        found.push({ id: `${id}:${line.key}`, said: `${atLine('series.label', index + 1)}: ${text}`, note: text })
      const fault = countFault(line.series, unnamedOf(series), quantity)
      if (fault === 'missing') gap(`series:${line.key}`, atLine('series.label', index + 1))
      else if (fault === 'countDownOnly') said('seriesDown', intl.formatMessage(message('series.countDownOnly')))
      const identity = seriesIdentity(line.series)
      const first = draft.lines.findIndex(
        (other) => other.productId === line.productId && seriesIdentity(other.series) === identity,
      )
      if (identity !== null && first < index) {
        said('seriesTaken', intl.formatMessage(message('series.taken'), { line: first + 1 }))
      }
    })
    return found
  }

  const wrong = useAsked(faults())
  const gaps = wrong.left.flatMap((fault) => ('name' in fault ? [fault.name] : []))
  const invalid = wrong.left.flatMap((fault) => ('typed' in fault ? [fault] : []))
  const refused = wrong.left.flatMap((fault) => ('said' in fault ? [fault.said] : []))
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
  // A wrong number is listed line by line, with the product and what was typed (decision 174).
  const listed: (Said & { cells?: StockCell[] }) | null =
    invalid.length > 0
      ? {
          text: [lacking, intl.formatMessage(message('stockRefusal.fix'))].filter(Boolean).join('. '),
          items: invalid.map((fault) =>
            intl.formatMessage(message('stockRefusal.counted'), { ...rowOf(fault.key), typed: fault.typed }),
          ),
          cells: invalid.map((fault) => ({ key: fault.key, field: 'quantity' })),
        }
      : lacking
        ? { text: lacking }
        : null
  const alert = error
    ? {
        ...error,
        items:
          error.cells?.map(({ key, own }) => {
            if (!own) return intl.formatMessage(message('stockRefusal.row'), rowOf(key))
            const line = draft.lines.find((one) => one.key === key)
            return intl.formatMessage(message('lineRefusal.item'), { ...rowOf(key), reason: reason(own, line && unitOf(line)).text })
          }) ?? error.items,
      }
    : listed
  function goToRow(index: number) {
    const cell = alert?.cells?.[index]
    if (cell) focusCell(form.current, cell)
  }
  const [holdRefusal, showRefusal] = useShownRefusal(error)

  /** Names what is wrong before anything is sent; true when the draft can be saved. */
  function complete(): boolean {
    if (wrong.ask()) return true
    showRefusal()
    setNotice(null)
    return false
  }

  /** What the field of a line says is wrong with its series. */
  function seriesNote(key: string) {
    for (const fault of wrong.left) {
      if (fault.id === `series:${key}`) return intl.formatMessage(message('series.missing'))
      if ('note' in fault && fault.id.endsWith(`:${key}`)) return fault.note
    }
    return null
  }

  /**
   * Creates the count or replaces its lines. The answer orders lines by product, so the order on screen is kept.
   * `recounted` names the one line the person says they counted again, for this save only.
   */
  async function save(recounted?: string): Promise<Saved> {
    const lines = inputOf(draft.lines, book)
    const sent = lines.map((line, index) => (draft.lines[index].key === recounted ? { ...line, recounted: true } : line))
    const next = count
      ? await setCountLines(count.id, sent, count.version)
      : await keys.run(JSON.stringify({ warehouseId: draft.warehouseId, lines }), (idempotencyKey) =>
          createCount(draft.warehouseId, lines, idempotencyKey),
        )
    // A name typed anew is a series now: its id is read before the answer's lines are matched to those on screen.
    const added = draft.lines.filter((line) => book.get(line.productId) && !line.series.id && line.series.name.trim())
    const reread = new Map(
      await Promise.all([...new Set(added.map((line) => line.productId))].map(async (id) => [id, await reload(id)] as const)),
    )
    const idOf = (line: LineDraft) =>
      line.series.id || (named((reread.get(line.productId) ?? book.get(line.productId))?.list ?? [], line.series.name)?.id ?? '')
    const left = [...draft.lines]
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
      const name = line.series.id && !typed.series.id && !reread.get(line.productId) ? typed.series.name.trim() : ''
      return {
        ...line,
        key: typed.key,
        productLabel: typed.productLabel,
        unit: typed.unit,
        code: typed.code,
        series: { ...line.series, name },
      }
    })
    const counted = [...fresh.lines]
    const position = (key: string) => draft.lines.findIndex((line) => line.key === key)
    fresh.lines.sort((a, b) => position(a.key) - position(b.key))
    setCount(next)
    setDraft(fresh)
    setSaved(snapshot(fresh))
    return { count: next, lines: fresh.lines, counted }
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
      const cells = refusedRows(cause, draft.lines)
      setError({ ...inSentence(reason(cause), (said) => saveFailure(intl, said)), ...(cells.length > 0 ? { cells } : {}) })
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
      const cells = refusedRows(cause, draft.lines)
      const said = withTrace(inSentence(reason(cause), (text) => saveFailure(intl, text)), cause)
      setError({ ...said, ...(cells.length > 0 ? { cells } : {}) })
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
      if (cause instanceof ProblemError && cause.moved) {
        const products = cause.moved
        setMoved(lines.filter((line) => products.includes(line.productId)).map((line) => line.key))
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
      const failed = inSentence(reason(cause, short && unitOf(short)), (said) =>
        intl.formatMessage(message(answered ? 'form.postError' : 'posting.unknownOutcome'), { reason: said, journal }),
      )
      // The post sends no lines: its field pointers count the stored count's order, not the one on screen.
      const cells = refusedRows(cause, lines, counted)
      setError({ ...withTrace(failed, cause), ...(cells.length > 0 ? { cells } : {}) })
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
    if (changed || busy || (next.version === count?.version && next.status === count.status)) return
    const fresh = draftOf(next, ownShop)
    setCount(next)
    setDraft(fresh)
    setSaved(snapshot(fresh))
  })
  const reread = useEffectEvent((signal: AbortSignal) => {
    if (!documentWindow || !count || posted || changed || busy) return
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
    postClose: readOnly || busy ? undefined : () => ask('postClose'),
    save: () => {
      if (!readOnly && !busy) void onSave()
    },
    close: leave,
  })

  const table = useLineTable({
    keys: draft.lines.map((line) => line.key),
    readOnly,
    onAdd: () => edit({ lines: [...draft.lines, blankLine()] }),
    onRemove: (key) => edit({ lines: draft.lines.filter((line) => line.key !== key) }),
  })
  const current = draft.lines.find((line) => line.key === table.current)

  return (
    <section className="records document" aria-busy={busy} ref={form}>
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
            <span className="document-primary">
              {phone && <EmployeeBar choice={employee} warehouseId={draft.warehouseId} />}
              <FormButton
                text={intl.formatMessage(message('form.action.postClose'))}
                shortcut="postClose"
                primary
                busy={busy}
                onClick={() => ask('postClose')}
              />
              <FormButton text={intl.formatMessage(message('form.action.save'))} shortcut="save" busy={busy} onClick={() => void onSave()} />
            </span>
            <FormButton text={intl.formatMessage(message('journal.action.post'))} busy={busy} onClick={() => ask('post')} />
          </>
        )}
        <span className="posting-progress muted" aria-live="polite">
          {busy ? intl.formatMessage(message('posting.progress')) : ''}
        </span>
        <span className="journal-toolbar-end">
          <FormButton text={intl.formatMessage(message('form.close'))} shortcut="close" onClick={leave} />
        </span>
      </div>

      {!readOnly && <EmployeeDialogs choice={employee} warehouseId={draft.warehouseId} place={warehouseName || undefined} />}
      {confirm === 'leave' && <LeaveDialog onLeave={onClose} onStay={() => setConfirm(null)} />}
      {(confirm === 'post' || confirm === 'postClose') && (
        <PostConfirm
          notice={<CountAsk unposted={unposted} transfers={transfers} />}
          waiting={(unposted.on && unposted.fresh === undefined) || (transfers.on && transfers.fresh === undefined)}
          title="count.post.title"
          details={[
            [intl.formatMessage(message('confirm.detail.document')), title],
            [
              intl.formatMessage(message('form.field.warehouse')),
              warehouseName,
            ],
            [intl.formatMessage(message('employee.label')), employee.name],
          ]}
          lines={postedLines()}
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
        <p className="muted">{intl.formatMessage(message('count.expectedPending'))}</p>
      )}

      {/* Locked while a request is out: its answer replaces the draft, so anything typed meanwhile would be lost. */}
      <fieldset className="form-body" disabled={busy}>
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
              }}
              onChange={(warehouseId, name) => {
                setPicked({ id: warehouseId, name })
                edit({ warehouseId })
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
          <LineToolbar
            table={table}
            removeName={intl.formatMessage(message('form.line.remove'), {
              product: (current && nameOf(current)) || intl.formatMessage(message('form.line.noProduct')),
            })}
          />
        <table className="document-lines" data-cards {...table.tableProps}>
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
            {draft.lines.map((line, index) => {
              const booked = stored(line)
              const n = index + 1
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
                    ) : (
                      <>
                        <ReferenceSelect
                          entity="product"
                          forLine
                          stockAt={{ warehouseId: draft.warehouseId }}
                          ariaLabel={atLine('form.line.product', n)}
                          value={line.productId}
                          label={nameOf(line)}
                          onChange={(productId, productLabel, row) =>
                            editLine(line.key, {
                              productId,
                              productLabel,
                              unit: row?.unitCode,
                              code: row?.code,
                              series: NO_SERIES,
                            })
                          }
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
        </div>
      </fieldset>
    </section>
  )
}
