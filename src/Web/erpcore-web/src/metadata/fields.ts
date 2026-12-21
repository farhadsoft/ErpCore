import type { EntityDefinition, FieldDefinition, LocalizedText } from './types'

/** A localized text in the reader's language, or English when it has no translation. */
export function pick(text: LocalizedText, locale: string): string {
  return text[locale] ?? text.en
}

/** The fields the UI shows and writes: an archived field is out of use, a hidden one is omitted from the list and the form. */
export function activeFields(definition: EntityDefinition): FieldDefinition[] {
  return definition.fields.filter((field) => !field.archived && !field.hidden)
}

/**
 * What a decimal input accepts, mirroring the record schema the API checks: up to 18 integer digits and the field's precision after
 * the point, no exponent, no thousands separators. The comma is allowed as the decimal separator of a local keyboard; the form turns
 * it into a point before sending, so the API still sees one canonical shape.
 */
export function decimalPattern(field: FieldDefinition): string {
  const precision = field.precision ?? (field.type === 'money' ? 2 : 6)
  return precision <= 0 ? '-?\\d{1,18}' : `-?\\d{1,18}([.,]\\d{1,${precision}})?`
}

/** The one separator change the form makes: text in, text out, never a number that could round the last digits. */
export function normalizeDecimal(value: string): string {
  return value.replace(',', '.')
}

/** The field that names a record of this entity in a picker or a list cell; none when it has no text field. */
export function displayField(definition: EntityDefinition): FieldDefinition | undefined {
  return activeFields(definition).find((field) => field.type === 'string')
}
