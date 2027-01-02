import { useIntl } from 'react-intl'
import { DecimalInput } from '../../documents/DecimalInput'
import { showTyped } from '../../documents/draft'
import type { useLineTable } from '../../documents/LineTable'
import { ReferenceSelect } from '../../documents/ReferenceSelect'
import { useDisplayFormat } from '../../i18n/displayFormat'
import { message, type MessageKey } from '../../i18n/locale'
import { unitName } from '../unitName'
import { cellKey, skipsZero, type Current, type PriceRow } from './grid'

/**
 * The products of a price setting document: per price type the price in force on the document date beside the new one. A
 * document that is no longer a draft shows what it set, one column per price type.
 */
export function PriceTable({
  table,
  rows,
  numbers,
  listIds,
  listName,
  current,
  readOnly,
  settled,
  zeroPricesOff,
  invalid,
  refused,
  onProduct,
  onPrice,
}: {
  table: ReturnType<typeof useLineTable>
  /** The rows drawn: one page of the document, or of what a search found. */
  rows: PriceRow[]
  /** Each row's number in the document, which no page or search changes. */
  numbers: ReadonlyMap<string, number>
  listIds: string[]
  listName: (id: string) => string
  current: Current
  readOnly: boolean
  /** Posted or unposted: there is no current price to compare with. */
  settled: boolean
  zeroPricesOff: boolean
  /** The ids of the faults asked about, as `rowFaults` names them. */
  invalid: ReadonlySet<string>
  /** The keys of the rows a refusal names. */
  refused: ReadonlySet<string>
  onProduct: (key: string, productId: string, name: string, unit: string, code?: string) => void
  onPrice: (key: string, listId: string, value: string) => void
}) {
  const intl = useIntl()
  const t = (key: MessageKey, values?: Record<string, string | number>) => intl.formatMessage(message(key), values)
  const format = useDisplayFormat()
  const show = (value: string) => showTyped(value, format)
  const missing = t('sales.missing')
  const head = (key: MessageKey, className?: string) => (
    <th rowSpan={settled ? 1 : 2} className={className}>
      {t(key)}
    </th>
  )

  const nowOf = (row: PriceRow, listId: string) => {
    if (row.productId === '') return missing
    const value = current[cellKey(row.productId, listId)]
    // Not read yet is not "no price".
    return value === undefined ? '…' : value === null ? missing : show(value)
  }

  return (
    <table className="document-lines price-lines" data-cards {...table.tableProps}>
      <thead>
        <tr>
          {head('form.line.no')}
          {head('form.line.product')}
          {head('form.line.unit')}
          {listIds.map((listId) => (
            <th key={listId} colSpan={settled ? 1 : 2} className="amount">
              {listName(listId)}
            </th>
          ))}
        </tr>
        {!settled && (
          <tr>
            {listIds.flatMap((listId) => [
              <th key={`${listId}:now`} className="amount">
                {t('priceSetting.current')}
              </th>,
              <th key={`${listId}:new`} className="amount">
                {t('priceSetting.new')}
              </th>,
            ])}
          </tr>
        )}
      </thead>
      <tbody>
        {rows.map((row) => {
          const n = numbers.get(row.key) ?? 0
          return (
            <tr
              key={row.key}
              // A posted document's rows are not walked with the keys, but a refusal still goes to one.
              {...(readOnly ? { 'data-line': row.key, tabIndex: -1 } : table.rowProps(row.key))}
              data-refused={refused.has(row.key) || undefined}
            >
              <td data-card="index">{n}</td>
              <td data-card="title" data-label={t('form.line.product')}>
                {readOnly ? (
                  row.name
                ) : (
                  <ReferenceSelect
                    entity="product"
                    forLine
                    stockAt={{ warehouseId: null }}
                    ariaLabel={t('priceSetting.product.row', { n })}
                    value={row.productId}
                    label={row.name}
                    onChange={(productId, name, chosen) => onProduct(row.key, productId, name, chosen?.unitCode ?? '', chosen?.code)}
                  />
                )}
              </td>
              <td data-price="unit" data-label={t('form.line.unit')}>{row.unit ? unitName(intl, row.unit) : missing}</td>
              {listIds.flatMap((listId) => {
                const value = row.cells[listId] ?? ''
                const skipped = value.trim() !== '' && skipsZero(value, zeroPricesOff)
                const label = t(settled ? 'priceSetting.cell.set' : 'priceSetting.cell.new', {
                  list: listName(listId),
                  n,
                })
                const cell = (
                  <td key={`${listId}:new`} data-list={listId} data-price={settled ? undefined : 'new'} className="amount" data-label={settled ? listName(listId) : t('priceSetting.card.new', { list: listName(listId) })}>
                    {readOnly ? (
                      value === '' ? (
                        missing
                      ) : (
                        show(value)
                      )
                    ) : (
                      <DecimalInput
                        label={label}
                        value={value}
                        invalid={invalid.has(cellKey(row.key, listId))}
                        show={show}
                        onChange={(typed) => onPrice(row.key, listId, typed)}
                      />
                    )}
                    {skipped && (
                      <small className="field-note">{t(settled ? 'priceSetting.zero.skipped' : 'priceSetting.zero.skips')}</small>
                    )}
                  </td>
                )
                return settled
                  ? [cell]
                  : [
                      <td
                        key={`${listId}:now`}
                        data-price="now"
                        className="amount muted"
                        data-label={t('priceSetting.card.current', { list: listName(listId) })}
                      >
                        {nowOf(row, listId)}
                      </td>,
                      cell,
                    ]
              })}
            </tr>
          )
        })}
      </tbody>
    </table>
  )
}
