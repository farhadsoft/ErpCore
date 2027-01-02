import { useEffect, useId, useRef, useState, type KeyboardEvent } from 'react'
import { useIntl } from 'react-intl'
import { unitName } from '../catalog/unitName'
import { useListPlacement } from '../documents/listPlacement'
import { useDisplayFormat } from '../i18n/displayFormat'
import { formatTrimmedQuantity } from '../i18n/format'
import { message } from '../i18n/locale'
import {
  holdsTooLittle,
  isAbove,
  named,
  offered,
  quantityOf,
  searchKey,
  typedSeries,
  type ProductSeries,
  type SeriesMode,
  type SeriesValue,
  type Taken,
} from './series'

type Option = {
  key: string
  text: string
  value: SeriesValue
  /** Holds less than the line asks for: dimmed, and still there to choose. */
  short?: boolean
  /** The other lines that name it. */
  lines?: number[]
}

/**
 * The series of one line, under its product: the series the warehouse has to offer and, where goods come in or are counted, a
 * new name. It opens on focus, as the list is short and the names are seldom known by heart.
 */
export function SeriesField({
  series,
  mode,
  warehouseId,
  unit,
  value,
  ariaLabel,
  disabled,
  note,
  invalid,
  noSeries,
  needed,
  taken = [],
  leftHidden,
  onChange,
}: {
  series: ProductSeries
  mode: SeriesMode
  warehouseId: string
  /** The product's unit code, said by name after a quantity. */
  unit?: string
  value: SeriesValue
  ariaLabel: string
  disabled?: boolean
  /** What is wrong with the choice, said under the field. */
  note?: string | null
  /** Marked wrong where the words are said elsewhere. */
  invalid?: boolean
  /** Offers the stock that has no series, as a count does while some is left. */
  noSeries?: boolean
  /** The line's quantity as typed, where goods go out: a series that holds less is dimmed. */
  needed?: string
  /** What the other lines of the document take of the series, where goods go out. */
  taken?: readonly Taken[]
  /** Where what is on hand now says nothing about the line: a document in the books, or goods of a state. */
  leftHidden?: boolean
  onChange: (value: SeriesValue) => void
}) {
  const intl = useIntl()
  const format = useDisplayFormat()
  const id = useId()
  const listId = `${id}-list`
  const noteId = `${id}-note`
  const [open, setOpen] = useState(false)
  const [active, setActive] = useState(-1)
  // Whether the box was typed in since the list opened: until then a chosen series' name in it is not a search.
  const [searching, setSearching] = useState(false)
  const list = useRef<HTMLUListElement>(null)

  /** The quantity with the product's unit by name. */
  const amountText = (quantity: string) => {
    const amount = formatTrimmedQuantity(quantity, format)
    return unit ? `${amount}\u00a0${unitName(intl, unit)}` : amount
  }
  const onLines = (seriesId: string) => taken.filter((one) => one.seriesId === seriesId).map((one) => one.line)
  const takenText = (lines: readonly number[]) =>
    lines.map((line) => intl.formatMessage(message('series.taken'), { line })).join(' ')

  const pool = offered(series, mode, warehouseId)
  const typed = value.id && !searching ? '' : searchKey(value.name)
  const options: Option[] = pool
    .filter((one) => searchKey(one.value).includes(typed))
    .map((one) => {
      // A count is blind (ERPCO-805): no quantity of the books is said where one is being typed.
      const quantity = mode === 'count' ? null : quantityOf(series, one.id, warehouseId)
      return {
        key: one.id,
        value: { id: one.id, name: one.value },
        short: mode === 'pick' && quantity !== null && needed !== undefined && holdsTooLittle(quantity, one.id, needed, taken),
        lines: onLines(one.id),
        text:
          quantity === null || !/[1-9]/.test(quantity)
            ? one.value
            : intl.formatMessage(message('series.inStock'), { series: one.value, quantity: amountText(quantity) }),
      }
    })
  if (noSeries && typed === '') {
    options.unshift({ key: 'none', value: { id: '', name: '', none: true }, text: intl.formatMessage(message('series.none')) })
  }
  const name = value.name.trim()
  if (mode !== 'pick' && name !== '' && !value.id && !named(series.list, name)) {
    options.push({ key: 'new', value: { id: '', name }, text: intl.formatMessage(message('series.new'), { series: name }) })
  }

  // What is said in place of the rows when the typed text matches none. A switched-off name has its own words under the field.
  const unmatched =
    typed !== '' && options.length === 0 && pool.length > 0 && !(mode === 'receive' && named(series.list, name)?.isActive === false)
  const none = unmatched
    ? intl.formatMessage(
        message(mode === 'pick' && series.stock && warehouseId ? 'series.notFoundInWarehouse' : 'select.notFound'),
        { typed: name, name },
      )
    : null
  // Without a warehouse no row says what is left, and that is said. A count says no quantity at all.
  const noWarehouse = mode !== 'count' && series.stock !== null && !warehouseId

  const shown = open && !disabled && (options.length > 0 || none !== null)
  // The one series left by what was typed: Enter and Tab take it (ERPCO-1139). A new name beside it is a second row. Nor is
  // it taken for another series that reads as what was typed and is not offered, unless it was named in full itself.
  const lone = typed !== '' && options.length === 1 && options[0].value.id ? options[0] : undefined
  const meantAnother =
    lone &&
    named(series.list, name)?.id !== lone.value.id &&
    series.list.some((one) => one.id !== lone.value.id && searchKey(one.value) === typed)
  const only = meantAnother ? undefined : lone
  // The chosen series is marked and in view until the arrows move off it.
  const chosenAt = options.findIndex((option) => option.key === (value.none ? 'none' : value.id))
  const marked = active >= 0 ? active : only ? 0 : chosenAt
  // A stored line knows its series by id only.
  const written = value.none
    ? intl.formatMessage(message('series.none'))
    : value.name || (series.list.find((one) => one.id === value.id)?.value ?? '')
  const nothing = open && !disabled && mode === 'pick' && pool.length === 0
  const highlighted = shown && options[marked] ? `${listId}-${options[marked].key}` : undefined

  // What is left of the chosen series stays in view, and which other lines name it.
  const left = value.id && mode !== 'count' && !leftHidden ? quantityOf(series, value.id, warehouseId) : null
  const leftSaid =
    left !== null && (mode === 'pick' || isAbove(left)) ? intl.formatMessage(message('series.left'), { quantity: amountText(left) }) : null
  const also = value.id ? takenText(onLines(value.id)) : ''

  useListPlacement(list, shown)

  useEffect(() => {
    if (highlighted) document.getElementById(highlighted)?.scrollIntoView?.({ block: 'nearest' })
  }, [highlighted])

  function choose(option: Option) {
    onChange(option.value)
    setOpen(false)
    setActive(-1)
  }

  /** Opens the list anew: the whole of it while a series is chosen. */
  function show() {
    if (open) return
    setSearching(false)
    setActive(-1)
    setOpen(true)
  }

  /** A name typed in another case is shown as the series has it. */
  function settle() {
    setOpen(false)
    setActive(-1)
    const match = value.id ? undefined : named(pool, value.name)
    const chosen = series.list.find((one) => one.id === value.id) ?? match
    if (value.name && chosen && (chosen.value !== value.name || chosen.id !== value.id)) onChange({ id: chosen.id, name: chosen.value })
  }

  function onKeyDown(event: KeyboardEvent<HTMLInputElement>) {
    if (event.key === 'ArrowDown' || event.key === 'ArrowUp') {
      event.preventDefault()
      if (!open) return show()
      const step = event.key === 'ArrowDown' ? 1 : -1
      setActive(Math.max(0, Math.min(options.length - 1, marked + step)))
    } else if (event.key === 'Enter' && shown && (options[active] ?? only)) {
      const taking = options[active] ?? only!
      // Ctrl+Enter posts the document: it is not claimed for a series that is already chosen.
      if ((event.ctrlKey || event.metaKey) && value.id && taking.value.id === value.id) return
      event.preventDefault()
      choose(taking)
    } else if (event.key === 'Tab' && shown && only && only.value.id !== value.id) {
      // Not claimed: the focus moves on as always.
      choose(only)
    } else if (event.key === 'Escape' && open) {
      event.preventDefault()
      if (shown) event.stopPropagation()
      setOpen(false)
    }
  }

  return (
    <div className="series-field" data-field="series">
      <span aria-hidden="true">{intl.formatMessage(message('series.label'))}</span>
      <div className="picker">
        <input
          type="text"
          role="combobox"
          aria-label={ariaLabel}
          aria-expanded={shown}
          aria-controls={shown ? listId : undefined}
          aria-activedescendant={highlighted}
          aria-invalid={note || invalid ? true : undefined}
          aria-describedby={note ? noteId : undefined}
          autoComplete="off"
          // The longest name the server takes.
          maxLength={100}
          disabled={disabled}
          placeholder={intl.formatMessage(message(mode === 'pick' ? 'series.choose' : 'series.chooseOrType'))}
          value={written}
          // "No series" is a choice, not a name to edit: typing replaces it.
          onFocus={(event) => {
            if (value.none) event.currentTarget.select()
            show()
          }}
          onClick={(event) => {
            if (value.none) event.currentTarget.select()
            show()
          }}
          onBlur={settle}
          onChange={(event) => {
            onChange(typedSeries(series, mode, warehouseId, event.target.value))
            setActive(-1)
            setSearching(true)
            setOpen(true)
          }}
          onKeyDown={onKeyDown}
        />
        {shown && (
          // The press on the list keeps the focus in the field, so the click still lands.
          <ul ref={list} id={listId} role="listbox" aria-label={ariaLabel} onMouseDown={(event) => event.preventDefault()}>
            {noWarehouse && (
              <li role="presentation" className="picker-none">
                {intl.formatMessage(message('series.chooseWarehouse'))}
              </li>
            )}
            {none && (
              <li role="presentation" className="picker-none">
                {none}
              </li>
            )}
            {options.map((option, index) => (
              <li
                key={option.key}
                id={`${listId}-${option.key}`}
                role="option"
                aria-selected={index === marked}
                data-short={option.short || undefined}
                onClick={(event) => {
                  event.preventDefault()
                  choose(option)
                }}
              >
                {option.text}
                {!!option.lines?.length && <small className="series-taken">{takenText(option.lines)}</small>}
              </li>
            ))}
          </ul>
        )}
        {nothing && (
          <span className="series-empty" role="status">
            {intl.formatMessage(message('series.noneInWarehouse'))}
          </span>
        )}
      </div>
      {(leftSaid || also) && (
        <small className="series-left">
          {leftSaid && <span>{leftSaid}</span>}
          {also && <span>{also}</span>}
        </small>
      )}
      {note && (
        <small className="field-note" id={noteId}>
          {note}
        </small>
      )}
    </div>
  )
}
