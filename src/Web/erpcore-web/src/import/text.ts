import { useIntl } from 'react-intl'
import { wasNotSent } from '../auth/apiFetch'
import { SessionError } from '../auth/sessionHold'
import { holderList } from '../catalog/articles'
import en from '../locales/en.json'
import { useDisplayFormat } from '../i18n/displayFormat'
import { formatQuantity } from '../i18n/format'
import { message, type MessageKey } from '../i18n/locale'
import { pick } from '../metadata/fields'
import type { EntityDefinition } from '../metadata/types'
import { useRecordRefusal } from '../metadata/useRecordRefusal'
import { ImportRefusal, type HeaderProblem, type ImportEntity, type ImportRow, type ImportRowError } from './api'

/* What the server says about a file, in the app language: it is found by the `code`, never by the server's English sentence. */

const ROW_ERRORS: Record<string, MessageKey> = {
  'catalog.article_invalid': 'import.row.article',
  'catalog.vat_rate_no_default': 'import.row.noDefaultRate',
  'catalog.kind_tracks_characteristic': 'import.row.seriesService',
  'catalog.series_mark_unchanged': 'import.row.seriesUnchanged',
  'inventory.characteristics_off': 'import.row.seriesOff',
  'parties.exists_as_supplier': 'import.row.existsAsSupplier',
  'parties.exists_as_customer': 'import.row.existsAsCustomer',
  'parties.match_ambiguous': 'import.row.matchAmbiguous',
  'metadata.import_option_ambiguous': 'import.row.optionAmbiguous',
  'metadata.import_cell_not_text': 'import.row.notText',
  'metadata.import_cell_without_header': 'import.row.noHeader',
  'metadata.import_cell_formula': 'import.row.formula',
  'metadata.import_cell_error': 'import.row.cellError',
  'metadata.import_cell_characters': 'import.row.characters',
}

const REFUSALS: Record<string, MessageKey> = {
  'metadata.import_type_unsupported': 'import.refusal.type',
  'metadata.import_file_unreadable': 'import.refusal.type',
  'metadata.import_active_content': 'import.refusal.type',
  'metadata.import_not_utf8': 'import.refusal.notUtf8',
  'metadata.import_file_empty': 'import.refusal.empty',
  'metadata.limit_exceeded': 'import.refusal.tooLarge',
  'metadata.import_busy': 'import.refusal.busy',
  // Reaches this map from a check only: a load that stopped has its own screen.
  'metadata.import_stopped': 'import.refusal.stopped',
}

const BOUNDS: Record<string, MessageKey> = {
  rows: 'import.refusal.rows',
  columns: 'import.refusal.columns',
  cell: 'import.refusal.cell',
}

const HEADERS: Record<string, MessageKey> = {
  unknown: 'import.header.unknown',
  repeated: 'import.header.repeated',
  missing: 'import.header.missing',
  unsupported: 'import.header.unsupported',
  ambiguous: 'import.header.ambiguous',
}

/** One reason of a row: the column it is about, where it is about one, and what is wrong. */
export type Reason = { column: string | null; text: string; warning?: true }

/* Fields only a file has, so the definition does not name them: the card has a switch of its own for each. */
const FILE_ONLY: Record<string, MessageKey> = { kept_by_series: 'series.mark' }

/* What a yes-or-no cell may hold; the file is read in every language of the app. */
const YES_NO: Record<string, MessageKey> = { yes: 'journal.confirm.yes', no: 'journal.confirm.no' }

/* A VAT rate is no list of the definition, so the server says what was written and the screen says which rates there are. */
const RATE_ERRORS = new Set(['catalog.vat_rate_invalid', 'catalog.vat_rate_disabled'])

