import { useIntl } from 'react-intl'
import { ForbiddenError } from '../auth/apiFetch'
import { useFailureText } from '../documents/useFailureText'
import { useDisplayFormat } from '../i18n/displayFormat'
import { formatDate, formatMoney, formatQuantity } from '../i18n/format'
import { message, type MessageKey } from '../i18n/locale'
import type { Said } from '../i18n/useProblemTitle'
import { NOT_LOADED, type LookColumn } from '../import/match'
import { FileRefusal, type HeaderProblem } from '../inventory/openingFileApi'
import { ProblemError } from '../metadata/api'
import type { DebtPreview, DebtRow, DebtRowError, DebtSide } from './debtFileApi'

/* What the server says about a file of old debts, in the app language: it is found by the `code`, never by the server's English sentence. */

/** The earliest date the server takes for an old document. */
const EARLIEST = '2000-01-01'

const COLUMNS: Record<string, MessageKey> = {
  customer: 'form.field.customer',
  supplier: 'form.field.supplier',
  taxId: 'debtFile.column.taxId',
  amount: 'debtFile.column.amount',
  number: 'opening.debt.number',
  documentDate: 'opening.debt.documentDate',
  dueDate: 'opening.debt.dueDate',
}

/** A cell the spreadsheet could not give: the words of any file of the program. */
const CELL_ERRORS: Record<string, MessageKey> = {
  'metadata.import_cell_not_text': 'openingFile.error.notText',
  'metadata.import_cell_without_header': 'openingFile.error.noHeader',
  'metadata.import_cell_formula': 'openingFile.error.formula',
  'metadata.import_cell_error': 'openingFile.error.cellError',
  'metadata.import_cell_characters': 'openingFile.error.characters',
}

const REFUSALS: Record<string, MessageKey> = {
  'metadata.import_type_unsupported': 'openingFile.wrongType',
  'metadata.limit_exceeded': 'openingFile.tooLarge',
  'metadata.import_file_empty': 'openingFile.refusal.empty',
  'metadata.import_file_unreadable': 'openingFile.refusal.unreadable',
  'metadata.import_not_utf8': 'openingFile.refusal.notUtf8',
  'metadata.import_active_content': 'openingFile.refusal.active',
  'metadata.import_header_invalid': 'openingFile.header.intro',
  'metadata.import_rows_invalid': 'openingFile.refusal.badRows',
  'metadata.import_running': 'openingFile.refusal.running',
  'metadata.import_busy': 'openingFile.refusal.busy',
  'metadata.import_stopped': 'openingFile.refusal.stopped',
  'idempotency.in_progress': 'openingFile.refusal.inProgress',
}

const BOUNDS: Record<string, MessageKey> = {
  rows: 'openingFile.refusal.rows',
  columns: 'openingFile.refusal.columns',
  cell: 'openingFile.refusal.cell',
}

