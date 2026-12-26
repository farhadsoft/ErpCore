/**
 * The one shared formatter (ADR-0012). Every number, money amount, percent and date the web app shows goes through these
 * functions, and each one takes the display format it prints in: the company's saved setting, or the preset of the user's language
 * when the company has none (`displayFormat.tsx`). No layout is written here: a separator, a currency position or a date order comes
 * from the format, never from code, and never from the browser.
 *
 * No `Intl`, no `toLocaleString`, no `toFixed`: Chrome 158 has no Azerbaijani data and prints `AZN 12,480.00` for `az` without
 * saying so (measured 2026-12-11), so the browser can never be the source of truth. Amounts arrive as the wire's exact decimal
 * strings and are split, grouped and rounded as strings: no digit ever passes through a float.
 *
 * Display only: exports, wire dates (`yyyy-MM-dd`) and e-qaimə files keep their machine formats and never come through here.
 */

import { clockAt, type ClockTime } from './zone'

const NBSP = '\u00a0'
const TRUE_MINUS = '\u2212'

/** A thousands separator: none, comma, dot, apostrophe or a space (always the no-break one, so an amount never wraps). */
export type GroupSeparator = '' | ',' | '.' | "'" | typeof NBSP
export type DecimalSeparator = ',' | '.'
export type MoneyDecimals = 'auto' | 0 | 1 | 2 | 3 | 4

/**
 * A display format: closed choices only, so no label or word can be typed in (the no-riba rule, ADR-0007), and the percent sign
 * is always `%`. A saved setting is a full snapshot of this shape; a preset is only a starting value.
 */
export type DisplayFormat = {
  version: 1
  number: { decimal: DecimalSeparator; group: GroupSeparator }
  money: {
    /** `auto` shows the amount as sent, at least 2 decimals; 0 to 4 rounds half away from zero on screen only. */
    decimals: MoneyDecimals
    currency: 'symbol' | 'code'
    position: 'before' | 'after'
    gap: 'none' | 'space'
    negative: 'minus' | 'hyphen' | 'parentheses'
  }
  percent: { gap: 'none' | 'space' }
  /** `pattern`: day, month and year once each (`d`/`dd`, `M`/`MM`, `yy`/`yyyy`), one separator `.`, `/`, `-` or a space. */
  date: { pattern: string; hours: 12 | 24 }
}

/** A format as a screen uses it: the saved format, and the company's time zone, which is not part of it. */
export type ShownFormat = DisplayFormat & { timeZone?: string }

/**
 * Reference data, not a setting: the currencies that print a sign. Anything else prints its ISO code, whatever the format says,
 * rather than a guessed glyph.
 */
const CURRENCY_SIGNS: Readonly<Record<string, string>> = { AZN: '₼', UAH: '₴', PLN: 'zł' }

const DECIMAL = /^(-?)(\d*)(?:\.(\d*))?$/

type Decimal = { negative: boolean; integer: string; fraction: string }

/** A wire decimal string as its parts, or null when it is not one (a word, an exponent, a float's `NaN`). Empty reads as zero. */
function parse(value: string): Decimal | null {
  const match = DECIMAL.exec(value.trim())
  if (!match) return null
  const integer = match[2].replace(/^0+(?=\d)/, '') || '0'
  return { negative: match[1] === '-', integer, fraction: match[3] ?? '' }
}

/** Rounds to `places` decimals, half away from zero, on the digit string itself. */
function round(value: Decimal, places: number): Decimal {
  if (value.fraction.length <= places) {
    return { ...value, fraction: value.fraction.padEnd(places, '0') }
  }

  const kept = value.integer + value.fraction.slice(0, places)
  const up = value.fraction.charCodeAt(places) >= '5'.charCodeAt(0)
  let digits = kept
  if (up) {
    const carried = [...kept]
    let index = carried.length - 1
    while (index >= 0 && carried[index] === '9') {
      carried[index] = '0'
      index -= 1
    }
    if (index < 0) carried.unshift('1')
    else carried[index] = String.fromCharCode(carried[index].charCodeAt(0) + 1)
    digits = carried.join('')
  }

  const integer = digits.slice(0, digits.length - places) || '0'
  return { negative: value.negative, integer, fraction: digits.slice(digits.length - places) }
}

