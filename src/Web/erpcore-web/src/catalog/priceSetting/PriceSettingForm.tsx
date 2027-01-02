import { useEffect, useEffectEvent, useMemo, useRef, useState } from 'react'
import { Button, Menu, MenuItem, MenuTrigger, Popover, Text } from 'react-aria-components'
import { useIntl } from 'react-intl'
import { useAuth } from '../../auth/AuthProvider'
import { can } from '../../auth/session'
import { ConfirmDialog } from '../../components/ConfirmDialog'
import { useDocumentName } from '../../components/documentWindows'
import { LeaveDialog } from '../../components/LeaveDialog'
import { ProblemText } from '../../components/ProblemText'
import { pinnedBar } from '../../components/pinnedBar'
import { LoadError, Skeleton } from '../../components/states'
import { usePhone } from '../../components/usePhone'
import { useWindowState } from '../../components/windowContext'
import { BarSum } from '../../documents/BarSum'
import { DocumentHeading, FormButton, useDocumentKeys } from '../../documents/DocumentChrome'
import { matchesSearch } from '../../documents/foldSearch'
import { LineToolbar, useLineTable } from '../../documents/LineTable'
import { useAsked } from '../../documents/useAsked'
import { useFailureText } from '../../documents/useFailureText'
import { useDisplayFormat } from '../../i18n/displayFormat'
import { formatDate, formatTrimmedQuantity } from '../../i18n/format'
import { message, type MessageKey } from '../../i18n/locale'
import type { Said } from '../../i18n/useProblemTitle'
import { getJson, type PriceList } from '../../journal/api'
import { Pager } from '../../journal/Pager'
import { PostConfirm } from '../../journal/PostConfirm'
import { useMemberNames } from '../../journal/useMemberNames'
import { ProblemError, type PriceFault } from '../../metadata/api'
import { useCompanyDate } from '../../today'
import { useUnsavedChanges } from '../../unsaved'
import { PriceListDialog } from '../PriceListDialog'
import { PriceFaultList } from './PriceFaults'
import { PriceWarnings } from './PriceWarnings'
import {
  checkPriceDocument,
  currentPrices,
  CURRENT_CHUNK,
  deletePriceDocument,
  fillProducts,
  getPriceDocument,
  getPriceSettings,
  postPriceDocument,
  savePriceDocument,
  unpostPriceDocument,
  type FillRequest,
  type PriceCheck,
  type PriceDocument,
  type PriceDocumentStatus,
  type PriceSettings,
} from './api'
import { FillDialog, type FillKind } from './FillDialog'
import {
  addProducts,
  applyPercent,
  cellKey,
  copyPrices,
  currentOf,
  emptyRow,
  inputOf,
  pinFaults,
  rowFaults,
  rowsOf,
  sentRows,
  withList,
  withoutCells,
  writesAPrice,
  type Current,
  type PinnedFault,
  type PriceRow,
  repricedBy,
} from './grid'
import { PercentDialog } from './PercentDialog'
import { PriceTable } from './PriceTable'
import type { OpenRecord } from './PriceSetting'
import { STATE_OF } from './PriceSettingJournal'
import { useVatPayerToday } from '../../sales/useVatPayerToday'

/** The most price types one document has. */
const MAX_LISTS = 20

/** The lines drawn at once, on a computer and on a phone (ERPCO-1119): thousands drawn together are slow to type in. */
const PAGE = 100
const PHONE_PAGE = 50

const STATUS_TEXT: Record<PriceDocumentStatus, MessageKey> = {
  draft: 'sales.status.draft',
  posted: 'sales.status.posted',
  unposted: 'journal.status.cancelled',
}

/** What the form holds: the document as the server last answered it, and what has been typed since. */
type Draft = {
  id: string | null
  number: string | null
  status: PriceDocumentStatus
  createdBy: string | null
  version?: number
  /** `null` until a date is typed: a new document takes the company's today. */
  date: string | null
  comment: string
  zeroPricesOff: boolean
  listIds: string[]
  /** The names the document came with, for a price type the list read does not have. */
  listNames: Record<string, string>
  rows: PriceRow[]
  next: PriceDocument['next']
}

type Question =
  | { kind: 'post'; close: boolean; /** `null` when the check did not answer. */ check: PriceCheck | null }
  | { kind: 'unpost' }
  | { kind: 'delete' }
  | { kind: 'leave' }
  | { kind: 'percent' }
  | { kind: 'fill'; fill: FillKind }
  | { kind: 'list' }

/** One line of why posting could not be cancelled; a press on it goes to what it names. */
type RefusedLine = { id: string; text: string; go?: () => void }

type Refused = { code: string; lines: RefusedLine[]; todo: MessageKey }

/**
 * One price setting document (GH #775). A draft is saved, changed and deleted; posting writes its prices and gives it a number,
 * unposting takes them back. A posted or unposted document is read only.
 */
