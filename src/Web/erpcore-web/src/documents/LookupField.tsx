import { useEffect, useId, useLayoutEffect, useRef, useState, type InputHTMLAttributes, type KeyboardEvent, type MouseEvent, type RefObject } from 'react'
import { useIntl } from 'react-intl'
import { SelectionDialog, type CreateForm, type Search, type SelectionRow } from '../components/SelectionDialog'
import { isSaveKey } from '../components/shellKeys'
import { usePhone } from '../components/usePhone'
import type { Group } from '../groups/api'
import { message } from '../i18n/locale'
import { foldCase, foldSearch, phraseMatch } from './foldSearch'
import { useListPlacement } from './listPlacement'
import { PriceCell, usePriceColumn, type PriceAt } from './priceColumn'
import {
  opensByArrow,
  StockCell,
  StockDetail,
  StockMore,
  StockNote,
  StockTick,
  useStockColumn,
  type StockChoice,
} from './stockColumn'

const SEARCH_DELAY = 250
const MAX_OPTIONS = 10
/** How far the text is looked for when the list's first rows cannot tell: the largest page the record list serves. */
const MATCH_LIMIT = 100

/**
 * The one entry the typed text means: the only one whose whole name or code it is. A part of a name is not taken even when the
 * search finds one entry: the entry that was meant may not be listed (GH #913). In a full page the name with the typed letters
 * may be one of those left out, so a name that only reads the same is not taken there.
 */
function onlyMatch(rows: SelectionRow[], typed: string): SelectionRow | undefined {
  const exact = wholeNames(rows, typed)
  return exact.length === 1 ? exact[0] : undefined
}

/** The entries the typed text is the whole name or code of, the letters as typed first: "Seki" means Seki, although "Şəki" reads the same. */
function wholeNames(rows: SelectionRow[], typed: string): SelectionRow[] {
  const asTyped = named(rows, typed, foldCase)
  return asTyped.length > 0 || rows.length >= MATCH_LIMIT ? asTyped : named(rows, typed, foldSearch)
}

/** The entries whose whole name or code is the typed text, as `fold` compares them. */
function named(rows: SelectionRow[], typed: string, fold: (text: string) => string): SelectionRow[] {
  const wanted = fold(typed)
  return rows.filter((row) => fold(row.label) === wanted || fold(row.cells[0] ?? '') === wanted)
}

/**
 * The row Enter takes while a name or code is being typed, highlighted so it is seen: the entry whose whole name or code was
 * typed, the upper one of two (GH #1462), else the one that holds several typed words as typed (ERPCO-1020), else the first one
 * (ERPCO-752). A free text stays as typed, and a list opened without typing highlights nothing.
 */
function preset(rows: SelectionRow[], typed: string, freeText?: boolean): number {
  if (freeText || typed === '' || rows.length === 0) return -1
  const meant = wholeNames(rows, typed)[0] ?? phraseMatch(rows, typed)
  return meant ? rows.indexOf(meant) : 0
}

/**
 * The rows of the list under the field. A full list may leave out the entry whose whole name or code was typed, or every entry with
 * the words as typed: it is looked for and put on top, so the highlighted row is always the one Enter takes (GH #1462).
 */
async function quickRows(search: Search, query: string, freeText?: boolean): Promise<SelectionRow[]> {
  const listed = (await search(query, MAX_OPTIONS)).slice(0, MAX_OPTIONS)
  const typed = query.trim()
  if (freeText || typed === '' || listed.length < MAX_OPTIONS || named(listed, typed, foldCase).length > 0) return listed
  const wider = await search(typed, MATCH_LIMIT).catch(() => listed)
  const meant = wholeNames(wider, typed)[0] ?? (phraseMatch(listed, typed) ? undefined : phraseMatch(wider, typed))
  if (!meant || listed.some((row) => row.id === meant.id)) return listed
  return [meant, ...listed.slice(0, MAX_OPTIONS - 1)]
}

/** What a form around the field needs on its input: the id its label points at, and how a refused value is announced. */
export type LookupInputProps = Pick<
  InputHTMLAttributes<HTMLInputElement>,
  'id' | 'placeholder' | 'title' | 'aria-invalid' | 'aria-describedby'
>

/**
 * A controlled reference field of a document: the parent holds the chosen id and its label. Typing offers quick matches in a list
 * over the page; the choose button or F4 opens the selection window. Typing again clears the choice, so a label on screen is always
 * the record whose id the parent holds. Text that was typed and not clicked is taken on Enter or on leaving the box when it is one
 * entry's whole name or code; otherwise the box is shown empty with a note under it, never filled with nothing chosen (GH #913).
 */