function isZero(value: Decimal): boolean {
  return /^0*$/.test(value.integer) && /^0*$/.test(value.fraction)
}

function group(integer: string, separator: GroupSeparator): string {
  return integer.replace(/\B(?=(\d{3})+(?!\d))/g, separator)
}

function digitsOf(value: Decimal, format: DisplayFormat): string {
  const integer = group(value.integer, format.number.group)
  return value.fraction ? `${integer}${format.number.decimal}${value.fraction}` : integer
}

function moneyDecimal(value: Decimal, decimals: MoneyDecimals): Decimal {
  if (decimals === 'auto') {
    return value.fraction.length >= 2 ? value : { ...value, fraction: value.fraction.padEnd(2, '0') }
  }
  return round(value, decimals)
}

/** One piece of a formatted amount, for a component that styles the digits apart from the sign or the currency. */
export type MoneyPart = {
  type: 'sign' | 'open' | 'close' | 'currency' | 'gap' | 'integer' | 'decimal' | 'fraction'
  value: string
}

export type MoneyParts = {
  parts: MoneyPart[]
  /**
   * True when the amount is negative and shown in parentheses only: a screen reader does not read `(…)` as negative, so the
   * component rendering the parts adds a visually hidden "minus" (`MoneyText`).
   */
  hiddenMinus: boolean
}

/**
 * A wire amount as parts, in the format's layout. With `currency` empty the amount prints without one (a report column). A value
 * that is not a decimal string comes back as one integer part, untouched rather than garbled.
 */
export function formatMoneyParts(amount: string, currency: string, format: DisplayFormat): MoneyParts {
  const parsed = parse(amount)
  if (!parsed) return { parts: [{ type: 'integer', value: amount }], hiddenMinus: false }

  const shown = moneyDecimal(parsed, format.money.decimals)
  const negative = shown.negative && !isZero(shown)
  const gap = format.money.gap === 'space' ? NBSP : ''
  const sign = format.money.currency === 'symbol' ? (CURRENCY_SIGNS[currency] ?? currency) : currency

  const number: MoneyPart[] = [{ type: 'integer', value: group(shown.integer, format.number.group) }]
  if (shown.fraction) {
    number.push({ type: 'decimal', value: format.number.decimal }, { type: 'fraction', value: shown.fraction })
  }

  let body = number
  if (sign) {
    const currencyPart: MoneyPart = { type: 'currency', value: sign }
    const gapParts: MoneyPart[] = gap ? [{ type: 'gap', value: gap }] : []
    body = format.money.position === 'before' ? [currencyPart, ...gapParts, ...number] : [...number, ...gapParts, currencyPart]
  }

  if (!negative) return { parts: body, hiddenMinus: false }
  switch (format.money.negative) {
    case 'parentheses':
      return { parts: [{ type: 'open', value: '(' }, ...body, { type: 'close', value: ')' }], hiddenMinus: true }
    case 'hyphen':
      return { parts: [{ type: 'sign', value: '-' }, ...body], hiddenMinus: false }
    default:
      return { parts: [{ type: 'sign', value: TRUE_MINUS }, ...body], hiddenMinus: false }
  }
}

/** A wire amount (`"12480.00"`, `"-0.50"`) with its currency, as the format prints it. */
export function formatMoney(amount: string, currency: string, format: DisplayFormat): string {
  return formatMoneyParts(amount, currency, format)
    .parts.map((part) => part.value)
    .join('')
}

/** A money amount without a currency (a report column whose header names it), with the money decimals and negative style. */
export function formatAmount(amount: string, format: DisplayFormat): string {
  return formatMoney(amount, '', format)
}

/** A quantity, as sent: the number separators apply, the decimals are never padded or rounded (`1234.500` keeps three). */
export function formatQuantity(quantity: string, format: DisplayFormat): string {
  const parsed = parse(quantity)
  if (!parsed) return quantity
  const body = digitsOf(parsed, format)
  return parsed.negative && !isZero(parsed) ? `${TRUE_MINUS}${body}` : body
}

/** A wire decimal without the fraction's idle zeros (`100.0000` → `100`): digits are only dropped, never rounded. */
export function trimZeros(quantity: string): string {
  return /^-?\d+\.\d+$/.test(quantity) ? quantity.replace(/\.?0+$/, '') : quantity
}

