import { useEffect, useId, useRef, useState } from 'react'
import { FormattedMessage, useIntl } from 'react-intl'
import { ForbiddenError } from '../auth/apiFetch'
import { useAuth } from '../auth/AuthProvider'
import { can, onlyWarehouse } from '../auth/session'
import { useDocumentName, useDocumentWindow } from '../components/documentWindows'
import { useWindowState } from '../components/windowContext'
import { withTrace } from './withTrace'
import { productText } from '../catalog/productText'
import { LeaveDialog } from '../components/LeaveDialog'
import { useShownRefusal } from '../components/useShownRefusal'
import { DecimalInput } from '../documents/DecimalInput'
import { DocumentHeading, FormButton, useDocumentKeys } from '../documents/DocumentChrome'
import { newLineKey } from '../documents/draft'
import { LineToolbar, useLineTable } from '../documents/LineTable'
import { PendingField } from '../documents/PendingField'
import { ReferenceSelect } from '../documents/ReferenceSelect'
import { useAsked } from '../documents/useAsked'
import { WarehouseSelect } from '../documents/WarehouseSelect'
import { useDisplayFormat } from '../i18n/displayFormat'
import { formatAmount, formatDate, formatMoney, formatQuantity } from '../i18n/format'
import { addDecimals, multiplyAndRound } from '../journal/decimal'
import { PostConfirm } from '../journal/PostConfirm'
import { PayAfterReceipt } from '../payables/PayAfterReceipt'
import { WarnIcon } from '../journal/ZeroCostNote'
import { message, type MessageKey } from '../i18n/locale'
import { normalizeDecimal } from '../metadata/fields'
import { useCompanyDate, useOwnDayOnly } from '../today'
import { ProblemError } from '../metadata/api'
import { ActionKeys } from '../sales/actionKeys'
import { getCompany } from '../settings/api'
import { useUnsavedChanges } from '../unsaved'
import { postStock, type DocumentKind, type PostedStock, type PostingInput } from './api'
import { StockDocumentView } from './StockDocumentView'
import { LineCode, QuantityEntry } from './LineProduct'
import { useInventoryFailure } from './useInventoryFailure'
import { focusCell, refusedRows, type StockCell } from './stockRows'
import { ProblemText } from '../components/ProblemText'
import { inSentence, type Said } from '../i18n/useProblemTitle'
import { Banner } from '../components/states'
import { usePhone } from '../components/usePhone'
import { EmployeeBar, EmployeeDialogs, EmployeeSelect } from '../employees/EmployeePicker'
import { useEmployeeChoice } from '../employees/useEmployeeChoice'
import { listWarehouses } from '../sales/api'
import { named, NO_SERIES, seriesBody, seriesFault, seriesKey, type ProductSeries, type SeriesValue } from '../series/series'
import { SeriesField } from '../series/SeriesField'
import { useSeries } from '../series/useSeries'

type LineDraft = {
  key: string
  productId: string
  productLabel: string
  quantity: string
  unitCost: string
  /** Said by the product's picker. */
  unit?: string
  code?: string
  /** Only on a line of a product kept by series. */
  series: SeriesValue
}
type Choice = { id: string; label: string }

/** One thing that stops the post: a field left empty, one warehouse chosen twice, or a number of a line that will not do.
 * Opening stock also has a date of its own, and takes each product once. */
type Fault =
  | { id: string; kind: 'gap'; name: string }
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

const NONE: Choice = { id: '', label: '' }

// A service has no stock: the server refuses it with `inventory.product_not_stocked`.
const STOCKED = { field: 'kind', value: 'goods' }

/** The earliest date the server takes for a receipt. */
const EARLIEST_DATE = '2000-01-01'

/** A receipt dated further back than this is confirmed with its own warning: the year or month may be mistyped. */
const FAR_BACK_DAYS = 31

const daysBetween = (from: string, to: string) => (Date.parse(to) - Date.parse(from)) / 86_400_000

const blankLine = (): LineDraft => ({
  key: newLineKey(),
  productId: '',
  productLabel: '',
  quantity: '',
  unitCost: '',
  series: NO_SERIES,
})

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

type FormProps = { kind: DocumentKind; onClose: () => void; openItem?: OpenItem }

