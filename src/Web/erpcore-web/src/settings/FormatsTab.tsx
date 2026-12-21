import { useId, useState } from 'react'
import { useIntl } from 'react-intl'
import { usePublishCompanyFormat } from '../i18n/companyFormat'
import { DisplayFormatProvider, MoneyText, useDisplayFormat } from '../i18n/displayFormat'
import {
  formatDate,
  formatDateTime,
  formatPercent,
  parseDatePattern,
  type DecimalSeparator,
  type DisplayFormat,
  type GroupSeparator,
  type MoneyDecimals,
} from '../i18n/format'
import { LOCALE_NAMES, OFFERED_LOCALES, message, type MessageKey } from '../i18n/locale'
import { presetOf } from '../i18n/presets'
import { getCompanyFormat, saveCompanyFormat } from './api'
import { SettingsForm } from './SettingsForm'
import { useSettingsForm } from './useSettingsForm'

const NBSP = ' '

const DECIMAL_SEPARATORS: ReadonlyArray<[DecimalSeparator, MessageKey]> = [
  [',', 'settings.formats.separator.comma'],
  ['.', 'settings.formats.separator.dot'],
]

const GROUP_SEPARATORS: ReadonlyArray<[GroupSeparator, MessageKey]> = [
  ['', 'settings.formats.separator.none'],
  [',', 'settings.formats.separator.comma'],
  ['.', 'settings.formats.separator.dot'],
  ["'", 'settings.formats.separator.apostrophe'],
  [NBSP, 'settings.formats.separator.space'],
]

const DATE_SEPARATORS: ReadonlyArray<[string, MessageKey]> = [
  ['.', 'settings.formats.separator.dot'],
  ['/', 'settings.formats.separator.slash'],
  ['-', 'settings.formats.separator.hyphen'],
  [' ', 'settings.formats.separator.space'],
]

const DATE_ORDERS = ['dMy', 'Mdy', 'yMd', 'ydM', 'dyM', 'Myd'] as const

const DATE_FIELDS: Record<string, MessageKey> = {
  d: 'settings.formats.day',
  M: 'settings.formats.month',
  y: 'settings.formats.year',
}

/** A date pattern as the separate choices the form offers, and back. */
type DateChoices = { order: string; separator: string; day: string; month: string; year: string }

function dateChoices(pattern: string): DateChoices {
  const { fields, separator } = parseDatePattern(pattern) ?? { fields: ['yyyy', 'MM', 'dd'], separator: '-' }
  const token = (kind: string) => fields.find((field) => field.startsWith(kind))!
  return {
    order: fields.map((field) => field[0]).join(''),
    separator,
    day: token('d'),
    month: token('M'),
    year: token('y'),
  }
}

function datePattern({ order, separator, day, month, year }: DateChoices): string {
  return [...order].map((kind) => (kind === 'd' ? day : kind === 'M' ? month : year)).join(separator)
}

export function FormatsTab() {
  const publish = usePublishCompanyFormat()
  const form = useSettingsForm<DisplayFormat | null>({
    load: getCompanyFormat,
    persist: async (draft) => {
      await saveCompanyFormat(draft)
      publish(draft)
      return draft
    },
  })

  return (
    <SettingsForm form={form}>
      {(draft) => <FormatsFields key={form.discards} draft={draft} edit={form.edit} />}
    </SettingsForm>
  )
}

type FieldsProps = {
  draft: DisplayFormat | null
  edit: (change: (draft: DisplayFormat | null) => DisplayFormat | null) => void
}