export function LookupField({
  ariaLabel,
  value,
  label,
  disabled,
  onChange,
  columns,
  quickHead,
  search,
  createForm,
  loadGroups,
  inputProps,
  onQueryChange,
  freeText,
  stock,
  price,
  coversPhone,
  titleName,
  onlyWindow,
  opener,
  offersNew,
}: {
  ariaLabel: string
  value: string
  label: string
  disabled?: boolean
  /**
   * `row` comes with a choice; clearing the field by typing gives none. `left` says the choice was made after the box was left,
   * so the form must not move the focus.
   */
  onChange: (id: string, label: string, row?: SelectionRow, left?: boolean) => void
  columns: string[]
  /** The headings of the list under the field; its rows are then drawn from their `quick` columns, not the label alone. */
  quickHead?: string[]
  search: Search
  createForm?: CreateForm
  /** The tree the selection window browses by; the quick list under the field searches everything. */
  loadGroups?: () => Promise<Group[]>
  inputProps?: LookupInputProps
  /** For a form that must not be saved while the box holds text that names no chosen record. */
  onQueryChange?: (query: string) => void
  /** The typed text is itself a value (a report's part of a name): it stays as typed, and nothing is chosen for the user. */
  freeText?: boolean
  /** The product of a document line: the tick that shows its stock. Needs `quickHead`. */
  stock?: StockChoice
  /** The product of a sale's line: the price the customer pays. Needs `quickHead`. */
  price?: PriceAt
  /** On a phone the list under the field has no room: a tap opens the selection window instead. */
  coversPhone?: boolean
  /** What the selection window's title calls the field, where its own name says which line it is on. */
  titleName?: string
  /** No field, only the selection window, opened by a button elsewhere. Called when it closes, with a choice or without. */
  onlyWindow?: () => void
  /** The field is one button that opens the selection window, such as "+ Add goods" under the lines. */
  opener?: { text: string; className: string }
  /** A typed name that finds nothing is answered in the list: "not found", and a line that opens the new-record form. */
  offersNew?: boolean
}) {
  const intl = useIntl()
  const phone = usePhone()
  const covers = phone && Boolean(coversPhone)
  const listId = useId()
  const [query, setQuery] = useState('')
  const [open, setOpen] = useState(false)
  const [found, setFound] = useState<{ query: string; rows: SelectionRow[] } | null>(null)
  const [active, setActive] = useState(-1)
  const [dialog, setDialog] = useState(false)
  // The window was asked for by the "create" line: it opens at the new-record form.
  const [adding, setAdding] = useState(false)
  const [focused, setFocused] = useState(false)
  // The typed text was tried and names no single entry.
  const [unchosen, setUnchosen] = useState(false)
  // A later keystroke or choice drops the answer still on its way.
  const attempt = useRef(0)
  const openingDialog = useRef(false)
  // Escape just dropped the typed text: the leaving it causes in the same key press has nothing to resolve.
  const dropped = useRef(false)
  // What is drawn over the page: the plain list, or the pop-up around it.
  const overlay = useRef<HTMLElement>(null)
  // The form's latest handler: an answer can arrive after the lines above it were removed.
  const change = useRef(onChange)
  useLayoutEffect(() => {
    change.current = onChange
  })
  useEffect(() => () => void (attempt.current = -1), [])

  useEffect(() => {
    if (!open) return
    let cancelled = false
    const timer = setTimeout(() => {
      quickRows(search, query, freeText).then(
        (rows) => {
          if (cancelled) return
          setFound({ query, rows })
          setActive(preset(rows, query.trim(), freeText))
        },
        () => undefined,
      )
    }, SEARCH_DELAY)
    return () => {
      cancelled = true
      clearTimeout(timer)
    }
  }, [open, query, search, freeText])

  const options = found?.query === query ? found.rows : []
  const typedName = query.trim()
  const offer = Boolean(offersNew && createForm) && !freeText && !value && typedName !== '' && found?.query === query && options.length === 0
  const shown = open && !disabled && (options.length > 0 || offer)
  const highlighted = !shown ? undefined : offer ? `${listId}-new` : options[active] ? `${listId}-${options[active].id}` : undefined
  const column = useStockColumn(quickHead ? stock : undefined, options, shown && !dialog)
  const prices = usePriceColumn(quickHead ? price : undefined, options, shown && !dialog)
  useListPlacement(overlay, shown)

  useEffect(() => {
    if (highlighted) document.getElementById(highlighted)?.scrollIntoView?.({ block: 'nearest' })
  }, [highlighted])

  function choose(row: SelectionRow, left = false) {
    attempt.current += 1
    openingDialog.current = false
    setUnchosen(false)
    change.current(row.id, row.label, row, left)
    setQuery('')
    onQueryChange?.('')
    setFound(null)
    setOpen(false)
    setDialog(false)
  }

  /** Takes the entry the typed text means, or says that there is none. */
  function resolve(left: boolean) {
    const typed = query.trim()
    if (freeText || value || disabled || typed === '') return
    const mine = ++attempt.current
    const settle = (rows: SelectionRow[]) => {
      if (attempt.current !== mine) return
      const row = onlyMatch(rows, typed)
      if (row) choose(row, left)
      else setUnchosen(true)
    }
    // A short list that already answers this text is the whole of it: decided now, so a click on "Post" sees the choice.
    if (found?.query === query && found.rows.length < MAX_OPTIONS) return settle(found.rows)
    search(typed, MATCH_LIMIT).then(settle, () => settle([]))
  }

  function openDialog(atNewRecord = false) {
    openingDialog.current = true
    attempt.current += 1
    setOpen(false)
    setAdding(atNewRecord)
    setDialog(true)
  }

  function onKeyDown(event: KeyboardEvent<HTMLInputElement>) {
    if (event.key === 'F4') {
      event.preventDefault()
      openDialog()
    } else if (event.key === 'ArrowDown' || event.key === 'ArrowUp') {
      event.preventDefault()
      if (!open) return setOpen(true)
      const step = event.key === 'ArrowDown' ? 1 : -1
      setActive((index) => Math.max(0, Math.min(options.length - 1, index + step)))
    } else if (event.key === 'Enter' && !event.ctrlKey && !event.metaKey && shown && offer) {
      event.preventDefault()
      openDialog(true)
    } else if (event.key === 'Enter' && shown && options[active]) {
      event.preventDefault()
      choose(options[active])
    } else if (
      column?.on &&
      shown &&
      options[active] &&
      column.opens(options[active]) &&
      opensByArrow(event.key, event.currentTarget)
    ) {
      event.preventDefault()
      column.toggle(options[active])
    } else if ((event.key === 'Enter' || isSaveKey(event.nativeEvent)) && !freeText && !value && query.trim() !== '') {
      // Enter, Ctrl+Enter and Ctrl+S must not send the form with nothing chosen: a claimed key is left alone by the shortcuts.
      event.preventDefault()
      resolve(false)
    } else if (event.key === 'Escape' && open) {
      event.preventDefault()
      // A list on screen takes this Escape for itself: the pop-up around the field stays.
      if (shown) event.stopPropagation()
      setOpen(false)
    } else if (event.key === 'Escape' && !freeText && !value && query !== '') {
      // With no list left, Escape gives up the typed text, and its "not chosen" note with it. The key goes on to the form.
      dropped.current = true
      attempt.current += 1
      setUnchosen(false)
      setQuery('')
      onQueryChange?.('')
    }
  }

  // The press on the list keeps focus in the field (Safari does not focus a clicked button), so the click still lands.
  const keepFocus = (event: MouseEvent) => event.preventDefault()

  const hint = (
    key: string,
    text:
      | 'select.hint.choose'
      | 'select.hint.all'
      | 'select.hint.close'
      | 'pickStock.byWarehouseHint'
      | 'pickStock.otherHint',
  ) => (
    <span>
      <kbd>{key}</kbd>
      {intl.formatMessage(message(text))}
    </span>
  )

  const list = (
    <ul
      id={listId}
      role="listbox"
      aria-label={ariaLabel}
      ref={quickHead ? undefined : (overlay as RefObject<HTMLUListElement>)}
      onMouseDown={keepFocus}
    >
      {offer && (
        <>
          <li role="presentation" className="picker-none">
            {intl.formatMessage(message('select.notFound'), { name: typedName })}
          </li>
          <li
            id={`${listId}-new`}
            role="option"
            aria-selected="true"
            onClick={(event) => {
              event.preventDefault()
              openDialog(true)
            }}
          >
            {intl.formatMessage(message('select.createNamed'), { name: typedName })}
          </li>
        </>
      )}
      {options.map((row, index) => (
        <li
          key={row.id}
          id={`${listId}-${row.id}`}
          role="option"
          aria-selected={index === active}
          onClick={(event) => {
            // Inside a <label>, the default action would click the field again.
            event.preventDefault()
            choose(row)
          }}
        >
          {row.quick ? row.quick.map((cell, at) => <span key={at}>{cell}</span>) : row.label}
          {!row.quick && row.note && <span className="selection-note">{row.note.text}</span>}
          {prices && (
            <span className="stock-cell price-cell">
              <PriceCell column={prices} row={row} />
            </span>
          )}
          {column?.on && (
            <>
              <span className="stock-cell">
                <StockCell column={column} row={row} />
              </span>
              <span className="stock-open">
                <StockMore column={column} row={row} />
              </span>
              {column.isOpen(row) && <StockDetail column={column} row={row} />}
            </>
          )}
        </li>
      ))}
    </ul>
  )

  if (onlyWindow) {
    return (
      <SelectionDialog
        title={intl.formatMessage(message('select.title'), { field: titleName ?? ariaLabel })}
        columns={columns}
        search={search}
        initialQuery=""
        createForm={createForm}
        loadGroups={loadGroups}
        onChoose={(row) => {
          onChange(row.id, row.label, row)
          onlyWindow()
        }}
        onClose={onlyWindow}
      />
    )
  }

  /* Outside `.picker`: React bubbles a portal's events to its ancestors, and the window's keys are its own. */
  const selection = dialog && !disabled && (
    <SelectionDialog
      title={intl.formatMessage(message('select.title'), { field: titleName ?? ariaLabel })}
      columns={columns}
      search={search}
      initialQuery={value ? '' : query}
      createForm={createForm}
      startCreating={adding}
      loadGroups={loadGroups}
      stock={stock}
      price={price}
      onChoose={(row) => choose(row)}
      onClose={() => setDialog(false)}
    />
  )
  if (opener) {
    return (
      <>
        <button type="button" className={opener.className} disabled={disabled} onClick={() => openDialog()}>
          {opener.text}
        </button>
        {selection}
      </>
    )
  }

  const missed = unchosen && !value && !disabled && query.trim() !== ''
  const noteId = `${listId}-unchosen`
  const describedBy = [inputProps?.['aria-describedby'], missed ? noteId : undefined].filter(Boolean).join(' ')

  return (
    <>
      <div
        className="picker"
        onBlur={(event) => {
          if (!event.currentTarget.contains(event.relatedTarget)) setOpen(false)
        }}
      >
        <div className="picker-row">
          <input
            {...inputProps}
            type="text"
            role="combobox"
            aria-label={ariaLabel}
            aria-expanded={shown}
            aria-controls={shown ? listId : undefined}
            aria-activedescendant={highlighted}
            autoComplete="off"
            disabled={disabled}
            aria-keyshortcuts={disabled ? undefined : 'F4'}
            aria-invalid={missed || inputProps?.['aria-invalid']}
            aria-describedby={describedBy || undefined}
            inputMode={covers ? 'none' : undefined}
            onClick={covers ? () => openDialog() : undefined}
            value={value ? label : missed && !focused ? '' : query}
            onFocus={() => {
              openingDialog.current = false
              dropped.current = false
              setFocused(true)
            }}
            onBlur={(event) => {
              setFocused(false)
              // Another application took the focus (the box keeps it), or the selection window did.
              if (document.activeElement === event.target || openingDialog.current || dropped.current) return
              resolve(true)
            }}
            onChange={(event) => {
              attempt.current += 1
              dropped.current = false
              setUnchosen(false)
              setQuery(event.target.value)
              onQueryChange?.(event.target.value)
              if (value) onChange('', '')
              setOpen(true)
            }}
            onKeyDown={onKeyDown}
          />
          {!disabled && (
            <button
              type="button"
              className="journal-button"
              aria-label={intl.formatMessage(message('select.open'), { field: ariaLabel })}
              title={intl.formatMessage(message('select.open'), { field: ariaLabel })}
              onMouseDown={keepFocus}
              onClick={() => openDialog()}
            >
              …
            </button>
          )}
        </div>
        {shown &&
          (quickHead ? (
            <div
              ref={overlay as RefObject<HTMLDivElement>}
              className={['picker-pop', prices && 'with-price', column?.on && 'with-stock'].filter(Boolean).join(' ')}
              onMouseDown={keepFocus}
            >
              <div className="picker-head" aria-hidden="true">
                {quickHead.map((head, at) => (
                  <span key={at}>{head}</span>
                ))}
                {prices && <span className="stock-cell">{prices.heading}</span>}
                {column?.on && <span className="stock-cell">{column.heading}</span>}
                {column?.on && <span className="stock-open">{column.moreHeading}</span>}
              </div>
              {list}
              {column && <StockNote column={column} />}
              <div className="picker-foot">
                {column && !column.always && <StockTick column={column} tabbable={false} />}
                <div className="selection-hints" aria-hidden="true">
                  {hint('Enter', 'select.hint.choose')}
                  {column?.on && hint('→', column.all ? 'pickStock.byWarehouseHint' : 'pickStock.otherHint')}
                  {hint('F4', 'select.hint.all')}
                  {hint('Esc', 'select.hint.close')}
                </div>
              </div>
            </div>
          ) : (
            list
          ))}
        {missed && (
          <span id={noteId} className="field-error" role="status">
            {intl.formatMessage(message('select.unchosen'), { text: query.trim() })}
          </span>
        )}
      </div>
      {selection}
    </>
  )
}
