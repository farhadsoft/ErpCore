import { useRef, type ReactNode } from 'react'
import { useIntl } from 'react-intl'
import { ForbiddenError } from '../auth/apiFetch'
import { EmptyState, LoadError, NoPermission, Skeleton } from '../components/states'
import { message, type MessageKey } from '../i18n/locale'
import { FilterRow } from './JournalFilters'
import { JournalToolbar, type JournalActions } from './JournalToolbar'
import { OffLines } from '../components/OffToolbar'
import { usePhone } from '../components/usePhone'
import { Pager, type PagerProps } from './Pager'
import { PhoneFilterRow } from './PhoneFilterRow'
import { onRowKey } from './rowKeys'
import { StatusLegend, StatusMark, type RowState } from './StatusMark'

export type JournalColumn<Row> = {
  label: MessageKey
  /** Right-aligned, for amounts and quantities. */
  numeric?: boolean
  className?: string
  cell: (row: Row) => ReactNode
  /** The cell is its own control, so the journal does not wrap the first column in the button that opens the row. */
  own?: boolean
  /** The column's line in "Səhifə üzrə cəmi". */
  total?: (rows: ReadonlyArray<Row>) => ReactNode
  /** On a phone a row is a card: `title` is its first line and `aside` sits at that line's end. The first column is the
   * title unless one says it is. `line` is a line of its own, without the column's name.
   * `skip` leaves a column off the card: what it says is on the card already. */
  card?: 'title' | 'aside' | 'line' | 'skip'
}

/** What a journal with no rows says: with nothing filtered, with a filter on, and a line under the first. */
export type JournalEmpty = { none: MessageKey; filtered: MessageKey; hint?: MessageKey }

/** One line under the table that adds up the whole chosen period; its value stands in the first amount column. */
export type PeriodTotal = { key: string; label: ReactNode; value: ReactNode }

type Props<Row> = {
  title: MessageKey
  /** How the filter row counts the rows, with `{n}`. */
  count: MessageKey
  /** The rows known to exist, as `seenCount` words them. */
  seen: string
  actions: JournalActions
  /** How the toolbar names the selected row. */
  selected?: string | null
  /** The filters the list's endpoint takes. */
  filters?: ReactNode
  exports?: ReactNode
  /** The column chooser, on a journal whose columns can be hidden. */
  chooser?: ReactNode
  columns: ReadonlyArray<JournalColumn<Row>>
  rows: ReadonlyArray<Row>
  rowKey: (row: Row) => string
  /** A document's state, when the list has states: the first column, and the legend under the table. */
  state?: {
    of: (row: Row) => RowState
    legend: readonly RowState[]
    /** The user hid the state's text. */
    iconOnly?: boolean
  }
  /** Rows can be selected (for the toolbar) and opened; without it the journal only reads. */
  /**
   * `onDrop` leaves no row chosen: on a phone a second tap on the chosen card does it (ERPCO-927). With `tapOpens` a tap on a
   * phone's card opens the row and keeps it chosen instead (ERPCO-1024).
   */
  selection?: { key: string | null; onSelect: (row: Row) => void; onDrop: () => void; onOpen: (row: Row) => void; tapOpens?: boolean }
  /** A question or a note between the filters and the table. */
  notice?: ReactNode
  /** The note stands above the filters: a total that the search only narrows the rows under. */
  noticeFirst?: boolean
  /** Why this list lacks a button one might look for, said under its toolbar (GH #820). */
  why?: MessageKey
  /** Why the last toolbar action failed. */
  actionError?: string | null
  /** A record marked inactive is greyed. */
  inactive?: (row: Row) => boolean
  loading: boolean
  error: string | null
  /** What `error` was made from: it picks the no-permission state and names the code. */
  cause?: unknown
  onRetry: () => void
  pager?: PagerProps
  /** A period or a filter is set, so the filter row offers to clear it and an empty table says so. */
  filtered?: boolean
  onClear?: () => void
  /** What an empty table says, where the journal has better words than the general ones. */
  empty?: JournalEmpty
  /** A line under the table. */
  hint?: MessageKey
  /** The list is added up over its whole period, by the server: these lines take the page total's place. */
  periodTotals?: ReadonlyArray<PeriodTotal>
  /** The list is one tab of a screen that draws its own section and heading. */
  embedded?: boolean
}