/** A stock or report quantity, without its idle zeros. Never for a unit cost, a price or a percent: those print as sent. */
export function formatTrimmedQuantity(quantity: string, format: DisplayFormat): string {
  return formatQuantity(trimZeros(quantity), format)
}

/** A unit cost as typed or sent: idle zeros dropped, never under two decimals, never rounded. */
export function formatUnitCost(cost: string, format: DisplayFormat): string {
  return formatAmount(trimZeros(cost), { ...format, money: { ...format.money, decimals: 'auto' } })
}

/** A percent, as sent (`18` → `18%`, `18.5` → `18,5%` with a comma decimal). The sign is always `%`; only the gap is a choice. */
export function formatPercent(percent: string, format: DisplayFormat): string {
  const parsed = parse(percent)
  if (!parsed) return percent
  return `${formatQuantity(percent, format)}${format.percent.gap === 'space' ? NBSP : ''}%`
}

const DATE_PATTERN = /^(d{1,2}|M{1,2}|y{2}|y{4})([./\- ])(d{1,2}|M{1,2}|y{2}|y{4})\2(d{1,2}|M{1,2}|y{2}|y{4})$/

/** The date pattern's three fields and separator, or null when it is not a valid pattern (each of day, month and year once). */
export function parseDatePattern(pattern: string): { fields: string[]; separator: string } | null {
  const match = DATE_PATTERN.exec(pattern)
  if (!match) return null
  const fields = [match[1], match[3], match[4]]
  const kinds = new Set(fields.map((field) => field[0]))
  return kinds.size === 3 ? { fields, separator: match[2] } : null
}

function renderDate(year: string, month: string, day: string, pattern: string): string | null {
  const parsed = parseDatePattern(pattern)
  if (!parsed) return null
  const field = (token: string): string => {
    switch (token) {
      case 'dd':
        return day
      case 'd':
        return day.replace(/^0/, '')
      case 'MM':
        return month
      case 'M':
        return month.replace(/^0/, '')
      case 'yy':
        return year.slice(-2)
      default:
        return year
    }
  }
  return parsed.fields.map(field).join(parsed.separator)
}

/**
 * A date the server stores as `yyyy-MM-dd` (a date-only, never an instant) in the format's pattern. The string is split, never
 * parsed into a `Date`: a date-only value must not shift by a time-zone conversion. Anything that is not
 * exactly a date — an instant, a partial date, a word — comes back untouched rather than garbled.
 */
export function formatDate(iso: string, format: DisplayFormat): string {
  if (!/^\d{4}-\d{2}-\d{2}$/.test(iso)) return iso
  const [year, month, day] = iso.split('-')
  return renderDate(year, month, day, format.date.pattern) ?? iso
}

const pad = (value: number): string => String(value).padStart(2, '0')

/** An instant says how far it is from UTC; a time without that is a clock reading, printed as written. */
const OFFSET = /(Z|[+-]\d{2}:?\d{2})$/

/**
 * An instant (`2026-12-11T09:05:00Z`) as a date and time on the company's clock, or the browser's until the zone is known
 * (`zone.ts`). 24 h prints `14:05`; 12 h prints `2:05 PM`. An unreadable value comes back untouched.
 */
export function formatDateTime(instant: string, format: ShownFormat): string {
  const clock = readClock(instant, format)
  if (!clock) return instant
  const date = renderDate(String(clock.year).padStart(4, '0'), pad(clock.month), pad(clock.day), format.date.pattern)
  return date === null ? instant : `${date} ${renderTime(clock, format)}`
}

/** The time of day of an instant, as `formatDateTime` writes it, for a list whose rows share one date. */
export function formatTime(instant: string, format: ShownFormat): string {
  const clock = readClock(instant, format)
  return clock ? renderTime(clock, format) : instant
}

function readClock(instant: string, format: ShownFormat): ClockTime | null {
  const when = new Date(instant)
  if (!instant || Number.isNaN(when.getTime())) return null
  return clockAt(when, OFFSET.test(instant) ? format.timeZone : undefined)
}

function renderTime(clock: ClockTime, format: DisplayFormat): string {
  const minutes = pad(clock.minute)
  if (format.date.hours === 24) return `${pad(clock.hour)}:${minutes}`
  const hours = clock.hour % 12 || 12
  return `${hours}:${minutes}${NBSP}${clock.hour < 12 ? 'AM' : 'PM'}`
}
