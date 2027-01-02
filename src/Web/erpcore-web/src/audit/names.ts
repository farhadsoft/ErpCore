import type { IntlShape } from 'react-intl'
import { foldSearch } from '../documents/foldSearch'
import en from '../locales/en.json'
import { message, type MessageKey } from '../i18n/locale'

/**
 * The words for the names the audit log stores: `InvoiceLine`, `identity.session`, `UnitPrice`, `userAgent`. The catalog is the table
 * (`audit.type.*`, `audit.field.*`); a name without a message is shown as stored. Only the screen is translated: the server is asked,
 * and exports, with the stored names.
 */
const TYPE = 'audit.type.'
const FIELD = 'audit.field.'

/** The log's name for a list the company defined itself: `metadata.records.{entity}`. */
const RECORDS = 'metadata.records.'

const TYPE_KEYS = Object.keys(en).filter((key): key is MessageKey => key.startsWith(TYPE))

function translated(intl: IntlShape, key: string): string | null {
  return Object.hasOwn(en, key) ? intl.formatMessage(message(key as MessageKey)) : null
}

/** The price rule stores one field per line it let through, named by the line's number (`sales.price_limit`). */
const LINE = /^line (\d+)$/

export function fieldName(intl: IntlShape, field: string): string {
  const line = LINE.exec(field)
  if (line) return intl.formatMessage(message('audit.field.line'), { number: line[1] })
  return translated(intl, FIELD + field) ?? field
}

export function recordTypeName(intl: IntlShape, type: string): string {
  const known = translated(intl, TYPE + type)
  if (known !== null) return known
  return type.startsWith(RECORDS)
    ? intl.formatMessage(message('audit.recordList'), { entity: type.slice(RECORDS.length) })
    : type
}

/** What the record type filter suggests. */
export function recordTypeLabels(intl: IntlShape): string[] {
  return TYPE_KEYS.map((key) => intl.formatMessage(message(key))).sort((a, b) => a.localeCompare(b, intl.locale))
}

/**
 * The stored name behind what was typed into the filter: a label the screen shows, or else the text itself. A label typed
 * without the letters of Azerbaijani counts when only one label reads so (decision 179).
 */
export function storedRecordType(intl: IntlShape, typed: string): string {
  const fold = (text: string) => text.toLocaleLowerCase(intl.locale)
  const alike = TYPE_KEYS.filter((key) => foldSearch(intl.formatMessage(message(key))) === foldSearch(typed))
  const key =
    TYPE_KEYS.find((key) => intl.formatMessage(message(key)) === typed) ??
    TYPE_KEYS.find((key) => fold(intl.formatMessage(message(key))) === fold(typed)) ??
    (alike.length === 1 ? alike[0] : undefined)
  if (key) return key.slice(TYPE.length)

  const [before, after] = intl.formatMessage(message('audit.recordList'), { entity: '\n' }).split('\n')
  const isList = typed.length > before.length + after.length && typed.startsWith(before) && typed.endsWith(after)
  return isList ? RECORDS + typed.slice(before.length, typed.length - after.length) : typed
}
