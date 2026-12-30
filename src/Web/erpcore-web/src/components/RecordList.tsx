import { useEffect, useState, type ReactNode } from 'react'
import { useIntl } from 'react-intl'
import { useAuth } from '../auth/AuthProvider'
import { useProductListColumns } from '../catalog/productListColumns'
import { useDisplayFormat } from '../i18n/displayFormat'
import { formatMoney } from '../i18n/format'
import { message } from '../i18n/locale'
import { FilterRow } from '../journal/JournalFilters'
import { Pager } from '../journal/Pager'
import { onRowKey } from '../journal/rowKeys'
import { StateIcon } from '../journal/StatusMark'
import { listRecords, type ListQuery } from '../metadata/api'
import { activeFields, pick } from '../metadata/fields'
import { canPrev, current, first, next, prev, type Paging } from '../metadata/paging'
import { loadReferenceLabels } from '../metadata/references'
import type { EntityDefinition, FieldDefinition, Money, RecordPage, RecordView } from '../metadata/types'
import { useRecordRefusal } from '../metadata/useRecordRefusal'
import { EmptyState } from './states'
import { useWindowState } from './windowContext'

const PAGE_SIZE = 25
const SEARCH_DELAY_MS = 300
/** Field types whose column is right-aligned. */
const NUMERIC = new Set<FieldDefinition['type']>(['money', 'number'])

/** `field` empty means every filterable text field. */
type Search = { field: string; text: string }

type SearchFilter = Pick<ListQuery, 'q' | 'where'>

function filterOf({ field, text }: Search, group: string | null | undefined): SearchFilter {
  const within = group ? [{ field: 'group', op: 'eq', value: group }] : []
  const where = text && field ? [{ field, op: 'contains', value: text }, ...within] : within
  return { ...(text && !field ? { q: text } : {}), ...(where.length > 0 ? { where } : {}) }
}

/** The fields' cells with the extra ones put in at `at`. */
function withExtra(fields: FieldDefinition[], at: number, draw: (field: FieldDefinition, index: number) => ReactNode, extra: ReactNode[]) {
  const drawn = fields.map(draw)
  return [...drawn.slice(0, at), ...extra, ...drawn.slice(at)]
}

