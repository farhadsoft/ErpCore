// Mirrors schemas/entity-definition.schema.json
export type FieldType =
  | 'string'
  | 'text'
  | 'number'
  | 'money'
  | 'date'
  | 'boolean'
  | 'reference'
  | 'enum'

/** Language tag -> text; `en` is always present. */
export type LocalizedText = Record<string, string> & { en: string }

export interface FieldOption {
  value: string
  label: LocalizedText
}

export interface FieldDefinition {
  name: string
  type: FieldType
  required?: boolean
  /** Set by the server, never by a definition: a new record saved without this field gets the next code of the company's rule. */
  autoCode?: boolean
  label: LocalizedText
  maxLength?: number
  precision?: number
  reference?: string
  options?: FieldOption[]
  /** Omitted from the list and the form; still returned by the API (hiding is a UI concern). */
  hidden?: boolean
  /** A custom field taken out of use: kept in the definition, never deleted, so its stored values stay readable. */
  archived?: boolean
  filterable?: boolean
  sortable?: boolean
  /** Personal data: the audit trail blanks the value out. */
  personal?: boolean
  /** Set by the app, never by a definition: what an optional choice's empty option reads. */
  emptyLabel?: string
}

export interface FormLayoutSection {
  title?: LocalizedText
  fields: string[]
}

export interface EntityDefinition {
  name: string
  label: LocalizedText
  fields: FieldDefinition[]
  form?: { layout?: FormLayoutSection[] }
}

/** One record as the API returns it: its key, the version a write must echo back, and the values of every field in force. */
export interface RecordView {
  id: string
  version: number
  data: Record<string, unknown>
  /** The record's own deletion mark; only products have one. Not the same as `isActive: false`. */
  markedForDeletion?: boolean
}

/** One page of records and the cursor that continues after it; null when this is the last page. */
export interface RecordPage {
  items: RecordView[]
  nextCursor: string | null
}

/** A money value: an amount and a currency, both never converted to a number on the way through the browser. */
export interface Money {
  amount: string
  currency: string
}

/** Messages keyed by the JSON Pointer of the value that failed (`/name`, `/creditLimit/amount`). */
export type FieldErrors = Record<string, string[]>

/** One broken rule of one value: a stable `rule` and the limit it names, so the page words it in the app language. */
export interface FieldRule {
  rule: string
  max?: number
  precision?: number
}

/** The broken rules keyed by the same pointers as {@link FieldErrors}. */
export type FieldRules = Record<string, FieldRule[]>
