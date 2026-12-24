import { useIntl } from 'react-intl'
import en from '../locales/en.json'
import { message, type MessageKey } from '../i18n/locale'
import { referenceOf } from '../i18n/useProblemTitle'
import { ForbiddenError } from '../auth/apiFetch'
import { ProblemError } from './api'
import type { FieldErrors, FieldRule } from './types'

/**
 * Codes that also say what is wrong with the input the problem points at, so the message beside that input is translated too.
 * `metadata.record_invalid` is not one: it covers every rule of every field, so its inputs are worded by their `fieldRules` instead.
 */
const FIELD_CODES: ReadonlySet<string> = new Set([
  'metadata.reference_not_found',
  'catalog.code_invalid',
  'catalog.name_invalid',
  'catalog.unit_invalid',
  'catalog.unit_in_use',
  'catalog.vat_rate_invalid',
  'catalog.vat_rate_disabled',
  'catalog.code_taken',
  'parties.tax_id_invalid',
  'parties.tax_id_taken',
  'numbering.code_series_disabled',
  'numbering.series_busy',
  'catalog.code_series_exhausted',
])

/**
 * A refusal on the record page, or on the picker's new record, in the app language, found by the problem's stable `code`; a 403 is found by its code too
 * A code with no `record.refusal.*` message, or a failure with no code at all, reads as the server worded it. The messages
 * beside the inputs of `metadata.record_invalid` are worded by each broken rule; a rule this bundle does not know keeps the server's.
 */
export function useRecordRefusal(): { text: (cause: unknown) => string; fields: (problem: ProblemError) => FieldErrors } {
  const intl = useIntl()
  const known = (cause: unknown): string | null => {
    if (!(cause instanceof ProblemError || cause instanceof ForbiddenError) || cause.code === undefined) return null
    const key = `record.refusal.${cause.code}`
    return Object.hasOwn(en, key) ? intl.formatMessage(message(key as MessageKey)) : null
  }

  const rule = ({ rule, max, precision }: FieldRule): string | null => {
    const key = `record.rule.${rule}`
    return Object.hasOwn(en, key) ? intl.formatMessage(message(key as MessageKey), { max, precision }) : null
  }

  return {
    text: (cause) => {
      const said = known(cause)
      if (said !== null) return said + referenceOf(cause)
      // A 5xx without a code is the framework's: its title can be an exception's name.
      if (cause instanceof ProblemError && cause.status >= 500 && cause.code === undefined) return intl.formatMessage(message('problem.generic')) + referenceOf(cause)
      return (cause instanceof Error ? cause.message : String(cause)) + referenceOf(cause)
    },
    fields: (problem) => {
      if (problem.code === 'metadata.record_invalid') {
        return Object.fromEntries(
          Object.entries(problem.errors).map(([pointer, said]) => {
            const worded = (problem.rules[pointer] ?? []).map(rule)
            return [pointer, worded.length > 0 && worded.every((text) => text !== null) ? (worded as string[]) : said]
          }),
        )
      }

      const translated = problem.code !== undefined && FIELD_CODES.has(problem.code) ? known(problem) : null
      if (translated === null) return problem.errors
      return Object.fromEntries(Object.keys(problem.errors).map((pointer) => [pointer, [translated]]))
    },
  }
}
