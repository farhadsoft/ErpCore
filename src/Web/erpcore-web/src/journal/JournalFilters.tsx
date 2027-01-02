import { useContext, type ReactNode } from 'react'
import { useIntl } from 'react-intl'
import { ReferenceSelect } from '../documents/ReferenceSelect'
import { useDisplayFormat } from '../i18n/displayFormat'
import { formatDate } from '../i18n/format'
import { message, type MessageKey } from '../i18n/locale'
import { Popover } from './Popover'
import { FilterScreen, InSearchRow } from './searchRow'
import { ALL_TIME, type PeriodChoice, type PeriodPreset } from './period'
import { usePeriodRange } from '../today'
import { useAuth } from '../auth/AuthProvider'
import { ownWarehouses } from '../auth/session'

const PRESETS: ReadonlyArray<[PeriodPreset, MessageKey]> = [
  ['thisMonth', 'journal.period.thisMonth'],
  ['lastMonth', 'journal.period.lastMonth'],
  ['thisQuarter', 'journal.period.thisQuarter'],
  ['thisYear', 'journal.period.thisYear'],
]

/** "Dövr: Hamısı" or "Dövr: {from} – {to}", the dates in the company's display format. */
export function PeriodPopover({ value, onChange }: { value: PeriodChoice; onChange: (value: PeriodChoice) => void }) {
  const intl = useIntl()
  const format = useDisplayFormat()
  const range = usePeriodRange(value)
  const shown =
    value.kind === 'all'
      ? intl.formatMessage(message('journal.period.all'))
      : `${range.from ? formatDate(range.from, format) : ''} – ${range.to ? formatDate(range.to, format) : ''}`
  const from = value.kind === 'range' ? value.from : (range.from ?? '')
  const to = value.kind === 'range' ? value.to : (range.to ?? '')
  // The phone's filter screen has room for the choices themselves (ERPCO-927).
  const inScreen = useContext(FilterScreen) !== null

  const choices = (
    <>
      <div className="popover-presets">
        <button
          type="button"
          aria-pressed={value.kind === 'all'}
          onClick={() => onChange(ALL_TIME)}
        >
          {intl.formatMessage(message('journal.period.all'))}
        </button>
        {PRESETS.map(([preset, key]) => (
          <button
            key={preset}
            type="button"
            aria-pressed={value.kind === 'preset' && value.preset === preset}
            onClick={() => onChange({ kind: 'preset', preset })}
          >
            {intl.formatMessage(message(key))}
          </button>
        ))}
      </div>
      <label>
        {intl.formatMessage(message('journal.period.from'))}
        <input type="date" value={from} onChange={(event) => onChange({ kind: 'range', from: event.target.value, to })} />
      </label>
      <label>
        {intl.formatMessage(message('journal.period.to'))}
        <input type="date" value={to} onChange={(event) => onChange({ kind: 'range', from, to: event.target.value })} />
      </label>
    </>
  )

  if (!inScreen)
    return (
      <Popover
        label={intl.formatMessage(message('journal.period'), { value: shown })}
        dialogLabel={intl.formatMessage(message('journal.period.dialog'))}
      >
        {choices}
      </Popover>
    )

  const preset = value.kind === 'preset' ? PRESETS.find(([name]) => name === value.preset) : undefined
  return (
    <div
      className="phone-period"
      role="group"
      aria-label={intl.formatMessage(message('journal.period.name'))}
      data-filter-value={value.kind === 'all' ? undefined : preset ? intl.formatMessage(message(preset[1])) : shown}
    >
      <span aria-hidden="true">{intl.formatMessage(message('journal.period.name'))}</span>
      {choices}
    </div>
  )
}

export type StatusFilter = '' | 'draft' | 'posted' | 'invoiced' | 'marked'

type Options<T extends StatusFilter> = ReadonlyArray<readonly [T, MessageKey]>