function FormatsFields({ draft, edit }: FieldsProps) {
  const intl = useIntl()
  const mode = useId()
  const t = (id: MessageKey) => intl.formatMessage(message(id))
  // The company's own choices, kept while "follow each user's language" is selected, so switching back does not lose them.
  const [kept, setKept] = useState(draft)
  const own = draft ?? kept ?? presetOf(intl.locale)
  const set = (format: DisplayFormat) => {
    setKept(format)
    edit(() => format)
  }
  const number = (change: Partial<DisplayFormat['number']>) => set({ ...own, number: { ...own.number, ...change } })
  const money = (change: Partial<DisplayFormat['money']>) => set({ ...own, money: { ...own.money, ...change } })
  const date = dateChoices(own.date.pattern)
  const setDate = (change: Partial<DateChoices>) =>
    set({ ...own, date: { ...own.date, pattern: datePattern({ ...date, ...change }) } })

  const select = (
    label: MessageKey,
    value: string,
    options: ReadonlyArray<[string, string, boolean?]>,
    onChange: (value: string) => void,
  ) => (
    <label>
      {t(label)}
      <select value={value} onChange={(event) => onChange(event.target.value)}>
        {options.map(([option, text, disabled]) => (
          <option key={option} value={option} disabled={disabled}>
            {text}
          </option>
        ))}
      </select>
    </label>
  )
  const check = (label: MessageKey, checked: boolean, onChange: (checked: boolean) => void) => (
    <label className="journal-toggle">
      <input type="checkbox" checked={checked} onChange={(event) => onChange(event.target.checked)} />
      {t(label)}
    </label>
  )
  const named = (values: ReadonlyArray<[string, MessageKey]>) =>
    values.map(([value, key]): [string, string] => [value, t(key)])

  return (
    <div className="settings-formats">
      <div>
        <fieldset>
          <legend>{t('settings.formats.mode')}</legend>
          <label className="journal-toggle">
            <input
              type="radio"
              name={mode}
              checked={draft === null}
              onChange={() => edit(() => null)}
            />
            {t('settings.formats.mode.follow')}
          </label>
          <label className="journal-toggle">
            <input type="radio" name={mode} checked={draft !== null} onChange={() => set(own)} />
            {t('settings.formats.mode.company')}
          </label>
        </fieldset>

        {draft !== null && (
          <>
            <div role="group" aria-label={t('settings.formats.preset')} className="journal-toolbar">
              <span>{t('settings.formats.preset')}</span>
              {OFFERED_LOCALES.map((locale) => (
                <button key={locale} type="button" className="journal-button" onClick={() => set(presetOf(locale))}>
                  {LOCALE_NAMES[locale]}
                </button>
              ))}
            </div>

            <fieldset>
              <legend>{t('settings.formats.number')}</legend>
              <div className="document-header">
                {select('settings.formats.decimalSeparator', own.number.decimal, named(DECIMAL_SEPARATORS), (value) => {
                  const decimal = value as DecimalSeparator
                  // The two separators may never be the same: the thousands one takes the sign just freed.
                  number({ decimal, group: own.number.group === decimal ? own.number.decimal : own.number.group })
                })}
                {select(
                  'settings.formats.groupSeparator',
                  own.number.group,
                  GROUP_SEPARATORS.map(([value, key]) => [value, t(key), value === own.number.decimal]),
                  (value) => number({ group: value as GroupSeparator }),
                )}
              </div>
              {check('settings.formats.percentGap', own.percent.gap === 'space', (checked) =>
                set({ ...own, percent: { gap: checked ? 'space' : 'none' } }),
              )}
            </fieldset>

            <fieldset>
              <legend>{t('settings.formats.money')}</legend>
              <div className="document-header">
                {select(
                  'settings.formats.decimals',
                  String(own.money.decimals),
                  [['auto', t('settings.formats.decimals.auto')], ...['0', '1', '2', '3', '4'].map((n): [string, string] => [n, n])],
                  (value) => money({ decimals: (value === 'auto' ? 'auto' : Number(value)) as MoneyDecimals }),
                )}
                {select(
                  'settings.formats.currency',
                  own.money.currency,
                  named([
                    ['symbol', 'settings.formats.currency.symbol'],
                    ['code', 'settings.formats.currency.code'],
                  ]),
                  (value) => money({ currency: value as DisplayFormat['money']['currency'] }),
                )}
                {select(
                  'settings.formats.position',
                  own.money.position,
                  named([
                    ['before', 'settings.formats.position.before'],
                    ['after', 'settings.formats.position.after'],
                  ]),
                  (value) => money({ position: value as DisplayFormat['money']['position'] }),
                )}
                {select(
                  'settings.formats.negative',
                  own.money.negative,
                  named([
                    ['minus', 'settings.formats.negative.minus'],
                    ['hyphen', 'settings.formats.negative.hyphen'],
                    ['parentheses', 'settings.formats.negative.parentheses'],
                  ]),
                  (value) => money({ negative: value as DisplayFormat['money']['negative'] }),
                )}
              </div>
              {check('settings.formats.currencyGap', own.money.gap === 'space', (checked) =>
                money({ gap: checked ? 'space' : 'none' }),
              )}
              {own.money.decimals !== 'auto' && (
                <p role="status" className="settings-warning">
                  {t('settings.formats.rounding')}
                </p>
              )}
            </fieldset>

            <fieldset>
              <legend>{t('settings.formats.date')}</legend>
              <div className="document-header">
                {select(
                  'settings.formats.dateOrder',
                  date.order,
                  DATE_ORDERS.map((order) => [order, [...order].map((kind) => t(DATE_FIELDS[kind])).join(', ')]),
                  (order) => setDate({ order }),
                )}
                {select('settings.formats.dateSeparator', date.separator, named(DATE_SEPARATORS), (separator) =>
                  setDate({ separator }),
                )}
                {select('settings.formats.dayStyle', date.day, [['dd', '05'], ['d', '5']], (day) => setDate({ day }))}
                {select('settings.formats.monthStyle', date.month, [['MM', '03'], ['M', '3']], (month) =>
                  setDate({ month }),
                )}
                {select('settings.formats.yearStyle', date.year, [['yyyy', '2026'], ['yy', '26']], (year) =>
                  setDate({ year }),
                )}
                {select(
                  'settings.formats.hours',
                  String(own.date.hours),
                  named([
                    ['24', 'settings.formats.hours.24'],
                    ['12', 'settings.formats.hours.12'],
                  ]),
                  (value) => set({ ...own, date: { ...own.date, hours: value === '12' ? 12 : 24 } }),
                )}
              </div>
            </fieldset>
          </>
        )}
      </div>

      <DisplayFormatProvider companyFormat={draft}>
        <Preview />
      </DisplayFormatProvider>
    </div>
  )
}

