import { useEffect, useId, useState, type KeyboardEvent } from 'react'
import { useIntl } from 'react-intl'
import { unitName } from '../catalog/unitName'
import { useDisplayFormat } from '../i18n/displayFormat'
import { formatTrimmedQuantity } from '../i18n/format'
import { message } from '../i18n/locale'
import { named, offered, quantityOf, seriesKey, typedSeries, type ProductSeries, type SeriesMode, type SeriesValue } from './series'

type Option = { key: string; text: string; value: SeriesValue }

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
  onChange: (value: SeriesValue) => void
}) {
  const intl = useIntl()
  const format = useDisplayFormat()
  const id = useId()
  const listId = `${id}-list`
  const noteId = `${id}-note`
  const [open, setOpen] = useState(false)
  const [active, setActive] = useState(-1)

  const pool = offered(series, mode, warehouseId)
  // The whole list while a series is chosen: its name in the box is not a search.
  const typed = value.id ? '' : seriesKey(value.name)
  const options: Option[] = pool
    .filter((one) => seriesKey(one.value).includes(typed))
    .map((one) => {
      // A count is blind (ERPCO-805): no quantity of the books is said where one is being typed.
      const quantity = mode === 'count' ? null : quantityOf(series, one.id, warehouseId)
      const amount = quantity === null || !/[1-9]/.test(quantity) ? null : formatTrimmedQuantity(quantity, format)
      return {
        key: one.id,
        value: { id: one.id, name: one.value },
        text:
          amount === null
            ? one.value
            : intl.formatMessage(message('series.inStock'), {
                series: one.value,
                quantity: unit ? `${amount}\u00a0${unitName(intl, unit)}` : amount,
              }),
      }
    })
  if (noSeries && typed === '') {
    options.unshift({ key: 'none', value: { id: '', name: '', none: true }, text: intl.formatMessage(message('series.none')) })
  }
  const name = value.name.trim()
  if (mode !== 'pick' && name !== '' && !value.id && !named(series.list, name)) {
    options.push({ key: 'new', value: { id: '', name }, text: intl.formatMessage(message('series.new'), { series: name }) })
  }

  const shown = open && !disabled && options.length > 0
  // A stored line knows its series by id only.
  const written = value.none
    ? intl.formatMessage(message('series.none'))
    : value.name || (series.list.find((one) => one.id === value.id)?.value ?? '')
  const nothing = open && !disabled && mode === 'pick' && pool.length === 0
  const highlighted = shown && options[active] ? `${listId}-${options[active].key}` : undefined

  useEffect(() => {
    if (highlighted) document.getElementById(highlighted)?.scrollIntoView?.({ block: 'nearest' })
  }, [highlighted])

  function choose(option: Option) {
    onChange(option.value)
    setOpen(false)
    setActive(-1)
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
      if (!open) return setOpen(true)
      const step = event.key === 'ArrowDown' ? 1 : -1
      setActive((index) => Math.max(0, Math.min(options.length - 1, index + step)))
    } else if (event.key === 'Enter' && shown && options[active]) {
      event.preventDefault()
      choose(options[active])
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
            setOpen(true)
          }}
          onClick={(event) => {
            if (value.none) event.currentTarget.select()
            setOpen(true)
          }}
          onBlur={settle}
          onChange={(event) => {
            onChange(typedSeries(series, mode, warehouseId, event.target.value))
            setActive(-1)
            setOpen(true)
          }}
          onKeyDown={onKeyDown}
        />
        {shown && (
          // The press on the list keeps the focus in the field, so the click still lands.
          <ul id={listId} role="listbox" aria-label={ariaLabel} onMouseDown={(event) => event.preventDefault()}>
            {options.map((option, index) => (
              <li
                key={option.key}
                id={`${listId}-${option.key}`}
                role="option"
                aria-selected={index === active}
                onClick={(event) => {
                  event.preventDefault()
                  choose(option)
                }}
              >
                {option.text}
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
      {note && (
        <small className="field-note" id={noteId}>
          {note}
        </small>
      )}
    </div>
  )
}
