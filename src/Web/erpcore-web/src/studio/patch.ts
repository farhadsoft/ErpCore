import { pick } from '../metadata/fields'
import type { FieldOption, FieldType, LocalizedText } from '../metadata/types'

/** One JSON Patch operation: exactly what the overlay endpoints take and return. */
export interface PatchOperation {
  op: 'add' | 'replace' | 'remove'
  path: string
  value?: unknown
}

/** A custom field the add form collected; `name` already carries its `x_` prefix. */
export interface NewField {
  name: string
  type: FieldType
  label: LocalizedText
  precision?: number
  required?: boolean
  personal?: boolean
  /** The entity a `reference` field points to. */
  reference?: string
  /** The choices of an `enum` field, as `enumOptions` returned them. */
  options?: FieldOption[]
}

/** One row of the options editor, as typed. */
export interface OptionDraft {
  value: string
  label: string
  /** The option as the field already declares it. Its value is what records store, so it is kept exactly. */
  kept?: FieldOption
}

/** The editor's rows for the options a field already declares. */
export function optionDrafts(options: FieldOption[], locale: string): OptionDraft[] {
  return options.map((option) => ({ value: option.value, label: pick(option.label, locale), kept: option }))
}

/**
 * The options of an `enum` field: new rows trimmed, empty ones dropped, a missing label taken from the value. An empty set, a
 * label without a value and a value listed twice are refused, because records store the value. A kept option keeps its labels
 * in other languages; only the one the editor showed changes.
 */
export function enumOptions(
  rows: OptionDraft[],
  locale: string,
  describe: (problem: OptionProblem) => string,
): { options: FieldOption[] } | { problem: string } {
  const options: FieldOption[] = []
  for (const row of rows) {
    const value = row.kept?.value ?? row.value.trim()
    const label = row.label.trim()
    if (value === '' && label === '') continue
    if (value === '') return { problem: describe({ kind: 'noValue', label }) }
    if (options.some((option) => option.value === value)) return { problem: describe({ kind: 'twice', value }) }
    options.push({ value, label: optionLabel(row, value, locale) })
  }

  return options.length === 0 ? { problem: describe({ kind: 'none' }) } : { options }
}

/** Why a set of options is refused; the Studio says it in the user's language. */
export type OptionProblem = { kind: 'noValue'; label: string } | { kind: 'twice'; value: string } | { kind: 'none' }

function optionLabel({ label, kept }: OptionDraft, value: string, locale: string): LocalizedText {
  const text = label.trim() === '' ? value : label.trim()
  if (kept === undefined) return { en: text }
  if (label === pick(kept.label, locale)) return kept.label
  return { ...kept.label, [kept.label[locale] === undefined ? 'en' : locale]: text }
}

/**
 * The name a custom field gets from what the admin typed: lower-case words joined by underscores and the `x_` the overlay schema
 * requires, so "Discount %" becomes `x_discount` and a name typed with the prefix is not prefixed twice.
 */
export function fieldName(text: string): string {
  const words = text
    .toLowerCase()
    .replace(/[^a-z0-9]+/g, '_')
    .replace(/^_+|_+$/g, '')
    .replace(/_+/g, '_')
  return `x_${words.startsWith('x_') ? words.slice(2) : words}`
}

/** Appends one custom field; the server validates it against the overlay schema before anything is stored. */
export function addField(field: NewField): PatchOperation[] {
  const value: Record<string, unknown> = { name: field.name, type: field.type, label: field.label }
  if (field.precision !== undefined) value.precision = field.precision
  if (field.required === true) value.required = true
  if (field.personal === true) value.personal = true
  if (field.reference !== undefined) value.reference = field.reference
  if (field.options !== undefined) value.options = field.options
  return [{ op: 'add', path: '/customFields/-', value }]
}

export function relabelBaseField(name: string, label: LocalizedText): PatchOperation[] {
  return [{ op: 'add', path: `/baseFields/${name}/label`, value: label }]
}

export function relabelCustomField(index: number, label: LocalizedText): PatchOperation[] {
  return [{ op: 'add', path: `/customFields/${index}/label`, value: label }]
}

export function hideBaseField(name: string, hidden: boolean): PatchOperation[] {
  return [{ op: 'add', path: `/baseFields/${name}/hidden`, value: hidden }]
}

export function hideCustomField(index: number, hidden: boolean): PatchOperation[] {
  return [{ op: 'add', path: `/customFields/${index}/hidden`, value: hidden }]
}

/** The server refuses to drop an option that a record holds. */
export function changeOptions(index: number, options: FieldOption[]): PatchOperation[] {
  return [{ op: 'add', path: `/customFields/${index}/options`, value: options }]
}

/** A custom field is archived, never removed: its stored values stay readable. */
export function archiveCustomField(index: number, archived: boolean): PatchOperation[] {
  return [{ op: 'add', path: `/customFields/${index}/archived`, value: archived }]
}

/** The only direction personal data may move: once a field holds personal data it stays personal, so this never writes `false`. */
export function markPersonal(index: number): PatchOperation[] {
  return [{ op: 'add', path: `/customFields/${index}/personal`, value: true }]
}

/** The whole display order; unlisted fields keep their relative order after the listed ones. */
export function reorder(names: string[]): PatchOperation[] {
  return [{ op: 'add', path: '/order', value: names }]
}
