import { useIntl } from 'react-intl'
import { holderList } from '../catalog/articles'
import en from '../locales/en.json'
import { message, type MessageKey } from '../i18n/locale'
import { useDisplayFormat } from '../i18n/displayFormat'
import { formatDate } from '../i18n/format'
import { holderText } from '../i18n/holderText'
import { referenceOf } from '../i18n/useProblemTitle'
import { ForbiddenError } from '../auth/apiFetch'
import { plainReason } from '../i18n/plainReason'
import { ProblemError, type UnitUse } from './api'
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
  'catalog.article_taken',
  'parties.tax_id_invalid',
  'parties.tax_id_taken',
  'parties.tax_id_taken_customer',
  'parties.tax_id_taken_inactive_customer',
  'parties.tax_id_taken_supplier',
  'parties.tax_id_taken_inactive_supplier',
  'parties.add_only_field',
  'numbering.code_series_disabled',
  'numbering.series_busy',
  'catalog.code_series_exhausted',
])

/** The words for each kind of document that keeps a product's unit; `removable` where its line can be taken off. */
const UNIT_USES: Record<string, { name: MessageKey; removable: boolean }> = {
  count_draft: { name: 'unitUse.count_draft', removable: true },
  receipt_draft: { name: 'unitUse.receipt_draft', removable: true },
  transfer_draft: { name: 'unitUse.transfer_draft', removable: true },
  order: { name: 'unitUse.order', removable: true },
  count: { name: 'unitUse.count', removable: false },
  stock: { name: 'unitUse.stock', removable: false },
  sale: { name: 'unitUse.sale', removable: false },
}

/**
 * A refusal on the record page, or on the picker's new record, in the app language, found by the problem's stable `code`; a 403 is found by its code too
 * A code with no `record.refusal.*` message, or a failure with no code at all, reads as the server worded it. The messages
 * beside the inputs of `metadata.record_invalid` are worded by each broken rule; a rule this bundle does not know keeps the server's.
 */
export function useRecordRefusal(): { text: (cause: unknown) => string; fields: (problem: ProblemError) => FieldErrors } {
  const intl = useIntl()
  const format = useDisplayFormat()
  /** Every document that keeps the unit, and what to do (decision 174); null where the server lists none or a kind unknown here. */
  const unitInUse = (uses: UnitUse[]): string | null => {
    if (!uses.every((use) => Object.hasOwn(UNIT_USES, use.kind))) return null
    const list = uses
      .map(({ kind, documents, more }) => {
        const named = documents
          .map(({ number, date, warehouse, marked }) => {
            const about = [!number && warehouse, marked && intl.formatMessage(message('journal.legend.marked'))].filter(Boolean).join(', ')
            return [number ?? (date && formatDate(date, format)), about && `(${about})`].filter(Boolean).join(' ')
          })
          .filter(Boolean)
          .join(', ')
        const name = intl.formatMessage(message(UNIT_USES[kind].name))
        if (!named) return name
        return `${name}: ${named}${more ? ` ${intl.formatMessage(message('unitUse.more'))}` : ''}`
      })
      .join('; ')
    const removable = uses.every((use) => UNIT_USES[use.kind].removable)
    // Some are not the member's to see: no “there” to send them to, so they are told to ask, at once and not at the next try.
    const remove = uses.every((use) => use.documents.length > 0 && !use.unseen) ? 'unitUse.removeThere' : 'unitUse.removeUnseen'
    return [
      intl.formatMessage(message('unitUse.lead'), { list }),
      intl.formatMessage(message(removable ? remove : 'unitUse.newProduct')),
    ].join(' ')
  }
  const known = (cause: unknown): string | null => {
    if (!(cause instanceof ProblemError || cause instanceof ForbiddenError) || cause.code === undefined) return null
    const taken = cause instanceof ProblemError ? holderText(intl, cause) : null
    if (taken !== null) return taken
    const used = cause instanceof ProblemError && cause.unitUses ? unitInUse(cause.unitUses) : null
    if (used !== null) return used
    const key = `record.refusal.${cause.code}`
    if (!Object.hasOwn(en, key)) return null
    // The server leaves the products out for a member who may not read them: then nobody is named.
    if (cause.code === 'catalog.article_taken') {
      const taken = cause instanceof ProblemError ? cause.sameArticle : undefined
      return taken
        ? intl.formatMessage(message(key as MessageKey), { article: taken.article, products: holderList(intl, taken.products, taken.total) })
        : intl.formatMessage(message('product.article.takenUnnamed'))
    }
    // A sentence that names the party is not said without the name: the server's own is.
    const party = cause instanceof ProblemError ? cause.party : undefined
    if (cause.code.startsWith('parties.tax_id_taken_') && party === undefined) return null
    return intl.formatMessage(message(key as MessageKey), { party })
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
      return plainReason(intl, cause) + referenceOf(cause)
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