export function PriceSettingForm({
  id,
  copyFrom,
  onClose,
  onCopy,
  onOpenDocument,
  openItem,
}: {
  id: string | null
  /** The document a new draft starts as a copy of. */
  copyFrom?: string
  onClose: () => void
  onCopy: (id: string) => void
  onOpenDocument: (id: string) => void
  openItem?: OpenRecord
}) {
  const intl = useIntl()
  const t = (key: MessageKey, values?: Record<string, string | number>) => intl.formatMessage(message(key), values)
  // Says what a price means: with VAT still to be added, or what the buyer pays.
  const payer = useVatPayerToday()
  const format = useDisplayFormat()
  const { user } = useAuth()
  const { visit } = useWindowState()
  const failureText = useFailureText()
  const members = useMemberNames(true)
  const { today: companyToday, retry: readTodayAgain } = useCompanyDate()
  const mayWrite = can(user, 'catalog.write')
  const mayPost = can(user, 'catalog.prices.post')

  const lastKey = useRef(0)
  const newKey = () => `row-${++lastKey.current}`
  const removedAt = useRef<Record<string, number>>({})
  const pressed = useRef(false)
  const form = useRef<HTMLElement>(null)
  const panel = useRef<HTMLDivElement>(null)
  const phone = usePhone()

  // What is typed to find goods in the document, and the page drawn of what it finds. Both only change what is seen.
  const [find, setFind] = useState('')
  const [page, setPage] = useState(0)
  // The lines given their product while the document was searched: they stay, whatever they are called.
  const [kept, setKept] = useState<ReadonlySet<string>>(new Set())
  // A row to turn the pages to: a fault or a warning was pressed.
  const [turnTo, setTurnTo] = useState<string | null>(null)

  const [lists, setLists] = useState<PriceList[]>([])
  const [draft, setDraft] = useState<Draft | null>(null)
  const [changed, setChanged] = useState(false)
  const [loadError, setLoadError] = useState<{ cause: unknown } | null>(null)
  const [attempt, setAttempt] = useState(0)
  const [busy, setBusy] = useState(false)
  const [question, setQuestion] = useState<Question | null>(null)
  const [failure, setFailure] = useState<Said | null>(null)
  const [note, setNote] = useState<MessageKey | null>(null)
  /** Rows whose product the server no longer takes. */
  const [gone, setGone] = useState<{ key: string; productId: string }[]>([])
  /** Why the last post was refused, until something is edited, saved or posted again. */
  const [postFaults, setPostFaults] = useState<PinnedFault[]>([])
  /** The box to go to once the question is off the screen; each press is a new object. */
  const [target, setTarget] = useState<{ key: string; listId?: string } | null>(null)
  const [refused, setRefused] = useState<Refused | null>(null)
  /** The date the server refused as past; changing the date, or switching past dates on, lifts the refusal. */
  const [refusedDate, setRefusedDate] = useState<string | null>(null)
  const [settings, setSettings] = useState<PriceSettings | null>(null)
  const [read, setRead] = useState<{ of: string; values: Current }>({ of: '', values: {} })
  const [readError, setReadError] = useState<{ cause: unknown } | null>(null)
  const [readAttempt, setReadAttempt] = useState(0)

  function fromDocument(document: PriceDocument): Draft {
    return {
      id: document.id,
      number: document.number,
      status: document.status,
      createdBy: document.createdBy,
      version: document.version,
      date: document.documentDate,
      comment: document.comment ?? '',
      zeroPricesOff: document.zeroPricesOff,
      listIds: document.lists.map((list) => list.priceListId),
      listNames: Object.fromEntries(document.lists.map((list) => [list.priceListId, list.name])),
      rows: rowsOf(document, newKey),
      next: document.next,
    }
  }

  useEffect(() => {
    const abort = new AbortController()
    const source = id ?? copyFrom
    Promise.all([
      getJson<PriceList[]>('/api/catalog/price-lists', abort.signal),
      source ? getPriceDocument(source, abort.signal) : null,
    ]).then(
      ([found, document]) => {
        if (abort.signal.aborted) return
        setLists(found)
        setLoadError(null)
        if (!document) {
          setDraft({
            id: null,
            number: null,
            status: 'draft',
            createdBy: user?.userId ?? null,
            date: null,
            comment: '',
            zeroPricesOff: true,
            // The cost list is not a price anybody sells at, and beside the selling prices it reads as one (decision 222).
            // It is added by hand.
            listIds: found.filter((list) => list.standardKind !== 'cost').slice(0, MAX_LISTS).map((list) => list.id),
            listNames: {},
            rows: [emptyRow(newKey())],
            next: null,
          })
        } else if (id === null) {
          const copy = fromDocument(document)
          setDraft({
            ...copy,
            id: null,
            number: null,
            status: 'draft',
            createdBy: user?.userId ?? null,
            version: undefined,
            date: null,
            next: null,
          })
          setChanged(true)
        } else {
          setDraft(fromDocument(document))
        }
      },
      (cause) => !abort.signal.aborted && setLoadError({ cause }),
    )
    return () => abort.abort()
    // Read once per form, and again only on retry: a later read must not replace what was typed.
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [attempt])

  // The setting may have been changed while the window was away.
  useEffect(() => {
    const abort = new AbortController()
    getPriceSettings(abort.signal).then(
      (found) => {
        if (abort.signal.aborted) return
        setSettings(found)
        if (found.allowPastDates) setRefusedDate(null)
      },
      // Without it the server still refuses a past date at posting.
      () => undefined,
    )
    return () => abort.abort()
  }, [visit])

  const isDraft = draft === null || draft.status === 'draft'
  const readOnly = !isDraft || !mayWrite
  const date = draft?.date ?? companyToday
  const rows = draft?.rows ?? []
  const listIds = draft?.listIds ?? []
  // Prices may have changed elsewhere while the window was away, so a return reads them again.
  const readOf = `${date}|${visit}`
  const values: Current = read.of === readOf ? read.values : {}
  const unread = isDraft
    ? [...new Set(sentRows(rows).map((row) => row.productId))].filter((productId) =>
        listIds.some((listId) => values[cellKey(productId, listId)] === undefined),
      )
    : []
  const unreadKey = `${readOf}|${listIds.join()}|${unread.join()}`

  useEffect(() => {
    if (!date || listIds.length === 0 || unread.length === 0) return
    const abort = new AbortController()
    const chunks = Array.from({ length: Math.ceil(unread.length / CURRENT_CHUNK) }, (_, index) =>
      unread.slice(index * CURRENT_CHUNK, (index + 1) * CURRENT_CHUNK),
    )
    Promise.all(
      chunks.map((chunk) =>
        currentPrices(chunk, listIds, date, abort.signal).then((found) => currentOf(chunk, listIds, found)),
      ),
    ).then(
      (found) => {
        if (abort.signal.aborted) return
        setReadError(null)
        setRead((now) => ({ of: readOf, values: Object.assign({}, now.of === readOf ? now.values : {}, ...found) }))
      },
      (cause) => !abort.signal.aborted && setReadError({ cause }),
    )
    return () => abort.abort()
    // `unreadKey` says which date, visit, price types and products are still unread.
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [unreadKey, readAttempt])

  useUnsavedChanges(changed && !readOnly)

  useDocumentName(draft?.id ?? id, {
    number: draft?.number,
    // A price document is with nobody, so a draft goes by its date.
    party: draft?.id && !draft.number && date ? formatDate(date, format) : undefined,
    date: draft && date ? formatDate(date, format) : undefined,
    posted: draft !== null && !isDraft,
  })

  // A window shown again may hold what has since changed: posted or unposted by someone else (decision 122). A form with
  // nothing typed reads it again; one with typed values keeps them, and the server refuses a save of an old version.
  const readAt = useRef(visit)
  const refresh = useEffectEvent((next: PriceDocument) => {
    if (!draft || changed || pressed.current) return
    if (next.version === draft.version && next.status === draft.status && next.next?.id === draft.next?.id) return
    setPostFaults([])
    setDraft(fromDocument(next))
  })
  const reread = useEffectEvent((signal: AbortSignal) => {
    if (!draft?.id || changed || pressed.current) return
    getPriceDocument(draft.id, signal).then(
      (next) => !signal.aborted && refresh(next),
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

  // `next` names no product: the later document is read for the ones this document shares with it (ERPCO-752, point 11).
  const nextId = draft?.status === 'posted' ? draft.next?.id : undefined
  const [later, setLater] = useState<PriceDocument | null>(null)
  useEffect(() => {
    if (!nextId) return
    const abort = new AbortController()
    getPriceDocument(nextId, abort.signal).then(
      (found) => !abort.signal.aborted && setLater(found),
      () => undefined, // the line still leads there, naming no product
    )
    return () => abort.abort()
  }, [nextId])
  const repriced = useMemo(
    () => (draft && later && later.id === nextId ? repricedBy(draft.rows, draft.zeroPricesOff, later) : []),
    [draft, later, nextId],
  )

  const faults = useAsked(rowFaults(rows, listIds))

  /** What the last try was refused with is old as soon as anything is edited or tried again (ERPCO-752). */
  function forgetRefusal() {
    setPostFaults([])
    setFailure(null)
    setGone([])
  }

  function edit(change: (now: Draft) => Partial<Draft>) {
    forgetRefusal()
    setDraft((now) => (now ? { ...now, ...change(now) } : now))
    setChanged(true)
    setNote(null)
  }

  const editRow = (key: string, change: (row: PriceRow) => PriceRow) =>
    edit((now) => ({ rows: now.rows.map((row) => (row.key === key ? change(row) : row)) }))

  const wanted = find.trim()
  // A line with no product yet has no name to be found by, so it stays.
  const found = wanted
    ? rows.filter((row) => row.productId === '' || kept.has(row.productId) || matchesSearch(`${row.name} ${row.code ?? ''}`, wanted))
    : rows
  const pageSize = phone ? PHONE_PAGE : PAGE
  const pageAt = Math.min(page, Math.max(0, Math.ceil(found.length / pageSize) - 1))
  const drawn = found.slice(pageAt * pageSize, (pageAt + 1) * pageSize)
  const numbers = new Map(rows.map((row, index) => [row.key, index + 1]))

  function search(typed: string) {
    setFind(typed)
    setKept(new Set())
    setPage(0)
  }

  // Found here, from the rows as they are now: what was pressed may have been worded before a line was deleted.
  if (turnTo !== null) {
    setTurnTo(null)
    const index = rows.findIndex((row) => row.key === turnTo)
    if (index >= 0) setPage(Math.floor(index / pageSize))
  }

  const table = useLineTable({
    keys: rows.map((row) => row.key),
    readOnly,
    byColumn: true,
    paged: {
      found: found.map((row) => row.key),
      shown: drawn.map((row) => row.key),
      open: (key) => setPage(Math.floor(found.findIndex((row) => row.key === key) / pageSize)),
    },
    onAdd: () => {
      const key = newKey()
      edit((now) => ({ rows: [...now.rows, emptyRow(key)] }))
      // The new line is the last one: its page, with nothing hidden.
      search('')
      setPage(Math.floor(rows.length / pageSize))
    },
    onRemove: (key) => edit((now) => ({ rows: now.rows.filter((row) => row.key !== key) })),
  })

  const past = companyToday !== '' && date !== '' && date < companyToday
  // The server counts the same day, the company's, so what it would refuse is said before it is asked.
  const tooEarly = past && settings !== null && !settings.allowPastDates
  const dateRefused = !readOnly && (tooEarly || (date !== '' && refusedDate === date))

  const listName = (listId: string) =>
    lists.find((list) => list.id === listId)?.name ?? draft?.listNames[listId] ?? t('sales.missing')

  /** The server refused the date as past: its day may have turned since it was read here, so it is read again. */
  function refuseDate() {
    setRefusedDate(date)
    readTodayAgain()
  }

  /** The date has its own message and button beside it, so a refusal for nothing else needs no list. */
  function showFaults(found: PriceFault[], stored: PriceRow[]) {
    if (found.some((fault) => fault.kind === 'date_past')) refuseDate()
    if (found.some((fault) => fault.kind !== 'date_past')) setPostFaults(pinFaults(found, stored))
  }

  function explain(cause: unknown) {
    if (cause instanceof ProblemError) {
      if (cause.priceFaults) return showFaults(cause.priceFaults, rows)
      if (cause.code === 'catalog.price_date_past') return refuseDate()
      if (cause.code === 'catalog.price_setting.price_changed_later') return setRefused(changedSince(cause))
      if (cause.code === 'catalog.price_setting.in_use') return setRefused(stoodOn(cause))
      // The server counts the rows it was sent, which leave out the empty ones.
      const sent = sentRows(rows)
      const lost = Object.keys(cause.errors).flatMap((path) => {
        const match = /^\/lines\/(\d+)\/productId$/.exec(path)
        const row = match && sent[Number(match[1])]
        return row ? [{ key: row.key, productId: row.productId }] : []
      })
      if (lost.length > 0) return setGone(lost)
    }
    setFailure(failureText(cause))
  }

  /** A row by its number and product, as the start of a sentence about it. */
  const rowStart = (n: number, product: string) =>
    product ? t('priceSetting.fault.where', { n, product }) : t('priceSetting.fault.whereEmpty', { n })

  /** The prices replaced since this document wrote them. The server counts the rows as they are stored, from 0. */
  function changedSince(cause: ProblemError): Refused {
    const reasons: string[] = []
    const lines = Object.entries(cause.errors).map(([path, found]) => {
      const [, index, listId = ''] = /^\/lines\/(\d+)\/cells\/(.+)$/.exec(path) ?? []
      const row = rows[Number(index)]
      reasons.push(...found)
      return {
        id: path,
        text: `${rowStart(Number(index) + 1, row?.name ?? t('sales.missing'))} ${listName(listId)} — ${found.map(replacedText).join(', ')}`,
        go: row && (() => goTo(row.key, listId)),
      }
    })
    // Only a later document can be unposted; a price from the product card or a removed one stays as it is.
    const byDocuments = reasons.every((reason) => reason.startsWith('replaced by document '))
    return {
      code: cause.code!,
      lines,
      todo: byDocuments ? 'priceSetting.unpost.todo.laterFirst' : 'priceSetting.unpost.todo.newDocument',
    }
  }

  /**
   * The rows of this document that posted documents took a price from, then those documents, each with its rows. A posted invoice
   * stays posted, so only a new price document changes prices.
   */
  function stoodOn(cause: ProblemError): Refused {
    const ids = cause.errors['/documentIds'] ?? []
    const kinds = cause.errors['/documentKinds'] ?? []
    const held: RefusedLine[] = (cause.held?.rows ?? []).map(({ line, productName }) => {
      const row = rows[line]
      return {
        id: `row-${line}`,
        text: t('priceSetting.unpost.row', { n: line + 1, product: productName }),
        go: row && (() => goTo(row.key)),
      }
    })
    const ofDocument = new Map((cause.held?.blockers ?? []).map((one) => [one.id, one.lines.map((line) => line + 1)]))
    const withRows = (text: string, id: string | undefined) => {
      const numbers = ofDocument.get(id ?? '')
      return numbers?.length ? t('priceSetting.unpost.ofRows', { document: text, rows: numbers.join(', ') }) : text
    }
    const documents = (cause.errors['/documents'] ?? []).map((named, index) => {
      // The server writes `{kind} {number}, dd.MM.yyyy`.
      const [, number, day, month, year] = /^Invoice (.*), (\d{2})\.(\d{2})\.(\d{4})$/.exec(named) ?? []
      if (kinds[index] !== 'Invoice' || number === undefined) return { id: ids[index] ?? named, text: withRows(named, ids[index]) }
      const id = ids[index]
      return {
        id: id ?? named,
        text: withRows(t('priceSetting.unpost.invoice', { number, date: formatDate(`${year}-${month}-${day}`, format) }), id),
        go:
          id && openItem && can(user, 'sales.read')
            ? () => {
                setRefused(null)
                openItem('sales', 'sales.documents', id)
              }
            : undefined,
      }
    })
    // The total is true for everyone; the documents are named only to who may read them, and not beyond a number.
    const unnamed = (cause.held?.total ?? 0) - documents.length
    const rest = unnamed > 0 ? [{ id: 'unnamed', text: t('priceSetting.unpost.unnamed', { count: unnamed }) }] : []
    return { code: cause.code!, lines: [...held, ...documents, ...rest], todo: 'priceSetting.unpost.todo.newDocument' }
  }

  function replacedText(reason: string): string {
    const byDocument = /^replaced by document (.+)$/.exec(reason)
    if (byDocument) return t('priceSetting.replaced.document', { number: byDocument[1] })
    return t(reason === 'the row was removed' ? 'priceSetting.replaced.removed' : 'priceSetting.replaced.card')
  }

  /** One request at a time, the form locked while it runs. */
  async function run(work: () => Promise<void>) {
    if (pressed.current) return
    pressed.current = true
    setBusy(true)
    setFailure(null)
    setNote(null)
    setGone([])
    try {
      await work()
    } catch (cause) {
      explain(cause)
    } finally {
      pressed.current = false
      setBusy(false)
    }
  }

  function apply(document: PriceDocument): Draft {
    const next = fromDocument(document)
    setDraft(next)
    setChanged(false)
    return next
  }

  const save = (now: Draft) =>
    savePriceDocument(
      now.id,
      inputOf({ documentDate: date, comment: now.comment, zeroPricesOff: now.zeroPricesOff }, now.listIds, now.rows, now.version),
    )

  function saveDraft() {
    forgetRefusal()
    if (!draft || !date || !faults.ask()) return
    void run(async () => void apply(await save(draft)))
  }

  /** The draft as the server has it, saved first when anything was typed; kept even when posting is refused. */
  const stored = async (now: Draft) => (changed || now.id === null || now.version === undefined ? apply(await save(now)) : now)

  function askPost(close: boolean) {
    forgetRefusal()
    if (!draft || !date || !faults.ask()) return
    if (!writesAPrice(draft.rows, draft.listIds, draft.zeroPricesOff)) {
      setFailure({ text: t('priceSetting.nothingToPost') })
      return
    }
    void run(async () => {
      // The server checks what is stored, so what was typed is saved before the question.
      const now = await stored(draft)
      setNote('priceWarn.checking')
      let check: PriceCheck | null = null
      try {
        check = await checkPriceDocument(now.id!)
      } catch (cause) {
        if (cause instanceof ProblemError && cause.code === 'catalog.price_setting.not_draft') throw cause
        // It only warns: posting checks again, so it is still offered.
      } finally {
        setNote(null)
      }
      if (check && check.faults.length > 0) showFaults(check.faults, now.rows)
      else setQuestion({ kind: 'post', close, check })
    })
  }

  function post(close: boolean) {
    setQuestion(null)
    if (!draft) return
    void run(async () => {
      const now = await stored(draft)
      const documentId = now.id!
      try {
        apply(await postPriceDocument(documentId, now.version!))
      } catch (cause) {
        if (!(cause instanceof ProblemError && cause.code === 'catalog.write_contended')) throw cause
        // Changed elsewhere since it was read (decision 122). Nothing typed is unsaved here, so the stored document is shown.
        apply(await getPriceDocument(documentId))
        setFailure({ text: t('priceSetting.changedElsewhere') })
        return
      }
      if (close) onClose()
    })
  }

  function unpost() {
    setQuestion(null)
    const documentId = draft?.id
    if (!documentId) return
    void run(async () => void apply(await unpostPriceDocument(documentId)))
  }

  function remove() {
    setQuestion(null)
    const documentId = draft?.id
    if (!documentId) return
    void run(async () => {
      await deletePriceDocument(documentId)
      setChanged(false)
      onClose()
    })
  }

  function fill(request: FillRequest, keepTyped: boolean) {
    setQuestion(null)
    void run(async () => {
      const found = await fillProducts(request)
      edit((now) => ({
        rows:
          request.mode === 'copy'
            ? copyPrices(now.rows, found, request.priceListIds[0], keepTyped, newKey)
            : addProducts(now.rows, found, newKey),
      }))
      if (found.length === 0) setNote('priceSetting.fill.none')
    })
  }

  function listCreated() {
    setQuestion(null)
    const known = new Set(lists.map((list) => list.id))
    void run(async () => {
      const found = await getJson<PriceList[]>('/api/catalog/price-lists')
      setLists(found)
      const added = found.filter((list) => !known.has(list.id)).map((list) => list.id)
      edit((now) => ({ listIds: [...now.listIds, ...added].slice(0, MAX_LISTS) }))
    })
  }

  function goTo(key: string | undefined, listId?: string) {
    setQuestion(null)
    setRefused(null)
    if (key === undefined) return
    // The row may be on another page, or hidden by the search.
    search('')
    setTurnTo(key)
    setTarget({ key, listId })
  }

  // After the render that takes the question away: an open dialog would take the focus back.
  useEffect(() => {
    if (!target) return
    const row = form.current?.querySelector<HTMLElement>(`tr[data-line="${target.key}"]`)
    const box = target.listId && row?.querySelector<HTMLElement>(`td[data-list="${target.listId}"] input`)
    const found = box || row?.querySelector<HTMLElement>('td[data-card="title"] :is(input, select, button)') || row
    found?.focus()
    // Focus alone leaves a box that sits under the foot's key hints where it was: it counts as seen (decision 174, ERPCO-739).
    found?.scrollIntoView?.({ block: 'center', inline: 'nearest' })
  }, [target])

  const requestClose = () => (changed && !readOnly ? setQuestion({ kind: 'leave' }) : onClose())

  useDocumentKeys(form, {
    postClose: !readOnly && mayPost && !dateRefused && !busy ? () => askPost(true) : undefined,
    save: !readOnly && !busy ? saveDraft : undefined,
    close: requestClose,
  })

  if (!draft) {
    return (
      <section className="records document" ref={form}>
        {loadError ? (
          <LoadError
            text={failureText(loadError.cause).text}
            cause={loadError.cause}
            onRetry={() => {
              setLoadError(null)
              setAttempt((now) => now + 1)
            }}
          />
        ) : (
          <Skeleton />
        )}
        <button type="button" className="journal-button" onClick={onClose}>
          {t('form.close')}
        </button>
      </section>
    )
  }

  const settled = !isDraft
  const title = draft.number
    ? t('priceSetting.title.numbered', { number: draft.number })
    : t('priceSetting.title.draft')
  const missingLists = lists.filter((list) => !draft.listIds.includes(list.id))
  const full = draft.listIds.length >= MAX_LISTS
  const currency = lists[0]?.currency ?? ''
  const responsible = draft.createdBy
    ? (members.get(draft.createdBy) ?? (draft.createdBy === user?.userId ? user.email : t('sales.missing')))
    : t('sales.missing')
  const wrong = postFaults.filter((fault) => fault.kind !== 'date_past' || dateRefused)
  const invalid = new Set([
    ...faults.left.map((fault) => fault.id),
    ...wrong.flatMap((fault) => (fault.key && fault.priceListId ? [cellKey(fault.key, fault.priceListId)] : [])),
  ])
  const dateOff = dateRefused ? t('priceSetting.date.off') : null
  const count = sentRows(draft.rows).length
  const figure = (n: number) => formatTrimmedQuantity(String(n), format)
  const findText = t('priceSetting.find')
  const pager = (afterTurn?: () => void) => {
    if (found.length <= pageSize) return null
    const turn = (to: number) => {
      setPage(to)
      afterTurn?.()
    }
    return (
      <Pager
        range={`${figure(pageAt * pageSize + 1)}–${figure(pageAt * pageSize + drawn.length)} / ${figure(found.length)}`}
        hasPrev={pageAt > 0}
        hasNext={(pageAt + 1) * pageSize < found.length}
        onPrev={() => turn(pageAt - 1)}
        onNext={() => turn(pageAt + 1)}
      />
    )
  }
  const goneNow = gone.flatMap(({ key, productId }) => {
    const index = draft.rows.findIndex((row) => row.key === key)
    return draft.rows[index]?.productId === productId ? [{ key, row: index + 1, name: draft.rows[index].name }] : []
  })
  const onScreen = [
    ...faults.left.map((fault) => ({
      ...fault,
      // The space parts it from the row's button before it.
      text: ` ${t(`priceSetting.fault.${fault.kind}`, {
        list: fault.listId ? listName(fault.listId) : '',
        typed: fault.typed ?? '',
        first: fault.first ?? 0,
      })}`,
    })),
    ...goneNow.map((row) => ({ ...row, id: `gone-${row.key}`, listId: undefined, text: ` ${t('priceSetting.fault.gone')}` })),
  ]
  const filling = busy || readOnly || draft.listIds.length === 0 || !date

  return (
    <section className="records document" ref={form} aria-busy={busy}>
      <DocumentHeading
        title={title}
        date={date ? formatDate(date, format) : null}
        status={{ state: STATE_OF[draft.status], text: t(STATUS_TEXT[draft.status]) }}
        unsaved={changed && !readOnly}
      />
      <div className="journal-toolbar list-toolbar" role="toolbar" aria-label={t('journal.toolbar')}>
        {!readOnly && (
          // Pinned at the foot of a phone (ERPCO-1119), as on a receipt.
          <span className="document-primary" ref={pinnedBar}>
            {phone && <BarSum lines={count} />}
            {mayPost && (
              <FormButton
                text={t('priceSetting.postClose')}
                shortcut="postClose"
                primary={!dateRefused}
                offReason={dateOff}
                busy={busy}
                onClick={() => askPost(true)}
              />
            )}
            <FormButton
              text={t('record.save')}
              shortcut="save"
              primary={!mayPost || dateRefused}
              busy={busy}
              onClick={saveDraft}
            />
          </span>
        )}
        {!readOnly && mayPost && (
          <FormButton text={t('priceSetting.post')} offReason={dateOff} busy={busy} onClick={() => askPost(false)} />
        )}
        {!readOnly && draft.id && (
          <>
            <span className="journal-separator" aria-hidden="true" />
            <FormButton text={t('priceSetting.delete')} busy={busy} onClick={() => setQuestion({ kind: 'delete' })} />
          </>
        )}
        {draft.status === 'posted' && mayPost && (
          <FormButton text={t('priceSetting.unpost')} busy={busy} onClick={() => setQuestion({ kind: 'unpost' })} />
        )}
        {settled && mayWrite && draft.id && (
          <FormButton
            text={t('priceSetting.copy')}
            primary={draft.status === 'unposted'}
            busy={busy}
            onClick={() => draft.id && onCopy(draft.id)}
          />
        )}
        <span className="journal-toolbar-end">
          <FormButton text={t('form.close')} shortcut="close" busy={busy} onClick={requestClose} />
        </span>
      </div>

      {draft.status === 'posted' && draft.next && (
        <p className="next-document">
          {intl.formatMessage(message(repriced.length > 0 ? 'priceSetting.nextFor' : 'priceSetting.next'), {
            product: repriced[0],
            more: repriced.length - 1,
            number: (
              <button key="next" type="button" className="link-button" onClick={() => draft.next && onOpenDocument(draft.next.id)}>
                {draft.next.number ?? t('sales.missing')}
              </button>
            ),
          })}
        </p>
      )}
      <PriceFaultList
        faults={wrong}
        rowNumber={(key) => draft.rows.findIndex((row) => row.key === key) + 1}
        onGo={(fault) => goTo(fault.key, fault.priceListId)}
        onOpenDocument={onOpenDocument}
      />
      {draft.status === 'unposted' && <p className="form-hint">{t('priceSetting.unposted.note')}</p>}
      {failure && (
        <p role="alert" className="error">
          <ProblemText said={failure} />
        </p>
      )}
      {onScreen.length > 0 && (
        <div role="alert" className="error refusal-list price-faults">
          <ul>
            {onScreen.map((fault) => (
              <li key={fault.id}>
                <button type="button" className="fault-where" onClick={() => goTo(fault.key, fault.listId)}>
                  {rowStart(fault.row, fault.name)}
                </button>
                {fault.text}
              </li>
            ))}
          </ul>
        </div>
      )}

      <fieldset className="form-body" disabled={busy}>
        <div className="document-fields price-header">
          {/* A draft has no number yet, and its title says it is one: the room goes to the lines (decision 222). */}
          {draft.number && (
            <label>
              <span>{t('journal.column.number')}</span>
              <input type="text" readOnly value={draft.number} />
            </label>
          )}
          <label>
            <span>{t('journal.column.date')}</span>
            {readOnly ? (
              <input type="text" readOnly value={date ? formatDate(date, format) : ''} />
            ) : (
              <input
                type="date"
                required
                value={date}
                aria-invalid={dateRefused || undefined}
                onChange={(event) => {
                  const typed = event.target.value
                  edit(() => ({ date: typed }))
                }}
              />
            )}
          </label>
          <label>
            <span>{t('journal.column.responsible')}</span>
            <input type="text" readOnly value={responsible} />
          </label>
          <div role="group" className="price-types-field" aria-label={t('priceSetting.priceTypes')}>
            <span>{t('priceSetting.priceTypes')}</span>
            <span className="price-types">
              {draft.listIds.map((listId, index) =>
                readOnly ? (
                  <span key={listId} className="price-type">
                    {listName(listId)}
                  </span>
                ) : (
                  <button
                    key={listId}
                    type="button"
                    className="journal-button price-type"
                    aria-label={t('priceSetting.priceType.remove', { name: listName(listId) })}
                    onClick={() => {
                      removedAt.current[listId] = index
                      edit((now) => ({
                        listIds: now.listIds.filter((other) => other !== listId),
                        rows: withoutCells(now.rows, listId),
                      }))
                    }}
                  >
                    {listName(listId)} <span aria-hidden="true">×</span>
                  </button>
                ),
              )}
              {!readOnly && (missingLists.length > 0 || mayPost) && (
                <MenuTrigger>
                  <Button className="journal-button" isDisabled={full}>{`${t('priceSetting.priceType.add')} ▾`}</Button>
                  <Popover className="menu-popover" placement="bottom start">
                    <Menu
                      className="menu"
                      onAction={(key) => {
                        if (key === 'new') return setQuestion({ kind: 'list' })
                        const listId = String(key)
                        edit((now) => ({ listIds: withList(now.listIds, listId, removedAt.current[listId]) }))
                      }}
                    >
                      {missingLists.map((list) => (
                        <MenuItem key={list.id} id={list.id} className="menu-item" textValue={list.name}>
                          <Text slot="label">{list.name}</Text>
                        </MenuItem>
                      ))}
                      {mayPost && (
                        <MenuItem id="new" className="menu-item" textValue={t('priceSetting.priceType.new')}>
                          <Text slot="label">{t('priceSetting.priceType.new')}</Text>
                        </MenuItem>
                      )}
                    </Menu>
                  </Popover>
                </MenuTrigger>
              )}
            </span>
          </div>
          <label>
            <span>{t('journal.column.comment')}</span>
            <input
              type="text"
              maxLength={1000}
              readOnly={readOnly}
              value={draft.comment}
              onChange={(event) => {
                const comment = event.target.value
                edit(() => ({ comment }))
              }}
            />
          </label>
          <label className="journal-toggle">
            <input
              type="checkbox"
              checked={draft.zeroPricesOff}
              disabled={readOnly}
              onChange={(event) => {
                const zeroPricesOff = event.target.checked
                edit(() => ({ zeroPricesOff }))
              }}
            />
            {t('priceSetting.zeroPricesOff')}
          </label>
        </div>

        {dateRefused && (
          <div role="alert" className="error">
            <p>{t('priceSetting.date.refused', { date: formatDate(companyToday, format) })}</p>
            <button type="button" className="journal-button" onClick={() => edit(() => ({ date: companyToday }))}>
              {t('priceSetting.date.today')}
            </button>
            {openItem && can(user, 'catalog.settings.manage') && can(user, 'identity.company.manage') && (
              <button type="button" className="inline-action" onClick={() => openItem('settings', 'settings.company', 'prices')}>
                {t('priceSetting.date.openSetting')}
              </button>
            )}
          </div>
        )}
        {!readOnly && past && !dateRefused && settings?.allowPastDates && (
          <p className="form-hint">{t('priceSetting.date.pastNote', { date: formatDate(date, format) })}</p>
        )}

        {readError && (
          <LoadError
            text={failureText(readError.cause).text}
            cause={readError.cause}
            onRetry={() => {
              setReadError(null)
              setReadAttempt((now) => now + 1)
            }}
          />
        )}
        {note && (
          <p role="status" className="form-hint">
            {t(note)}
          </p>
        )}

        <div className="price-lines-head">
          <h3>{t('priceSetting.products', { n: count })}</h3>
          <p className="muted">
            {t(
              payer === false
                ? settled ? 'priceSetting.hint.settled.noVat' : 'priceSetting.hint.noVat'
                : settled ? 'priceSetting.hint.settled' : 'priceSetting.hint',
              { currency },
            )}
          </p>
        </div>
        <div className="line-panel" ref={panel}>
          <LineToolbar
            // The table's header has two rows, so the column of the current cell is not named.
            table={{ ...table, position: table.position && { ...table.position, column: null } }}
            removeName={t('form.line.remove', { product: draft.rows.find((row) => row.key === table.current)?.name ?? '' })}
          >
            <MenuTrigger>
              <Button className="journal-button" isDisabled={filling}>{`${t('priceSetting.fill')} ▾`}</Button>
              <Popover className="menu-popover" placement="bottom start">
                <Menu
                  className="menu"
                  onAction={(key) => {
                    if (key === 'all') fill({ mode: 'all', priceListIds: draft.listIds, on: date }, true)
                    else setQuestion({ kind: 'fill', fill: key as FillKind })
                  }}
                >
                  <MenuItem id="group" className="menu-item" textValue={t('priceSetting.fill.group')}>
                    <Text slot="label">{`${t('priceSetting.fill.group')}…`}</Text>
                    <Text slot="description">{t('priceSetting.fill.group.note')}</Text>
                  </MenuItem>
                  <MenuItem id="all" className="menu-item" textValue={t('priceSetting.fill.all')}>
                    <Text slot="label">{t('priceSetting.fill.all')}</Text>
                  </MenuItem>
                  <MenuItem id="without-price" className="menu-item" textValue={t('priceSetting.fill.withoutPrice')}>
                    <Text slot="label">{`${t('priceSetting.fill.withoutPrice')}…`}</Text>
                  </MenuItem>
                  <MenuItem id="copy" className="menu-item" textValue={t('priceSetting.fill.copy')}>
                    <Text slot="label">{`${t('priceSetting.fill.copy')}…`}</Text>
                  </MenuItem>
                </Menu>
              </Popover>
            </MenuTrigger>
            <button
              type="button"
              className="journal-button"
              // Changing by % starts from the current price of an empty cell, so it waits for them.
              disabled={filling || count === 0 || unread.length > 0}
              onClick={() => setQuestion({ kind: 'percent' })}
            >
              {t('priceSetting.percent.open')}
            </button>
          </LineToolbar>
          {(count > 1 || find !== '') && (
            <div className="count-find">
              <input
                type="search"
                aria-label={findText}
                placeholder={findText}
                autoComplete="off"
                enterKeyHint="search"
                value={find}
                onChange={(event) => search(event.target.value)}
                onKeyDown={(event) => {
                  // Escape empties the box; only an empty one lets it close the document.
                  if (event.key !== 'Escape' || !find) return
                  event.preventDefault()
                  search('')
                }}
              />
              {wanted && (
                <p className="muted" role="status">
                  {t('count.find.shown', { shown: figure(sentRows(found).length), total: figure(count) })}
                </p>
              )}
            </div>
          )}
          {!phone && pager()}
          <PriceTable
            table={table}
            rows={drawn}
            numbers={numbers}
            listIds={draft.listIds}
            listName={listName}
            current={values}
            readOnly={readOnly}
            settled={settled}
            zeroPricesOff={draft.zeroPricesOff}
            invalid={invalid}
            refused={new Set(wrong.flatMap((fault) => fault.key ?? []))}
            onProduct={(key, productId, name, unit, code) => {
              if (wanted) setKept((now) => new Set(now).add(productId))
              editRow(key, (row) => ({ ...row, productId, name, unit, code }))
            }}
            onPrice={(key, listId, value) => editRow(key, (row) => ({ ...row, cells: { ...row.cells, [listId]: value } }))}
          />
          {/* Pressed at the foot of a page, the next one is read from its top. */}
          {pager(() => panel.current?.scrollIntoView?.({ block: 'start' }))}
        </div>
      </fieldset>

      {question?.kind === 'post' && (
        <PostConfirm
          details={[
            [t('priceSetting.document'), title],
            [t('journal.column.date'), formatDate(date, format)],
            [t('priceSetting.priceTypes'), draft.listIds.map(listName).join(', ')],
            [t('priceSetting.column.products'), count],
          ]}
          notice={
            <PriceWarnings
              currency={currency}
              check={question.check}
              onGo={(row, listId) => goTo(sentRows(draft.rows)[row - 1]?.key, listId)}
              onRetry={() => {
                setQuestion(null)
                askPost(question.close)
              }}
            />
          }
          consequence="priceSetting.post.consequence"
          onConfirm={() => post(question.close)}
          onCancel={() => setQuestion(null)}
        />
      )}
      {question?.kind === 'unpost' && (
        <ConfirmDialog
          title={t('priceSetting.unpost.title')}
          details={[
            [t('priceSetting.document'), title],
            [t('journal.column.date'), formatDate(date, format)],
          ]}
          message={t('priceSetting.unpost.consequence')}
          confirmLabel={t('priceSetting.unpost')}
          cancelLabel={t('journal.confirm.cancel')}
          onConfirm={unpost}
          onCancel={() => setQuestion(null)}
        />
      )}
      {question?.kind === 'delete' && (
        <ConfirmDialog
          title={t('priceSetting.delete.title')}
          details={[
            [t('journal.column.date'), formatDate(date, format)],
            [t('journal.column.comment'), draft.comment],
          ]}
          message={t('priceSetting.delete.message')}
          confirmLabel={t('journal.confirm.yes')}
          cancelLabel={t('journal.confirm.no')}
          onConfirm={remove}
          onCancel={() => setQuestion(null)}
        />
      )}
      {question?.kind === 'leave' && (
        <LeaveDialog onLeave={onClose} onStay={() => setQuestion(null)} />
      )}
      {question?.kind === 'percent' && (
        <PercentDialog
          rows={draft.rows}
          current={values}
          listIds={draft.listIds}
          listName={listName}
          preferred={lists.find((list) => list.isDefault)?.id}
          onGo={goTo}
          onApply={(cells) => {
            setQuestion(null)
            edit((now) => ({ rows: applyPercent(now.rows, cells) }))
          }}
          onClose={() => setQuestion(null)}
        />
      )}
      {question?.kind === 'fill' && (
        <FillDialog
          kind={question.fill}
          listIds={draft.listIds}
          allLists={lists}
          listName={listName}
          date={date}
          onFill={fill}
          onClose={() => setQuestion(null)}
        />
      )}
      {question?.kind === 'list' && (
        <PriceListDialog
          first={lists.length === 0}
          hasDefault={lists.some((list) => list.isDefault)}
          onClose={() => setQuestion(null)}
          onSaved={listCreated}
        />
      )}
      {refused && (
        <ConfirmDialog
          title={t('priceSetting.unpost.refused')}
          list={
            <ul className="refusal-lines">
              {refused.lines.map((line) => (
                <li key={line.id}>
                  {line.go ? (
                    <button type="button" className="link-button" onClick={line.go}>
                      {line.text}
                    </button>
                  ) : (
                    line.text
                  )}
                </li>
              ))}
            </ul>
          }
          message={`${t(
            refused.code === 'catalog.price_setting.in_use'
              ? 'record.refusal.catalog.price_setting.in_use'
              : 'record.refusal.catalog.price_setting.price_changed_later',
          )} ${t(refused.todo)}`}
          cancelLabel={t('dialog.close')}
          onCancel={() => setRefused(null)}
        />
      )}
    </section>
  )
}