export function useImportText(entity: ImportEntity, definition: EntityDefinition, rateCodes: string[] = []) {
  const intl = useIntl()
  const locale = intl.locale.split('-')[0]
  const format = useDisplayFormat()
  const refusal = useRecordRefusal()
  const text = (key: MessageKey, values?: Record<string, string | number>) => intl.formatMessage(message(key), values)

  /** The field's label, as the list and the template name it. */
  const columnName = (field: string) => {
    const found = definition.fields.find((candidate) => candidate.name === field)
    if (found) return pick(found.label, locale)
    return Object.hasOwn(FILE_ONLY, field) ? text(FILE_ONLY[field]) : field
  }

  /** What the cell holds and what it may hold, for a value that is none of its field's choices. */
  function choices(error: ImportRowError): string[] {
    // A tax ID with too few digits stands in its own column of the row, and the sentence counts its digits.
    const typed = error.typed && !error.needs && error.code !== 'metadata.import_two_names' ? [text('import.row.typed', { value: error.typed })] : []
    // A rate is written by its code, never by its name on the screen.
    const rate = RATE_ERRORS.has(error.code)
    const allowed = rate ? rateCodes : (error.allowed ?? [])
    if (allowed.length === 0) return typed
    const options = rate ? [] : (definition.fields.find((field) => field.name === error.field)?.options ?? [])
    const names = allowed.map((value) => {
      const option = options.find((candidate) => candidate.value === value)
      if (option) return pick(option.label, locale)
      return !rate && options.length === 0 && Object.hasOwn(YES_NO, value) ? text(YES_NO[value]) : value
    })
    return [...typed, text('import.row.allowed', { values: names.join(', ') })]
  }

  /** A code this bundle has no words for keeps the server's sentence and the code. */
  function errorText(error: ImportRowError, own: number, warning: boolean, loaded: boolean): string {
    const unworded = `${error.message} (${error.code})`
    if (error.code === 'metadata.import_duplicate_row') {
      const others = (error.rows ?? []).filter((row) => row !== own)
      return text(`import.row.duplicate.${entity}`, { rows: (others.length > 0 ? others : (error.rows ?? [])).join(', ') })
    }
    if (error.code === 'metadata.import_tax_id_needed') {
      return text('import.row.taxIdNeeded', { rows: (error.rows ?? []).join(', ') })
    }
    if (error.code === 'metadata.import_two_names') {
      return text('import.row.twoNames', {
        taxId: error.typed ?? '',
        names: (error.meant ?? []).join('; '),
        rows: [own, ...(error.rows ?? [])].sort((a, b) => a - b).join(', '),
      })
    }
    if (error.code === 'metadata.import_amount_mark') {
      // The words of a money box of a form, with the fraction in the company's decimal mark.
      const [whole = '', fraction] = error.meant ?? []
      const typed = error.typed ?? ''
      return fraction
        ? text('record.amountMark', { typed, whole, fraction: formatQuantity(fraction, format) })
        : text('record.amountMarkWhole', { typed, whole })
    }
    if (error.code === 'metadata.import_cell_digits' && error.typed && error.needs) {
      return text('import.row.digits', { has: error.typed.length, needs: error.needs })
    }
    if (error.code === 'metadata.import_text_digits' && error.typed && error.needs) {
      return text('import.row.digitsText', { has: error.typed.length, needs: error.needs })
    }
    if (error.code === 'parties.separate_card' && error.card && entity !== 'product') {
      const { name, phone, writtenOtherwise } = error.card
      const found = phone
        ? text(`import.row.otherCard.${entity}`, { name, phone })
        : text(`import.row.otherCardNoPhone.${entity}`, { name })
      const said = `${found} ${text(`import.row.${loaded ? 'separateMade' : 'separate'}.${entity}`)}`
      // Cards are told apart by the phone as it is written, so the role alone would not keep one card.
      return !loaded && phone && writtenOtherwise ? `${said} ${text('import.row.phoneAsCard', { phone })}` : said
    }
    if (error.code === 'parties.own_card_phone' && error.card?.phone && entity !== 'product') {
      const { name, phone } = error.card
      return `${text(`import.row.ownCard.${entity}`, { name, phone })} ${text(`import.row.${loaded ? 'separateMade' : 'ownSeparate'}.${entity}`)}`
    }
    if (error.code === 'metadata.record_invalid') {
      const worded = (error.rules ?? []).map(({ rule, max, precision }) => {
        const key = `record.rule.${rule}`
        return Object.hasOwn(en, key) ? text(key as MessageKey, { max: max ?? '', precision: precision ?? '' }) : null
      })
      return worded.length > 0 && worded.every((said) => said !== null) ? worded.join(' ') : unworded
    }
    if (error.code === 'catalog.article_taken' && error.products) {
      const products = holderList(intl, error.products, error.total ?? error.products.length)
      // A refused row also says which article and what to do; a warned one is loaded as it is.
      return warning
        ? text('import.row.articleTaken', { products })
        : text('import.row.articleRefused', { article: error.article ?? '', products })
    }
    if (error.code === 'catalog.article_in_file') {
      const named = (error.rows ?? []).filter((row) => row !== own)
      // The server names the first rows and counts them all: a filler article may stand on every row.
      const more = (error.total ?? named.length) - named.length
      const rows = [...named, ...(more > 0 ? [intl.formatMessage(message('product.article.more'), { count: more })] : [])].join(', ')
      return warning
        ? text('import.row.articleInFile', { rows })
        : text('import.row.articleInFileRefused', { article: error.article ?? '', rows })
    }
    if (error.code === 'parties.match_ambiguous' && entity === 'supplier') return text('import.row.matchAmbiguousSupplier')
    if (Object.hasOwn(ROW_ERRORS, error.code)) return text(ROW_ERRORS[error.code])
    const key = `record.refusal.${error.code}`
    return Object.hasOwn(en, key) ? text(key as MessageKey) : unworded
  }

  const reason = (error: ImportRowError, own: number, warning = false, loaded = false): Reason => ({
    column: error.field
      ? columnName(error.field)
      : error.column
        ? text('import.columnNumber', { number: error.column })
        : null,
    text: [errorText(error, own, warning, loaded), ...choices(error)].join(' '),
    ...(warning ? { warning: true as const } : {}),
  })

  /** Why a row is bad, or why it is left as it is, and what to look at in one that is loaded. */
  function reasons(row: ImportRow): Reason[] {
    const repeats: Reason[] =
      row.repeats && entity !== 'product'
        ? [{ column: null, text: intl.formatMessage(message(`import.row.repeats.${entity}`), { count: row.repeats }) }]
        : []
    const warnings = [
      ...repeats,
      ...(row.warnings ?? []).map((error) => reason(error, row.number, true, row.outcome === 'created')),
    ]
    if (row.errors.length > 0) return [...row.errors.map((error) => reason(error, row.number)), ...warnings]

    if (!row.existing) return warnings
    const joins = entity !== 'product' && (row.outcome === 'role' || row.outcome === 'roleAdded')
    const known = joins
      ? text(`import.${row.outcome === 'role' ? 'role' : 'roleAdded'}.${entity}`, { name: row.existingName ?? row.name ?? '' })
      : text(entity === 'product' || row.key ? `import.existing.${entity}` : `import.existing.${entity}ByName`)
    const said = [known]
    if (row.existing.markedForDeletion) said.push(text('import.existing.marked'))
    if (!row.existing.isActive) said.push(text('import.existing.inactive'))
    return [...said.map((words): Reason => ({ column: null, text: words })), ...warnings]
  }

  function headerProblem({ column, header, field, problem }: HeaderProblem): string {
    const name = header || (field ? columnName(field) : text('import.columnNumber', { number: column ?? '' }))
    return text(Object.hasOwn(HEADERS, problem) ? HEADERS[problem] : 'import.header.unknown', { name })
  }

  /** Why a check or a load was refused as a whole; one line for each thing wrong. */
  function refused(cause: unknown): string[] {
    // The session check's own sentences, and the browser's when it got no answer, are English and for nobody to read.
    if (cause instanceof SessionError || wasNotSent(cause)) return [text('problem.generic')]
    if (cause instanceof ImportRefusal) {
      if (cause.code === 'metadata.import_header_invalid' && cause.columns.length > 0) return cause.columns.map(headerProblem)
      if (cause.code === 'metadata.import_running') return [text(`import.refusal.running.${entity}`)]
      if (cause.code === 'metadata.import_limit_exceeded') {
        const bound = cause.bound
        return bound && Object.hasOwn(BOUNDS, bound.name)
          ? [text(BOUNDS[bound.name], { max: formatQuantity(String(bound.max), format) })]
          : [text('import.refusal.unpacked')]
      }
      if (cause.code && Object.hasOwn(REFUSALS, cause.code)) return [text(REFUSALS[cause.code])]
    }
    return [refusal.text(cause)]
  }

  /** The words of a field's choice, as the list and the form name it. */
  const optionName = (field: string, value: string) => {
    const option = definition.fields.find((candidate) => candidate.name === field)?.options?.find((candidate) => candidate.value === value)
    return option ? pick(option.label, locale) : value
  }

  return { columnName, optionName, reasons, refused }
}
