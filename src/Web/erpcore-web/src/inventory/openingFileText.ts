import { useIntl } from 'react-intl'
import { useDisplayFormat } from '../i18n/displayFormat'
import { formatQuantity } from '../i18n/format'
import { message, type MessageKey } from '../i18n/locale'
import type { Said } from '../i18n/useProblemTitle'
import { FileRefusal, type HeaderProblem, type OpeningRowError } from './openingFileApi'
import { useInventoryFailure } from './useInventoryFailure'
import { useVatWords } from '../sales/useVatWords'

/* What the server says about a file, in the app language: it is found by the `code`, never by the server's English sentence. */

const COLUMNS: Record<string, MessageKey> = {
  warehouse: 'openingFile.column.warehouse',
  code: 'openingFile.column.code',
  quantity: 'openingFile.column.quantity',
  unitCost: 'openingFile.column.unitCost',
  name: 'openingFile.column.name',
  characteristic: 'series.label',
}

const ROW_ERRORS: Record<string, MessageKey> = {
  'inventory.opening_row_warehouse': 'openingFile.error.warehouse',
  'inventory.opening_row_warehouse_name': 'openingFile.error.warehouseName',
  'inventory.opening_row_product': 'openingFile.error.product',
  'inventory.opening_row_service': 'openingFile.error.service',
  'inventory.opening_row_required': 'openingFile.error.required',
  'inventory.opening_row_number': 'openingFile.error.number',
  'inventory.opening_row_amount_mark': 'openingFile.error.amountMark',
  'inventory.opening_row_negative': 'openingFile.error.negative',
  'inventory.opening_row_range': 'openingFile.error.range',
  'inventory.opening_row_cost': 'openingFile.error.cost',
  'inventory.opening_row_characteristic_required': 'openingFile.error.seriesRequired',
  'inventory.opening_row_characteristic_off': 'openingFile.error.seriesOff',
  'inventory.opening_row_characteristic_not_tracked': 'openingFile.error.seriesNotTracked',
  'catalog.characteristic_inactive': 'series.switchedOff',
  'catalog.characteristic_invalid': 'openingFile.error.seriesInvalid',
  'metadata.import_duplicate_row': 'openingFile.error.duplicate',
  'metadata.import_cell_not_text': 'openingFile.error.notText',
  'metadata.import_code_two_ways': 'openingFile.error.codeTwoWays',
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

export function useOpeningFileText() {
  const intl = useIntl()
  const format = useDisplayFormat()
  const failure = useInventoryFailure()
  const words = useVatWords()
  const text = (key: MessageKey, values?: Record<string, string | number>) => intl.formatMessage(message(words(key)), values)
  const columnName = (field: string | null | undefined) =>
    field && Object.hasOwn(COLUMNS, field) ? text(COLUMNS[field]) : (field ?? '')

  /** One fault of one row. A code this bundle has no words for keeps the server's sentence and the code. */
  function rowError(error: OpeningRowError, series?: string | null): string {
    if (!Object.hasOwn(ROW_ERRORS, error.code)) return `${error.message} (${error.code})`
    const mark = error.code === 'inventory.opening_row_amount_mark'
    const [whole = '', fraction = ''] = mark ? (error.meant ?? []) : []
    // Two rows of one series repeat one another, not two rows of the product.
    const key =
      series && error.code === 'metadata.import_duplicate_row'
        ? 'openingFile.error.duplicateSeries'
        : // With no warehouse to name, the row says to add one.
          error.code === 'inventory.opening_row_warehouse' && !error.warehouses?.length
          ? 'openingFile.error.noWarehouse'
          : // Who may not see the cost is not told what to write in its place.
            mark && !whole
            ? 'openingFile.error.amountMarkHidden'
            : ROW_ERRORS[error.code]
    const said = text(key, {
      whole,
      fraction: fraction && formatQuantity(fraction, format),
      warehouses: (error.warehouses ?? []).join(', '),
      series: series ?? '',
      column: error.field ? columnName(error.field) : text('openingFile.columnNumber', { number: error.column ?? '' }),
      rows: (error.rows ?? []).join(', '),
    })
    // A number that is a code as it stands may be that one too.
    const codes = mark ? [] : [...(error.code === 'metadata.import_code_two_ways' && error.typed ? [error.typed] : []), ...(error.meant ?? [])]
    return [
      said,
      ...(error.typed ? [text('import.row.typed', { value: error.typed })] : []),
      ...(codes.length ? [text('import.row.lostZeros', { codes: codes.join(', ') })] : []),
    ].join(' ')
  }

  function headerProblem({ column, header, field, problem }: HeaderProblem): string {
    if (problem === 'missing') return text('openingFile.header.missing', { name: columnName(field) })
    const key: MessageKey =
      problem === 'ambiguous'
        ? 'openingFile.header.ambiguous'
        : problem === 'repeated'
          ? 'openingFile.header.repeated'
          : 'openingFile.header.unknown'
    return text(key, { column: column ?? '', header: header ?? '' })
  }

  /** Why a check or a load failed. */
  function reason(cause: unknown): Said {
    if (cause instanceof FileRefusal) {
      if (cause.code === 'metadata.import_limit_exceeded') {
        const bound = cause.bound
        return bound && Object.hasOwn(BOUNDS, bound.name)
          ? { text: text(BOUNDS[bound.name], { max: formatQuantity(String(bound.max), format) }) }
          : { text: text('openingFile.refusal.unpacked') }
      }
      if (cause.code && Object.hasOwn(REFUSALS, cause.code)) return { text: text(REFUSALS[cause.code]) }
    }
    return failure(cause)
  }

  return { reason, rowError, headerProblem }
}