/** One page of records as a table: the definition's fields in force, a sortable header, and keyset buttons for the neighbours. */
export function RecordList({
  definition,
  heading,
  onOpen,
  toolbar,
  selectedId,
  onSelect,
  refreshKey = 0,
  showMarked = true,
  group,
  locale,
  aside,
  onCreate,
  focusSearch = false,
}: {
  definition: EntityDefinition
  /** The menu's name for the list; the entity's own label (one record's name) otherwise. */
  heading?: string
  onOpen: (id: string) => void
  /**
   * The journal's button row; it replaces the old New button. It gets the list's sort and search, which the export keeps.
   */
  toolbar: (sort: string | null, filter: SearchFilter) => ReactNode
  selectedId: string | null
  /** `name` is how the record is named: its first two fields. */
  onSelect: (id: string | null, marked?: boolean, name?: string) => void
  /** Changes when a record was written elsewhere, so the page is read again. */
  refreshKey?: number
  /** A record marked for deletion is struck through; hiding it is the user's choice. An inactive record is not marked. */
  showMarked?: boolean
  /** The group the list is browsed in, with its subgroups; it combines with the search. None shows everything. */
  group?: string | null
  locale: string
  /** The panel beside the table, under the toolbar: the group tree. */
  aside?: ReactNode
  /** What the empty list offers as its next step: the same action as the journal's Create button. */
  onCreate?: () => void
  /** The list opens with the cursor in its search box. */
  focusSearch?: boolean
}) {
  const intl = useIntl()
  const { user } = useAuth()
  const format = useDisplayFormat()
  const { visit } = useWindowState()
  const [paging, setPaging] = useState<Paging>(first)
  const [sort, setSort] = useState<string | null>(null)
  // `offset` is how many rows come before this page: every page before it was full.
  const [page, setPage] = useState<(RecordPage & { offset: number }) | null>(null)
  const [labels, setLabels] = useState<Record<string, Record<string, string>>>({})
  const [error, setError] = useState<{ cause: unknown } | null>(null)
  const refusal = useRecordRefusal()

  const fields = activeFields(definition)
  const searchable = fields.filter((field) => field.filterable === true && (field.type === 'string' || field.type === 'text'))
  // What the box says, and what the list and its export are filtered by: the box, once the typing has paused.
  const [typed, setTyped] = useState<Search>({ field: '', text: '' })
  const [search, setSearch] = useState<Search>({ field: '', text: '' })

  // A cursor belongs to the rows it was read from: another group starts at the first page.
  const [pagedGroup, setPagedGroup] = useState(group)
  if (pagedGroup !== group) {
    setPagedGroup(group)
    setPaging(first())
  }

  useEffect(() => {
    const wanted = { field: typed.field, text: typed.text.trim() }
    if (wanted.text === search.text && (wanted.text === '' || wanted.field === search.field)) return
    const timer = setTimeout(() => {
      setPaging(first())
      setSearch(wanted)
    }, SEARCH_DELAY_MS)
    return () => clearTimeout(timer)
  }, [typed, search])

  function edit(value: Search) {
    // A row the search may drop must not stay the target of the buttons.
    onSelect(null)
    setTyped(value)
  }

  useEffect(() => {
    const controller = new AbortController()

    listRecords(definition.name, {
      ...filterOf(search, group),
      sort: sort ?? undefined,
      cursor: current(paging),
      limit: PAGE_SIZE,
      signal: controller.signal,
    })
      .then(async (loaded) => {
        if (controller.signal.aborted) return
        setError(null)
        setPage({ ...loaded, offset: (paging.cursors.length - 1) * PAGE_SIZE })
        // One request per referenced entity for the whole page, after the rows are on screen.
        const found = await loadReferenceLabels(user?.tenantId ?? '', definition, loaded.items)
        if (!controller.signal.aborted) setLabels(found)
      })
      .catch((cause: unknown) => {
        if (controller.signal.aborted) return
        setError({ cause })
      })

    return () => controller.abort()
  }, [definition, paging, sort, search, group, user?.tenantId, refreshKey, visit])

  function toggle(field: FieldDefinition) {
    if (field.sortable !== true) return
    onSelect(null)
    setPaging(first())
    setSort(sort === field.name ? `-${field.name}` : field.name)
  }

  function cell(field: FieldDefinition, record: RecordView): string {
    const value = record.data[field.name]
    if (value === undefined || value === null || value === '') return ''

    switch (field.type) {
      case 'money': {
        // The company's money format, as on every other screen; the wire value is unchanged.
        const money = value as Partial<Money>
        return money.amount === undefined || money.amount === '' ? '' : formatMoney(money.amount, money.currency ?? '', format)
      }
      case 'boolean':
        return value === true ? '✓' : ''
      case 'enum':
        return pick(
          field.options?.find((option) => option.value === value)?.label ?? { en: String(value) },
          locale,
        )
      case 'reference':
        return (field.reference && labels[field.reference]?.[String(value)]) || '—'
      default:
        return String(value)
    }
  }

  const items = (page?.items ?? []).filter((record) => showMarked || record.markedForDeletion !== true)
  // With marked rows hidden the pages before hold an unknown number of shown rows, so only this page is counted.
  const hiding = page !== null && items.length !== page.items.length
  const seen = (showMarked ? (page?.offset ?? 0) : 0) + items.length
  const count = intl.formatMessage(message('journal.count.records'), { n: `${seen}${page?.nextCursor ? '+' : ''}` })
  // A product is listed with what it costs a customer and how much of it is there (ERPCO-808), before "Active".
  const extra = useProductListColumns(definition.name === 'product' ? items : undefined)
  const extraAt = fields.findIndex((field) => field.name === 'isActive')
  const insertAt = extraAt < 0 ? fields.length : extraAt
  const numeric = (field: FieldDefinition) => (NUMERIC.has(field.type) ? 'amount' : undefined)
  const nameOf = (record: RecordView) =>
    fields
      .slice(0, 2)
      .map((field) => cell(field, record))
      .filter(Boolean)
      .join(' · ')
  const hasNext = page !== null && page.nextCursor !== null

  // A row can be clicked while a searched page is on its way: the buttons never act on a row that is no longer listed.
  const unlisted = selectedId !== null && page !== null && !items.some((record) => record.id === selectedId)
  useEffect(() => {
    if (unlisted) onSelect(null)
  }, [unlisted, onSelect])
  // The list read again (after a card's save) may give the selected row a new name or mark: the buttons must say the new one.
  const picked = items.find((record) => record.id === selectedId)
  const pickedId = picked?.id
  const pickedMarked = picked?.markedForDeletion === true
  const pickedName = picked ? nameOf(picked) : ''
  useEffect(() => {
    if (pickedId !== undefined) onSelect(pickedId, pickedMarked, pickedName)
  }, [pickedId, pickedMarked, pickedName, onSelect])

  return (
    <section className="records journal catalog">
      <div className="journal-heading">
        <h2>{heading ?? pick(definition.label, locale)}</h2>
      </div>
      {toolbar(sort, filterOf(search, group))}
      <div className={aside ? 'grouped' : undefined}>
        {aside}
        <div className="catalog-list">
          <FilterRow count={page === null ? undefined : count}>
            {searchable.length > 0 && (
              <div className="journal-search" role="search">
                <select
                  aria-label={intl.formatMessage(message('records.search.field'))}
                  value={typed.field}
                  onChange={(event) => edit({ ...typed, field: event.target.value })}
                >
                  <option value="">{intl.formatMessage(message('records.search.all'))}</option>
                  {searchable.map((field) => (
                    <option key={field.name} value={field.name}>
                      {pick(field.label, locale)}
                    </option>
                  ))}
                </select>
                <input
                  type="search"
                  autoFocus={focusSearch}
                  data-list-keys={focusSearch || undefined}
                  maxLength={200}
                  aria-label={intl.formatMessage(message('records.search.text'))}
                  placeholder={intl.formatMessage(message('records.search.text'))}
                  value={typed.text}
                  onChange={(event) => edit({ ...typed, text: event.target.value })}
                />
              </div>
            )}
          </FilterRow>
          {error && (
            <p role="alert" className="error">
              {refusal.text(error.cause)}
            </p>
          )}
          {extra.note && <p className="muted list-note">{extra.note}</p>}
          <table className="journal-table" data-cards>
            <thead>
              <tr>
                {withExtra(fields, insertAt, (field) => (
                  <th
                    key={field.name}
                    className={numeric(field)}
                    aria-sort={sort === field.name ? 'ascending' : sort === `-${field.name}` ? 'descending' : 'none'}
                  >
                    {field.sortable === true ? (
                      <button type="button" className="sort" onClick={() => toggle(field)}>
                        {pick(field.label, locale)}
                        {sort === field.name && ' ▲'}
                        {sort === `-${field.name}` && ' ▼'}
                      </button>
                    ) : (
                      pick(field.label, locale)
                    )}
                  </th>
                ), extra.columns.map((column) => (
                  <th key={column.key} className="amount">
                    {column.head}
                  </th>
                )))}
              </tr>
            </thead>
            <tbody>
              {items.map((record) => {
                const marked = record.markedForDeletion === true
                return (
                  <tr
                    key={record.id}
                    tabIndex={0}
                    aria-current={record.id === selectedId ? 'true' : undefined}
                    className={[record.id === selectedId ? 'selected' : '', marked ? 'marked' : ''].join(' ').trim() || undefined}
                    // The focused row is the current one: a key never acts on a row other than the one it is pressed on.
                    onFocus={(event) => event.target === event.currentTarget && onSelect(record.id, marked, nameOf(record))}
                    onClick={() => onSelect(record.id, marked, nameOf(record))}
                    onDoubleClick={() => onOpen(record.id)}
                    onKeyDown={(event) =>
                      onRowKey(event, () => onOpen(record.id), () => onSelect(record.id, marked, nameOf(record)))
                    }
                  >
                    {withExtra(fields, insertAt, (field, index) => {
                      const shown = cell(field, record)
                      return (
                        // On a phone the row is a card: the first field is its title, a figure sits beside it, an empty one is left out.
                        <td
                          key={field.name}
                          className={numeric(field)}
                          data-card={index === 0 ? 'title' : numeric(field) ? 'amount' : undefined}
                          data-label={pick(field.label, locale)}
                          data-empty={(shown === '' && !(index === 0 && marked)) || undefined}
                        >
                          {index === 0 && marked && <StateIcon state="marked" />}
                          {shown}
                          {index === 0 && marked && (
                            <span className="tag">{intl.formatMessage(message('journal.marked'))}</span>
                          )}
                        </td>
                      )
                    }, extra.columns.map((column) => (
                      <td key={column.key} className={column.className} data-card={column.key} data-label={column.head}>
                        {column.cell(record)}
                      </td>
                    )))}
                  </tr>
                )
              })}
              {page !== null && items.length === 0 && (
                <tr>
                  <td colSpan={fields.length + extra.columns.length}>
                    {search.text ? (
                      intl.formatMessage(message('records.search.none'))
                    ) : (
                      <EmptyState
                        title={intl.formatMessage(message('records.empty'))}
                        hint={onCreate ? intl.formatMessage(message('records.empty.hint')) : undefined}
                      >
                        {onCreate && (
                          <button type="button" className="journal-button primary state-create" onClick={onCreate}>
                            {intl.formatMessage(message('state.empty.create'))}
                          </button>
                        )}
                      </EmptyState>
                    )}
                  </td>
                </tr>
              )}
            </tbody>
          </table>
          <div className="journal-foot">
            <Pager
              range={page && !hiding && items.length > 0 ? `${page.offset + 1}–${page.offset + items.length}` : undefined}
              hasPrev={canPrev(paging)}
              hasNext={hasNext}
              onPrev={() => {
                onSelect(null)
                setPaging(prev(paging))
              }}
              onNext={() => {
                if (!page) return
                onSelect(null)
                setPaging(next(paging, page.nextCursor))
              }}
            />
          </div>
        </div>
      </div>
    </section>
  )
}