/** The states a list can be filtered by; each journal offers the ones its endpoint takes. */
export const STATUS_OPTIONS: {
  documents: Options<'draft' | 'posted' | 'marked'>
  orders: Options<'draft' | 'invoiced' | 'marked'>
  counts: Options<'draft' | 'posted'>
} = {
  documents: [
    ['posted', 'sales.status.posted'],
    ['draft', 'sales.status.draft'],
    ['marked', 'journal.filter.marked'],
  ],
  orders: [
    ['draft', 'sales.status.draft'],
    ['invoiced', 'journal.status.invoiced'],
    ['marked', 'journal.filter.marked'],
  ],
  counts: [
    ['posted', 'sales.status.posted'],
    ['draft', 'sales.status.draft'],
  ],
}

/**
 * The filter row under the toolbar: the fields the list's endpoint can filter by, "clear" once one is set, and how many rows
 * there are. A journal without filters shows the count alone.
 */
export function FilterRow({ children, count, onClear }: { children?: ReactNode; count?: string; onClear?: () => void }) {
  const intl = useIntl()
  return (
    <div className="journal-filters" role="group" aria-label={intl.formatMessage(message('journal.filter.dialog'))}>
      {children}
      {onClear && (
        <button type="button" className="journal-button" onClick={onClear}>
          {intl.formatMessage(message('journal.filter.clear'))}
        </button>
      )}
      {count && <span className="journal-count">{count}</span>}
    </div>
  )
}

export function SearchField({ value, onChange }: { value: string; onChange: (value: string) => void }) {
  const intl = useIntl()
  const inScreen = useContext(FilterScreen) !== null
  const name = intl.formatMessage(message('journal.filter.text'))
  return (
    <InSearchRow>
      <label>
        {/* Above a phone's list the box says it inside itself. */}
        <span className={inScreen ? 'visually-hidden' : undefined}>{name}</span>
        <input type="search" maxLength={200} placeholder={inScreen ? name : undefined} value={value} onChange={(event) => onChange(event.target.value)} />
      </label>
    </InSearchRow>
  )
}

export function StatusSelect<T extends StatusFilter>({
  value,
  options,
  onChange,
}: {
  value: T | ''
  options: Options<T>
  onChange: (value: T | '') => void
}) {
  const intl = useIntl()
  return (
    <label>
      {intl.formatMessage(message('journal.filter.status'))}
      <select value={value} onChange={(event) => onChange(event.target.value as T | '')}>
        <option value="">{intl.formatMessage(message('journal.filter.statusAll'))}</option>
        {options.map(([option, key]) => (
          <option key={option} value={option}>
            {intl.formatMessage(message(key))}
          </option>
        ))}
      </select>
    </label>
  )
}

export function WarehouseSelect({
  value,
  options,
  onChange,
}: {
  value: string
  options: ReadonlyArray<{ id: string; name: string }>
  onChange: (value: string) => void
}) {
  const intl = useIntl()
  const own = ownWarehouses(useAuth().user, options)
  return (
    <label>
      {intl.formatMessage(message('journal.column.warehouse'))}
      <select value={value} onChange={(event) => onChange(event.target.value)}>
        <option value="">{intl.formatMessage(message('journal.filter.warehouseAll'))}</option>
        {own.map((option) => (
          <option key={option.id} value={option.id}>
            {option.name}
          </option>
        ))}
      </select>
    </label>
  )
}

/** The counterparty, picked the way a document picks it (typing, the list, or F4); typing again clears it. */
export function CustomerFilter({
  value,
  label,
  onChange,
}: {
  value: string
  label: string
  onChange: (id: string, label: string) => void
}) {
  const intl = useIntl()
  const name = intl.formatMessage(message('journal.filter.customer'))
  return (
    <div className="journal-filter-reference" data-filter-value={value ? label : undefined}>
      <span aria-hidden="true">{name}</span>
      <ReferenceSelect
        entity="customer"
        ariaLabel={name}
        value={value}
        label={label}
        creatable={false}
        onChange={onChange}
        inputProps={{ placeholder: intl.formatMessage(message('journal.filter.statusAll')) }}
      />
    </div>
  )
}
