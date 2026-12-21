import { useEffect, useId, useState, type InputHTMLAttributes, type KeyboardEvent } from 'react'
import { useIntl } from 'react-intl'
import { SelectionDialog, type CreateForm, type Search, type SelectionRow } from '../components/SelectionDialog'
import type { Group } from '../groups/api'
import { message } from '../i18n/locale'

const SEARCH_DELAY = 250
const MAX_OPTIONS = 10

/** What a form around the field needs on its input: the id its label points at, and how a refused value is announced. */
export type LookupInputProps = Pick<
  InputHTMLAttributes<HTMLInputElement>,
  'id' | 'placeholder' | 'title' | 'aria-invalid' | 'aria-describedby'
>

/**
 * A controlled reference field of a document: the parent holds the chosen id and its label. Typing offers quick matches in a list
 * over the page; the choose button or F4 opens the selection window. Typing again clears the choice, so a label on screen is always
 * the record whose id the parent holds.
 */
export function LookupField({
  ariaLabel,
  value,
  label,
  disabled,
  onChange,
  columns,
  search,
  createForm,
  loadGroups,
  inputProps,
  onQueryChange,
}: {
  ariaLabel: string
  value: string
  label: string
  disabled?: boolean
  onChange: (id: string, label: string) => void
  columns: string[]
  search: Search
  createForm?: CreateForm
  /** The tree the selection window browses by; the quick list under the field searches everything. */
  loadGroups?: () => Promise<Group[]>
  inputProps?: LookupInputProps
  /** For a form that must not be saved while the box holds text that names no chosen record. */
  onQueryChange?: (query: string) => void
}) {
  const intl = useIntl()
  const listId = useId()
  const [query, setQuery] = useState('')
  const [open, setOpen] = useState(false)
  const [found, setFound] = useState<{ query: string; rows: SelectionRow[] } | null>(null)
  const [active, setActive] = useState(-1)
  const [dialog, setDialog] = useState(false)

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

  function choose(row: SelectionRow) {
    onChange(row.id, row.label)
    setQuery('')
    onQueryChange?.('')
    setFound(null)
    setOpen(false)
    setDialog(false)
  }

  function openDialog() {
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
    } else if (event.key === 'Escape' && open) {
      event.preventDefault()
      // A list on screen takes this Escape for itself: the pop-up around the field stays.
      if (shown) event.stopPropagation()
      setOpen(false)
    }
  }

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
            value={value ? label : query}
            onChange={(event) => {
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
              onClick={openDialog}
            >
              …
            </button>
          )}
        </div>
        {/* The press on the list keeps focus in the field (Safari does not focus a clicked button), so the click still lands. */}
        {shown && (
          <ul id={listId} role="listbox" aria-label={ariaLabel} onMouseDown={(event) => event.preventDefault()}>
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
                {row.label}
              </li>
            ))}
          </ul>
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
          onChoose={choose}
          onClose={() => setDialog(false)}
        />
      )}
    </>
  )
}
