import { useEffect, useId, useLayoutEffect, useRef, useState, type InputHTMLAttributes, type KeyboardEvent, type MouseEvent } from 'react'
import { useIntl } from 'react-intl'
import { SelectionDialog, type CreateForm, type Search, type SelectionRow } from '../components/SelectionDialog'
import { isSaveKey } from '../components/shellKeys'
import type { Group } from '../groups/api'
import { message } from '../i18n/locale'
import { foldSearch } from './foldSearch'

const SEARCH_DELAY = 250
const MAX_OPTIONS = 10
/** How far the text is looked for when the list's first rows cannot tell: the largest page the record list serves. */
const MATCH_LIMIT = 100

/**
 * The one entry the typed text means: the only one whose whole name or code it is. A part of a name is not taken even when the
 * search finds one entry: the entry that was meant may not be listed (GH #913).
 */
function onlyMatch(rows: SelectionRow[], typed: string): SelectionRow | undefined {
  const wanted = foldSearch(typed)
  const exact = rows.filter((row) => foldSearch(row.label) === wanted || foldSearch(row.cells[0] ?? '') === wanted)
  return exact.length === 1 ? exact[0] : undefined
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
}) {
  const intl = useIntl()
  const listId = useId()
  const [query, setQuery] = useState('')
  const [open, setOpen] = useState(false)
  const [found, setFound] = useState<{ query: string; rows: SelectionRow[] } | null>(null)
  const [active, setActive] = useState(-1)
  const [dialog, setDialog] = useState(false)
  const [focused, setFocused] = useState(false)
  // The typed text was tried and names no single entry.
  const [unchosen, setUnchosen] = useState(false)
  // A later keystroke or choice drops the answer still on its way.
  const attempt = useRef(0)
  const openingDialog = useRef(false)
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
      search(query, MAX_OPTIONS).then(
        (rows) => {
          if (cancelled) return
          setFound({ query, rows: rows.slice(0, MAX_OPTIONS) })
          setActive(-1)
        },
        () => undefined,
      )
    }, SEARCH_DELAY)
    return () => {
      cancelled = true
      clearTimeout(timer)
    }
  }, [open, query, search])

  const options = found?.query === query ? found.rows : []
  const shown = open && !disabled && options.length > 0
  const highlighted = shown && options[active] ? `${listId}-${options[active].id}` : undefined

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

  function openDialog() {
    openingDialog.current = true
    attempt.current += 1
    setOpen(false)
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
    } else if (event.key === 'Enter' && shown && options[active]) {
      event.preventDefault()
      choose(options[active])
    } else if ((event.key === 'Enter' || isSaveKey(event.nativeEvent)) && !freeText && !value && query.trim() !== '') {
      // Enter, Ctrl+Enter and Ctrl+S must not send the form with nothing chosen: a claimed key is left alone by the shortcuts.
      event.preventDefault()
      resolve(false)
    } else if (event.key === 'Escape' && open) {
      event.preventDefault()
      // A list on screen takes this Escape for itself: the pop-up around the field stays.
      if (shown) event.stopPropagation()
      setOpen(false)
    }
  }

  // The press on the list keeps focus in the field (Safari does not focus a clicked button), so the click still lands.
  const keepFocus = (event: MouseEvent) => event.preventDefault()

  const hint = (key: string, text: 'select.hint.choose' | 'select.hint.all' | 'select.hint.close') => (
    <span>
      <kbd>{key}</kbd>
      {intl.formatMessage(message(text))}
    </span>
  )

  const list = (
    <ul id={listId} role="listbox" aria-label={ariaLabel} onMouseDown={keepFocus}>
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
          {row.quick ? row.quick.map((cell, column) => <span key={column}>{cell}</span>) : row.label}
        </li>
      ))}
    </ul>
  )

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
            value={value ? label : missed && !focused ? '' : query}
            onFocus={() => {
              openingDialog.current = false
              setFocused(true)
            }}
            onBlur={(event) => {
              setFocused(false)
              // Another application took the focus (the box keeps it), or the selection window did.
              if (document.activeElement === event.target || openingDialog.current) return
              resolve(true)
            }}
            onChange={(event) => {
              attempt.current += 1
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
              onClick={openDialog}
            >
              …
            </button>
          )}
        </div>
        {shown &&
          (quickHead ? (
            <div className="picker-pop" onMouseDown={keepFocus}>
              <div className="picker-head" aria-hidden="true">
                {quickHead.map((head, column) => (
                  <span key={column}>{head}</span>
                ))}
              </div>
              {list}
              <div className="selection-hints picker-foot" aria-hidden="true">
                {hint('Enter', 'select.hint.choose')}
                {hint('F4', 'select.hint.all')}
                {hint('Esc', 'select.hint.close')}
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
      {/* Outside `.picker`: React bubbles a portal's events to its ancestors, and the window's keys are its own. */}
      {dialog && !disabled && (
        <SelectionDialog
          title={intl.formatMessage(message('select.title'), { field: ariaLabel })}
          columns={columns}
          search={search}
          initialQuery={value ? '' : query}
          createForm={createForm}
          loadGroups={loadGroups}
          onChoose={(row) => choose(row)}
          onClose={() => setDialog(false)}
        />
      )}
    </>
  )
}