/** Sample figures through the same functions every screen uses, so what is shown here is what will be printed. */
function Preview() {
  const intl = useIntl()
  const heading = useId()
  const t = (id: MessageKey) => intl.formatMessage(message(id))
  const format = useDisplayFormat()
  const money = (amount: string) => <MoneyText amount={amount} currency="AZN" />
  const rows: ReadonlyArray<[MessageKey, React.ReactNode]> = [
    ['settings.formats.preview.amount', money('12480.00')],
    ['settings.formats.preview.negative', money('-12480.50')],
    ['settings.formats.preview.zero', money('0.00')],
    ['settings.formats.preview.unitPrice', money('0.0525')],
    ['settings.formats.preview.percent', formatPercent('18.5', format)],
    ['settings.formats.preview.date', formatDate('2026-03-05', format)],
    // No zone: a fixed time of day in the reader's own zone.
    ['settings.formats.preview.dateTime', formatDateTime('2026-03-05T14:05:00', format)],
  ]

  return (
    <section className="settings-preview" aria-labelledby={heading}>
      <h3 id={heading}>{t('settings.formats.preview')}</h3>
      <dl>
        {rows.map(([label, value]) => (
          <div key={label}>
            <dt>{t(label)}</dt>
            <dd>{value}</dd>
          </div>
        ))}
      </dl>
      <p className="muted">{t('settings.formats.preview.note')}</p>
    </section>
  )
}