/**
 * A new Mədaxil, Məxaric, Yerdəyişmə or opening stock. The API posts at once and keeps no draft, so this is one form per
 * document: fill it, confirm, post. "New" starts the next one from scratch; "Close" and "Post and close" go back to the journal.
 */
export function StockPostingForm({ kind, onClose, openItem }: FormProps) {
  const [document, setDocument] = useState(0)
  const here = useDocumentWindow()
  const { visit } = useWindowState()
  // What was recorded here, and how often the window had been shown by then.
  const [stored, setStored] = useState<{ id: string; visit: number } | null>(null)
  // In a window, a new document has a window of its own, and the recorded one keeps this one (decision 175).
  const onNew = () => (here ? here.open({ type: kind, id: null }) : setDocument((n) => n + 1))
  // The form says what was posted until the window is left. Shown again, it is the stored document, with its actions.
  if (here && stored && visit > stored.visit)
    return <StockDocumentView kind={kind} id={stored.id} openItem={openItem} onCreate={onNew} onClose={onClose} />
  return (
    <PostingEditor
      key={document}
      kind={kind}
      openItem={openItem}
      onNew={onNew}
      onClose={onClose}
      onRecorded={(id) => setStored({ id, visit })}
    />
  )
}

type EditorProps = FormProps & { onNew: () => void; onRecorded: (id: string) => void }