export function useDebtFileText(side: DebtSide, noOtherBlock = false, startDate = '') {
  const intl = useIntl()
  const format = useDisplayFormat()
  const failure = useFailureText()
  const text = (key: MessageKey, values?: Record<string, string | number>) => intl.formatMessage(message(key), values)
  const columnName = (field: string) => (Object.hasOwn(COLUMNS, field) ? text(COLUMNS[field]) : field)
  /** A date the server writes as 2026-12-31 is shown as the company shows dates; what a cell held is left as it was typed. */
  const day = (value: string) => (/^\d{4}-\d{2}-\d{2}$/.test(value) ? formatDate(value, format) : value)

  /** One fault of one row: what is wrong and what to do (decision 174). A code this bundle has no words for keeps the server's sentence. */
  function rowError(error: DebtRowError, row: DebtRow, preview: DebtPreview): string {
    const name = row.customerName ?? row.supplierName ?? row.name ?? '—'
    const typed = error.typed ?? ''
    const rows = (error.rows ?? []).join(', ')
    const standing = error.standing
      ? ` ${text('debtFile.error.standing', { amount: formatMoney(error.standing, preview.currency, format) })}`
      : ''
    const inFile = typed ? ` ${text('import.row.typed', { value: typed })}` : ''

    if (Object.hasOwn(CELL_ERRORS, error.code)) {
      const column = error.field ? columnName(error.field) : text('openingFile.columnNumber', { number: error.column ?? '' })
      return text(CELL_ERRORS[error.code], { column }) + inFile
    }

    switch (error.code) {
      case 'payments.opening_row_party_missing':
        return error.notLoaded?.length
          ? text(`debtFile.error.partyNotLoaded.${side}`, { columns: error.notLoaded.join(', ') })
          : text(`debtFile.error.partyMissing.${side}`)
      case 'payments.customer_not_found':
      case 'payments.supplier_not_found': {
        const byTaxId =
          error.field !== 'taxId'
            ? null
            : row.name
              ? text(`debtFile.error.noTaxIdNamed.${side}`, { name: row.name, typed })
              : text(`debtFile.error.noTaxId.${side}`, { typed })
        if (byTaxId && error.sameName?.length) {
          const parties = error.sameName.map((party) =>
            party.taxId ? text('debtFile.error.sameNameParty', { name: party.name, taxId: party.taxId }) : party.name,
          )
          return `${byTaxId} ${text('debtFile.error.sameName', { parties: parties.join('; ') })}`
        }
        const said = byTaxId
          ? `${byTaxId} ${text(`debtFile.error.loadFirst.${side}`)}`
          : text(`debtFile.error.notFound.${side}`, { typed })
        return error.nearest ? `${said} ${text('debtFile.error.nearest', { name: error.nearest })}` : said
      }
      case 'payments.opening_row_party_ambiguous':
        return text(`debtFile.error.ambiguous.${error.field === 'taxId' ? 'taxId' : 'name'}.${side}`, { typed })
      case 'payments.opening_row_tax_id_two_ways':
        return `${text('debtFile.error.taxIdTwoWays')}${inFile} ${text('debtFile.error.taxIdLostZeros', { taxIds: (error.meant ?? []).join(', ') })}`
      case 'payments.customer_not_allowed':
      case 'payments.supplier_not_allowed':
        return text(`debtFile.error.notInUse.${side}`, { name: typed || name })
      case 'payments.retail_buyer_no_debt':
        return text('debtFile.error.retailBuyer', { name: typed || name })
      case 'payments.opening_row_number_missing':
        return error.notLoaded?.length
          ? text('debtFile.error.numberNotLoaded', { columns: error.notLoaded.join(', ') })
          : text('debtFile.error.numberMissing')
      case 'payments.opening_row_date_missing':
        return text('debtFile.error.dateMissing')
      case 'payments.opening_row_date':
        return text('debtFile.error.dateUnread', { column: columnName(error.field ?? '') }) + inFile
      case 'payments.opening_row_amount':
        return text('debtFile.error.amountUnread') + inFile
      case 'payments.opening_row_amount_mark': {
        const [whole = '', fraction] = error.meant ?? []
        const column = columnName('amount')
        const said = fraction
          ? text('debtFile.error.amountMark', { column, whole, fraction: formatQuantity(fraction, format) })
          : text('debtFile.error.amountMarkWhole', { column, whole })
        return said + inFile
      }
      case 'payments.opening_row_negative': {
        // What is owed the other way has its own block on the same page, the other side's. It is not named where the page
        // has none: the member does not see it, or the country keeps no old debts of customers.
        if (noOtherBlock) return text(`debtFile.error.negative.${side}Only`) + inFile
        const page = `${text('nav.section.cash')} > ${text('nav.item.openingMoney')}`
        const block = text(side === 'customer' ? 'opening.suppliers' : 'opening.debt.title')
        return text(`debtFile.error.negative.${side}`, { page, block, advances: text('opening.advance.title') }) + inFile
      }
      case 'payments.amount_invalid':
        // Without a cell's text the fault is the sum of the supplier's rows.
        return typed ? text('debtFile.error.amountInvalid') + inFile : text('debtFile.error.sumTooLarge', { name })
      case 'payments.opening_debt_number_invalid':
        return text('refusal.payments.opening_debt_number_invalid') + inFile
      case 'payments.opening_debt_date_invalid': {
        const before = new Date(`${preview.entryDate}T00:00:00Z`)
        before.setUTCDate(before.getUTCDate() - 1)
        return text('opening.debt.documentDateWrong', {
          typed: day(typed),
          from: formatDate(EARLIEST, format),
          to: formatDate(before.toISOString().slice(0, 10), format),
        })
      }
      case 'payments.opening_debt_due_date_invalid':
        return row.filled
          ? text('debtFile.error.dueBeforeTotal', { typed: day(typed), date: day(row.documentDate ?? '') })
          : text('opening.debt.dueDateEarly', { typed: day(typed), documentDate: day(row.documentDate ?? '') })
      case 'payments.opening_debt_duplicate':
        // A total has a number the file does not show, so the row names whose total it is.
        if (rows && row.filled) return text('debtFile.error.totalTwice', { name, rows })
        if (rows) return text('debtFile.error.twice', { number: row.number ?? '', rows })
        return text(row.filled ? 'debtFile.error.totalExists' : 'debtFile.error.written', { name, number: row.number ?? '' }) + standing
      case 'payments.opening_debt_total_refused':
        return text('debtFile.error.totalRefused', { name }) + standing
      case 'payments.opening_debt_total_exists':
        return text('debtFile.error.totalExists', { name, number: preview.totalNumber ?? '' }) + standing
      case 'payments.opening_debt_total_mixed':
        return text('debtFile.error.totalMixed', { name, rows })
      case 'payments.supplier_debt_exists':
        return text('debtFile.error.supplierWritten', { name }) + standing
      default:
        return `${error.message} (${error.code})`
    }
  }

  function headerProblem({ column, header, field, problem }: HeaderProblem): string {
    if (problem === 'missing') {
      // A tax ID names a customer or a supplier as well as the name does.
      return field === side
        ? text(`debtFile.header.noParty.${side}`)
        : text('openingFile.header.missing', { name: columnName(field ?? '') })
    }
    if (problem === 'balance') return text(`debtFile.match.balance.${side}`, { name: header ?? '' })
    const key: MessageKey =
      problem === 'ambiguous'
        ? 'openingFile.header.ambiguous'
        : problem === 'repeated'
          ? 'openingFile.header.repeated'
          : 'openingFile.header.unknown'
    return text(key, { column: column ?? '', header: header ?? '' })
  }

  /** What a column of a file of debts needs said about it, where the words of every file do not fit. */
  function columnNote(column: LookColumn, chosen: string): string | null {
    if (column.problem === 'balance' && !chosen) return text(`debtFile.match.balance.${side}`, { name: column.header ?? '' })
    if (column.problem === 'not_kept' && chosen === NOT_LOADED) return text('debtFile.match.notKept')
    return null
  }

  /** A supplier gets one debt, so a second file with more of their rows is refused: said wherever the file is to be split. */
  const splitting = (said: string) => (side === 'supplier' ? `${said} ${text('debtFile.oneSupplierOneFile')}` : said)

  /** Why a check or a load failed. */
  function reason(cause: unknown): Said {
    if (cause instanceof ForbiddenError) return { text: text('journal.forbidden') }
    // A file has no date to choose: its debts are dated the start date, so the period is opened.
    if (cause instanceof ProblemError && cause.price?.code === 'identity.period_closed') {
      const said = text('debtFile.periodClosed', {
        start: formatDate(startDate, format),
        date: formatDate(cause.price.closedUntil, format),
        page: `${text('nav.section.settings')} > ${text('nav.item.company')}`,
      })
      return { ...failure(cause), text: said, screen: 'settings.company' }
    }
    if (cause instanceof FileRefusal) {
      if (cause.code === 'metadata.import_limit_exceeded') {
        const bound = cause.bound
        if (!bound || !Object.hasOwn(BOUNDS, bound.name)) return { text: text('openingFile.refusal.unpacked') }
        const over = text(BOUNDS[bound.name], { max: formatQuantity(String(bound.max), format) })
        return { text: bound.name === 'rows' ? splitting(over) : over }
      }
      if (cause.code && Object.hasOwn(REFUSALS, cause.code)) {
        const said = text(REFUSALS[cause.code])
        return { text: cause.code === 'metadata.limit_exceeded' ? splitting(said) : said }
      }
    }
    return failure(cause)
  }

  return { text, reason, rowError, headerProblem, columnNote }
}