/**
 * The one list pattern of every journal: toolbar, filters, a dense table with its page totals, the legend and pager
 * under it, and the loading, empty and failed states. A journal with a form passes `selection`; without it nothing here opens or
 * changes a row.
 */
export function JournalView<Row>({
  title,
  count,
  seen,
  actions,
  selected,
  filters,
  exports,
  chooser,
  columns,
  rows,
  rowKey,
  state,
  selection,
  notice,
  why,
  actionError,
  inactive,
  loading,
  error,
  cause,
  onRetry,
  pager,
  filtered = false,
  onClear,
  empty = { none: 'journal.empty.rows', filtered: 'journal.empty.rowsFiltered' },
  hint,
  embedded = false,
  noticeFirst = false,
  periodTotals,
}: Props<Row>) {
  const intl = useIntl()
  const phone = usePhone()
  const totals = columns.some((column) => column.total)
  const amountAt = columns.findIndex((column) => column.numeric)
  const titled = columns.some((column) => column.card === 'title')
  const missing = intl.formatMessage(message('sales.missing'))
  const cardPart = (column: JournalColumn<Row>, index: number) =>
    column.card ?? (column.numeric ? 'amount' : index === 0 && !titled ? 'title' : undefined)

  const Frame = embedded ? 'div' : 'section'
  // A tap focuses the row, which chooses it, before the click: what was chosen is read when the finger goes down.
  const tappedChosen = useRef(false)
  const tapOpens = phone && selection?.tapOpens === true
  const chosen = selection?.key != null && rows.some((row) => rowKey(row) === selection.key)
  const counted = error || loading ? undefined : intl.formatMessage(message(count), { n: seen })
  const clear = filtered ? onClear : undefined
  const importFile = phone && actions.importFile?.kind === 'live' ? actions.importFile : undefined

  return (
    <Frame className={embedded ? 'journal-panel' : 'records journal'} aria-busy={loading}>
      {!embedded && (
        <div className="journal-heading">
          <h2>{intl.formatMessage(message(title))}</h2>
        </div>
      )}
      <JournalToolbar actions={actions} selected={selected} chosen={chosen} columns={chooser} exports={exports} />
      {why && <OffLines lines={[intl.formatMessage(message(why))]} />}
      {noticeFirst && notice}
      {phone ? (
        <PhoneFilterRow
          count={counted}
          onClear={clear}
          files={
            (exports || chooser) && (
              <>
                {exports}
                {chooser}
              </>
            )
          }
          action={
            importFile && (
              <button type="button" className="journal-button phone-filters-action" disabled={importFile.busy} onClick={importFile.onClick}>
                {intl.formatMessage(message(importFile.label ?? 'openingFile.button'))}
              </button>
            )
          }
        >
          {filters}
        </PhoneFilterRow>
      ) : (
        <FilterRow count={counted} onClear={clear}>
          {filters}
        </FilterRow>
      )}
      {!noticeFirst && notice}
      {error &&
        (cause instanceof ForbiddenError ? (
          <NoPermission text={error} onRetry={onRetry} />
        ) : (
          <LoadError text={error} cause={cause} onRetry={onRetry} />
        ))}
      {actionError && (
        <p role="alert" className="error">
          {actionError}
        </p>
      )}
      {rows.length > 0 && (
        <table className="journal-table" data-cards>
          <thead>
            <tr>
              {state && <th className="state-cell">{intl.formatMessage(message('journal.column.status'))}</th>}
              {columns.map((column) => (
                <th key={column.label} className={column.numeric ? 'amount' : undefined}>
                  {intl.formatMessage(message(column.label))}
                </th>
              ))}
            </tr>
          </thead>
          <tbody>
            {rows.map((row) => {
              const isSelected = selection?.key === rowKey(row)
              const classes = [
                inactive?.(row) ? 'inactive' : '',
                state?.of(row) === 'marked' ? 'marked' : '',
                isSelected ? 'selected' : '',
              ]
              return (
                <tr
                  key={rowKey(row)}
                  className={classes.filter(Boolean).join(' ') || undefined}
                  {...(selection && {
                    tabIndex: 0,
                    'aria-current': isSelected ? ('true' as const) : undefined,
                    // The focused row is the current one: a key never acts on a row other than the one it is pressed on.
                    onFocus: (event) => event.target === event.currentTarget && selection.onSelect(row),
                    onPointerDown: () => {
                      tappedChosen.current = isSelected
                    },
                    onClick: (event) => {
                      // The second tap on the chosen card drops the choice; a control on the card does its own work.
                      const onCard = !(event.target as Element).closest('button, a, input, select, label')
                      const again = phone && tappedChosen.current && onCard
                      tappedChosen.current = false
                      if (tapOpens && onCard) {
                        selection.onSelect(row)
                        selection.onOpen(row)
                      } else if (again) selection.onDrop()
                      else selection.onSelect(row)
                    },
                    // Where a tap opens, the two taps of a double tap have opened already.
                    onDoubleClick: () => !tapOpens && selection.onOpen(row),
                    onKeyDown: (event) => onRowKey(event, () => selection.onOpen(row), () => selection.onSelect(row)),
                  })}
                >
                  {state && (
                    <td className="state-cell">
                      <StatusMark state={state.of(row)} iconOnly={state.iconOnly} />
                    </td>
                  )}
                  {columns.map((column, index) => {
                    const content = column.cell(row)
                    return (
                      <td
                        key={column.label}
                        className={column.numeric ? 'amount' : column.className}
                        data-card={cardPart(column, index)}
                        data-label={intl.formatMessage(message(column.label))}
                        data-empty={content === missing || undefined}
                      >
                        {selection && index === 0 && !column.own ? (
                          <button
                            type="button"
                            className="journal-number plain"
                            onClick={(event) => {
                              event.stopPropagation()
                              selection.onSelect(row)
                              selection.onOpen(row)
                            }}
                          >
                            {content}
                          </button>
                        ) : (
                          content
                        )}
                      </td>
                    )
                  })}
                </tr>
              )
            })}
          </tbody>
          {periodTotals && periodTotals.length > 0 && (
            <tfoot>
              {periodTotals.map((line) => (
                <tr key={line.key}>
                  {state && <td />}
                  <th scope="row" colSpan={amountAt}>
                    {line.label}
                  </th>
                  <td className="amount">{line.value}</td>
                  {columns.length > amountAt + 1 && <td colSpan={columns.length - amountAt - 1} />}
                </tr>
              ))}
            </tfoot>
          )}
          {!periodTotals && totals && (
            <tfoot>
              <tr>
                {state && <td />}
                {columns.map((column, index) =>
                  index === 0 ? (
                    <th key={column.label} scope="row">
                      {intl.formatMessage(message('journal.total.page'))}
                    </th>
                  ) : (
                    <td key={column.label} className={column.numeric ? 'amount' : undefined}>
                      {column.total?.(rows)}
                    </td>
                  ),
                )}
              </tr>
            </tfoot>
          )}
        </table>
      )}
      {loading && <Skeleton />}
      {!loading && !error && rows.length === 0 && (
        <EmptyState
          title={intl.formatMessage(message(filtered ? empty.filtered : empty.none))}
          hint={!filtered && empty.hint ? intl.formatMessage(message(empty.hint)) : undefined}
        >
          {filtered && onClear ? (
            <button type="button" className="journal-button" onClick={onClear}>
              {intl.formatMessage(message('journal.empty.clear'))}
            </button>
          ) : !filtered && actions.create?.kind === 'live' ? (
            <button type="button" className="journal-button primary state-create" disabled={actions.create.busy} onClick={actions.create.onClick}>
              {intl.formatMessage(message('state.empty.create'))}
              <kbd aria-hidden="true">Ins</kbd>
            </button>
          ) : null}
        </EmptyState>
      )}
      {(state || pager) && (rows.length > 0 || pager) && (
        <div className="journal-foot">
          {state && <StatusLegend states={state.legend} />}
          {pager && <Pager {...pager} />}
        </div>
      )}
      {hint && (
        <p className="muted journal-hint">
          {intl.formatMessage(message(phone && hint === 'journal.hint.open' ? (tapOpens ? 'journal.hint.tapRow' : 'journal.hint.tap') : hint))}
        </p>
      )}
    </Frame>
  )
}