function PostingEditor({ kind, onNew, onClose, openItem, onRecorded }: EditorProps) {
  const intl = useIntl()
  const format = useDisplayFormat()
  const reason = useInventoryFailure()
  const { user } = useAuth()
  const opening = kind === 'opening'
  // The company's date, never the device's.
  const { today, retry: readToday } = useCompanyDate(undefined, opening || kind === 'receipt')
  // `null` until the user touches the date: a receipt then shows the company's today.
  const [typedDate, setTypedDate] = useState<string | null>(null)
  // Opening stock's date is typed, never offered: it means the start of that day.
  const asOf = typedDate ?? ''
  // Lines the server refused because their product has already moved in the warehouse, or has goods on the way to it.
  const [moved, setMoved] = useState<string[]>([])
  const [onTheWay, setOnTheWay] = useState(false)

  // A member limited to one shop starts with it (GH #620): a form they have not touched holds nothing to lose.
  const ownShop = onlyWarehouse(user)
  const [warehouse, setWarehouse] = useState<Choice>(() => (ownShop ? { id: ownShop, label: '' } : NONE))
  const [target, setTarget] = useState(NONE)
  const [supplier, setSupplier] = useState(NONE)
  const [supplierNumber, setSupplierNumber] = useState('')
  const [comment, setComment] = useState('')
  const ids = useId()
  const [lines, setLines] = useState<LineDraft[]>(() => [blankLine()])
  const { book } = useSeries(lines.map((line) => line.productId))
  // Goods coming in may name a new series; goods going out take one the warehouse has.
  const seriesMode = kind === 'receipt' || kind === 'opening' ? 'receive' : 'pick'
  const [confirming, setConfirming] = useState<'post' | 'postClose' | null>(null)
  const [busy, setBusy] = useState(false)
  // A receipt's costs are in the company's own currency; without it they print with none.
  const [currency, setCurrency] = useState('')
  // `cells`: the lines a refusal speaks of, in the order of its list.
  const [error, setError] = useState<(Said & { cells?: StockCell[] }) | null>(null)
  // A refusal for lack of stock is a banner: nothing was posted, and the figures are in its sentence.
  const [short, setShort] = useState(false)
  // `posted`: recorded now; `recorded`: the server says it already was; `forbidden`: this user may not post. Each ends the form.
  const [end, setEnd] = useState<'posted' | 'recorded' | 'forbidden' | null>(null)
  const [answer, setAnswer] = useState<PostedStock | null>(null)
  // One source key for the life of the document: the server records it once, whatever is retried.
  const [sourceKey] = useState(() => `web:${kind}:${crypto.randomUUID()}`)
  const [keys] = useState(() => new ActionKeys())
  // `busy` only shows on the next render; a second click on the confirm button can arrive before it.
  const sending = useRef(false)
  // "Post and close" was confirmed: the window goes once the post is recorded, and stays to show any other answer.
  const closing = useRef(false)
  // "Close" was pressed on a filled document: ask before it is dropped.
  const [leaving, setLeaving] = useState(false)
  const form = useRef<HTMLElement>(null)
  // Nothing is chosen on a document that can no longer be posted (ERPCO-548).
  const employee = useEmployeeChoice(end === null)
  const phone = usePhone()

  const receipt = kind === 'receipt'
  const transfer = kind === 'transfer'
  // The server takes a comment on these two only.
  const commented = receipt || kind === 'issue'
  // The list of suppliers needs a right of its own; without it the receipt is posted without a supplier.
  const picksSupplier = receipt && can(user, 'parties.read')
  // Only a receipt has a date to choose; empty while the server has not said what today is.
  const chosenDate = receipt ? (typedDate ?? today) : ''
  const ownDay = useOwnDayOnly(today)
  const farBack = chosenDate !== '' && today !== '' && daysBetween(chosenDate, today) > FAR_BACK_DAYS
  // A receipt and opening stock take the cost as typed; the others leave at the average.
  const costed = receipt || opening
  const filled =
    typedDate !== null ||
    warehouse.id !== ownShop ||
    target.id !== '' ||
    supplier.id !== '' ||
    supplierNumber.trim() !== '' ||
    comment.trim() !== '' ||
    lines.some((line) => line.productId || line.quantity.trim() || line.unitCost.trim())
  useUnsavedChanges(filled && end === null)
  // The prefilled shop is known by its id only: its name is read once.
  useEffect(() => {
    if (!ownShop) return
    const abort = new AbortController()
    listWarehouses(abort.signal).then(
      (list) => {
        const name = list.find((candidate) => candidate.id === ownShop)?.name
        if (name && !abort.signal.aborted) {
          setWarehouse((current) => (current.id === ownShop && !current.label ? { id: ownShop, label: name } : current))
        }
      },
      () => undefined,
    )
    return () => abort.abort()
  }, [ownShop])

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
  const text = (key: MessageKey) => intl.formatMessage(message(key))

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

  const input = (): PostingInput => ({
    warehouseId: warehouse.id,
    ...(opening ? { asOf } : { targetWarehouseId: transfer ? target.id : null }),
    lines: lines.map((line) => ({
      productId: line.productId,
      quantity: normalizeDecimal(line.quantity.trim()),
      unitCost: costed ? normalizeDecimal(line.unitCost.trim()) : null,
      ...seriesBody(book.get(line.productId), line.series),
    })),
    sourceKey,
    // Only a date the user chose is sent: an untouched one is the server's today, also when midnight passed with the form open.
    ...(receipt && typedDate ? { documentDate: typedDate } : {}),
    ...(supplier.id ? { supplierId: supplier.id } : {}),
    ...(supplierNumber.trim() ? { supplierDocumentNumber: supplierNumber.trim() } : {}),
    ...(comment.trim() ? { comment: comment.trim() } : {}),
    ...(employee.employeeId ? { employeeId: employee.employeeId } : {}),
  })

  /** The lines as the question before posting shows them. */
  const postedLines = () => ({
    lines: input().lines.map((line, index) => {
      const { key, productId, productLabel, unit, code, series } = lines[index]
      return {
        key,
        name: productLabel,
        series: book.get(productId) ? series.name.trim() : null,
        code: code ?? null,
        unit: unit ?? null,
        quantity: line.quantity,
        unitCost: line.unitCost ?? undefined,
      }
    }),
    cost: costed ? { currency } : undefined,
  })

  /** A line's cost as the server will round it; null while a figure is missing or will not do. */
  const amountOf = (line: LineDraft) => {
    const quantity = normalizeDecimal(line.quantity.trim())
    const unitCost = normalizeDecimal(line.unitCost.trim())
    return DECIMAL.test(quantity) && DECIMAL.test(unitCost) ? multiplyAndRound(quantity, unitCost, 2) : null
  }
  const money = (amount: string) => (currency ? formatMoney(amount, currency, format) : formatAmount(amount, format))
  const amounts = lines.map(amountOf)
  const total = amounts.every((amount) => amount !== null) ? addDecimals(amounts) : null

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
    if (lines.length === 0) gap('lines', text('form.required.lines'))
    input().lines.forEach((line, index) => {
      const n = index + 1
      const { key } = lines[index]
      if (!line.productId) gap(`product:${key}`, atLine('form.line.product', n))
      else if (opening) {
        // One line a product, or one a series of a product kept by series.
        const sameAs = (other: (typeof lines)[number]) =>
          other.productId === line.productId &&
          (!book.get(line.productId) || seriesKey(other.series.name) === seriesKey(lines[index].series.name))
        const first = lines.findIndex(sameAs)
        if (first < index) {
          found.push({ id: `duplicate:${key}`, kind: 'duplicate', line: n, key, first: first + 1, product: lines[index].productLabel })
        }
      }
      const series = book.get(line.productId)
      if (series) {
        const fault = seriesFault(series, lines[index].series, seriesMode)
        if (fault === 'missing') gap(`series:${key}`, atLine('series.label', n))
        else if (fault) {
          const name = named(series.list, lines[index].series.name)!.value
          found.push({ id: `switchedOff:${key}`, kind: 'switchedOff', line: n, key, series: name })
        }
      }
      if (!line.quantity) gap(`quantity:${key}`, atLine('posting.quantity', n))
      else if (!DECIMAL.test(line.quantity) || !/[1-9]/.test(line.quantity)) {
        found.push({ id: `badQuantity:${key}`, kind: 'quantity', line: n, key, typed: lines[index].quantity.trim() })
      }
      if (!costed) return
      if (!line.unitCost) gap(`unitCost:${key}`, atLine('posting.unitCost', n))
      // Opening stock has no free goods: its cost is above zero.
      else if (!DECIMAL.test(line.unitCost) || (opening && !/[1-9]/.test(line.unitCost))) {
        found.push({ id: `badUnitCost:${key}`, kind: 'unitCost', line: n, key, typed: lines[index].unitCost.trim() })
      }
    })
    if (transfer && target.id !== '' && target.id === warehouse.id) found.push({ id: 'sameWarehouse', kind: 'sameWarehouse' })
    return found
  }

  const wrong = useAsked(faults())
  const gaps = wrong.left.flatMap((fault) => (fault.kind === 'gap' ? [fault.name] : []))
  /** "Line 2, Sugar, P-1": how a list names a row, with what the row holds where a product is chosen. */
  const rowOf = (key: string) => {
    const index = lines.findIndex((line) => line.key === key)
    const line = lines[index]
    const product = line?.productId ? productText({ name: line.productLabel, code: line.code ?? null, unit: null }, '') : ''
    return { line: index + 1, product, hasProduct: product ? 'yes' : 'no' }
  }
  const sentence = (id: MessageKey, key: string, values?: Record<string, string>) =>
    intl.formatMessage(message(id), { ...rowOf(key), ...values })
  // Everything to put right at once; a fault of a line has its own entry (decision 174).
  const toFix: ToFix[] = [
    ...(gaps.length > 0 ? [{ id: 'gaps', text: intl.formatMessage(message('form.required'), { fields: gaps.join(', ') }) }] : []),
    ...wrong.left.flatMap((fault): ToFix[] => {
      const { id } = fault
      switch (fault.kind) {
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
              cell: { key: fault.key, field: 'productId' },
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
    // An untouched date is read again, so the form and the question show the day the server will give the receipt.
    if (receipt && typedDate === null) readToday()
    setMoved([])
    if (wrong.ask()) setConfirming(action)
    else showRefusal()
  }

  async function post(close: boolean) {
    if (sending.current) return
    sending.current = true
    closing.current = close
    setConfirming(null)
    setError(null)
    setShort(false)
    setMoved([])
    setBusy(true)
    const body = input()
    try {
      // A retry of the same content replays the stored answer; changed content takes a new key and meets the source key instead.
      const result = await keys.run(JSON.stringify(body), (idempotencyKey) => postStock(kind, body, idempotencyKey))
      setAnswer(result)
      setEnd('posted')
      if (result.documentId && !close) onRecorded(result.documentId)
    } catch (cause) {
      if (cause instanceof ProblemError && cause.code === 'inventory.already_posted') {
        setEnd('recorded')
      } else if (!employee.refused(cause)) {
        const notReceived = cause instanceof ProblemError && cause.code === 'inventory.opening_stock_not_received'
        if (cause instanceof ProblemError && (cause.code === 'inventory.opening_stock_moved' || notReceived)) {
          setOnTheWay(notReceived)
          // The server names every such line by its place in what was sent.
          setMoved(
            Object.keys(cause.errors).flatMap((pointer) => {
              const found = /^\/lines\/(\d+)\//.exec(pointer)
              const line = found && lines[Number(found[1])]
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
        const failed = inSentence(reason(cause, lines.find((line) => line.productId === lacked)?.unit), (said) =>
          intl.formatMessage(message(answered ? 'form.postError' : 'posting.unknownOutcome'), {
            reason: said,
            journal: text(TITLES[kind]),
          }),
        )
        const cells = refusedRows(cause, lines)
        setError({ ...withTrace(failed, cause), ...(cells.length > 0 ? { cells } : {}) })
      }
    }
    sending.current = false
    setBusy(false)
  }

  const title = answer?.number ? `${text(TITLES[kind])} ${answer.number}` : text(TITLES[kind])
  const date = answer?.documentDate ? formatDate(answer.documentDate, format) : null
  const locked = busy || end !== null
  const posted = end === 'posted'
  const recorded = posted || end === 'recorded'
  // Where this document is listed once it is recorded: its own journal.
  const journal = { journal: text(TITLES[kind]) }
  // Recorded, the window is that document's: opening it from the journal shows this window.
  useDocumentName(answer?.documentId ?? null, {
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

  const leave = () => (filled && end === null ? setLeaving(true) : onClose())

  useDocumentKeys(form, {
    postClose: locked ? undefined : () => ask('postClose'),
    // There are no drafts of these documents yet; the key is still taken, so the page is never "saved".
    save: () => {},
    close: leave,
  })

  const table = useLineTable({
    keys: lines.map((line) => line.key),
    readOnly: end !== null,
    onAdd: () => setLines((current) => [...current, blankLine()]),
    onRemove: (key) => {
      dropShortage()
      setLines((current) => current.filter((line) => line.key !== key))
    },
  })

  return (
    <section className="records document" aria-busy={busy} ref={form}>
      <DocumentHeading
        title={title}
        date={date}
        status={{ state: recorded ? 'posted' : 'draft', text: text(recorded ? 'sales.status.posted' : 'sales.status.draft') }}
        unsaved={filled && end === null}
      />

      <div className="journal-toolbar list-toolbar" role="toolbar" aria-label={title}>
        {/* A recorded document cannot be posted again: its posting buttons are gone and "New" is the main action. */}
        {recorded ? (
          <button type="button" className="journal-button primary" onClick={onNew}>
            + {text('journal.action.create')}
          </button>
        ) : (
          <>
            {/* No "Save": the server keeps no draft of these documents yet (GH #772). */}
            <span className="document-primary">
              {phone && <EmployeeBar choice={employee} warehouseId={warehouse.id} />}
              <FormButton text={text('form.action.postClose')} shortcut="postClose" primary busy={locked} onClick={() => ask('postClose')} />
            </span>
            <FormButton text={text('journal.action.post')} busy={locked} onClick={() => ask('post')} />
          </>
        )}
        <span className="posting-progress muted" aria-live="polite">
          {busy ? text('posting.progress') : ''}
        </span>
        <span className="journal-toolbar-end">
          <FormButton text={text('form.close')} shortcut="close" onClick={leave} />
        </span>
      </div>

      {receipt && !recorded && (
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
      )}

      {!recorded && (
        <EmployeeDialogs choice={employee} warehouseId={warehouse.id} place={warehouse.label || undefined} />
      )}
      {leaving && <LeaveDialog onLeave={onClose} onStay={() => setLeaving(false)} />}
      {confirming && (
        <PostConfirm
          details={[
            [text('confirm.detail.document'), title],
            [text('journal.column.date'), opening || chosenDate ? formatDate(opening ? asOf : chosenDate, format) : null],
            [text(transfer ? 'posting.from' : 'form.field.warehouse'), warehouse.label],
            [text('posting.to'), transfer ? target.label : null],
            [text('form.field.supplier'), supplier.label || null],
            [text('form.field.supplierDocument'), supplierNumber.trim() || null],
            [text('form.field.comment'), comment.trim() || null],
            [text('employee.label'), employee.name],
          ]}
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
      {toFix.length > 0 && !error && !listed && (
        <p role="alert" className="error" ref={holdRefusal}>
          {toFix.map((fault, i) => (i < toFix.length - 1 ? fault.text.replace(/\.$/, '') : fault.text)).join('. ')}
        </p>
      )}
      {toFix.length > 0 && !error && listed && (
        <div role="alert" className="error refusal-list" ref={holdRefusal}>
          <p>{text('openingStock.fix')}</p>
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
        freeLines(kind, answer).map((line) => (
          <Banner key={line} role="alert">
            <WarnIcon />
            {intl.formatMessage(message(receipt ? 'stockDoc.zeroCost.receipt' : 'stockDoc.zeroCost.issue'), {
              line,
              product: productText(
                { name: lines[line - 1]?.productLabel ?? '', code: lines[line - 1]?.code ?? null, unit: null },
                text('sales.missing'),
              ),
            })}
          </Banner>
        ))}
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

      {/* Locked while a request is out, so what is on screen stays what was sent. */}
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
              }}
            />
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
          {!phone && !recorded && <EmployeeSelect choice={employee} warehouseId={warehouse.id} />}
          {answer?.employeeName && (
            <label>
              {text('employee.label')}
              <input type="text" readOnly value={answer.employeeName} />
            </label>
          )}
        </div>

        <div className="line-panel">
          <LineToolbar
            table={table}
            removeName={intl.formatMessage(message('form.line.remove'), {
              product: lines.find((line) => line.key === table.current)?.productLabel || text('form.line.noProduct'),
            })}
          />
        <table className="document-lines" data-cards {...table.tableProps}>
          <thead>
            <tr>
              <th>{text('form.line.no')}</th>
              <th>{text('form.line.product')}</th>
              <th className="amount">{text('posting.quantity')}</th>
              {costed && <th className="amount">{text('posting.unitCost')}</th>}
              {opening && <th className="amount">{text('journal.column.totalCost')}</th>}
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
              return (
                <tr key={line.key} {...table.rowProps(line.key)} data-refused={error?.cells?.some((cell) => cell.key === line.key) || undefined}>
                  <td data-card="index">{n}</td>
                  <td data-card="title" data-field="productId" data-label={text('form.line.product')}>
                    <ReferenceSelect
                      entity="product"
                      only={STOCKED}
                      ariaLabel={atLine('form.line.product', n)}
                      value={line.productId}
                      label={line.productLabel}
                      disabled={locked}
                      forLine
                      stockAt={{ warehouseId: warehouse.id, needed: transfer || kind === 'issue' ? line.quantity : undefined }}
                      onChange={(productId, productLabel, row) =>
                        editLine(line.key, {
                          productId,
                          productLabel,
                          unit: row?.unitCode,
                          code: row?.code,
                          ...(productId === line.productId ? {} : { series: NO_SERIES }),
                        })
                      }
                    />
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
                  </td>
                  {costed && (
                    <td className="amount" data-field="unitCost" data-label={text('posting.unitCost')}>
                      <DecimalInput
                        label={atLine('posting.unitCost', n)}
                        invalid={bad('unitCost', line.key)}
                        value={line.unitCost}
                        disabled={locked}
                        show={shown}
                        onChange={(unitCost) => editLine(line.key, { unitCost })}
                      />
                      {badUnitCost && <small className="field-note">{badUnitCost}</small>}
                    </td>
                  )}
                  {opening && (
                    <td className="amount" data-label={text('journal.column.totalCost')}>
                      {amount === null ? '—' : money(amount)}
                    </td>
                  )}
                </tr>
              )
            })}
          </tbody>
        </table>
        </div>
        {opening && (
          <div className="document-foot">
            <dl className="document-totals">
              <dt>{text('journal.column.totalCost')}</dt>
              <dd>{total === null ? '—' : money(total)}</dd>
            </dl>
          </div>
        )}
      </fieldset>
    </section>
  )
}
