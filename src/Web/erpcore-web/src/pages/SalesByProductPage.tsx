import { useIntl } from 'react-intl'
import { unitName } from '../catalog/unitName'
import { useDisplayFormat } from '../i18n/displayFormat'
import { formatTrimmedQuantity } from '../i18n/format'
import { message, type MessageKey } from '../i18n/locale'
import { amount, getProductSales, productSalesExportLink, type ProductSalesReport } from '../reporting/api'
import { ProductReportFrame } from '../reporting/ProductReportFrame'
import { useProductReport } from '../reporting/useProductReport'

/** Marks between words that are data, not text to translate. */
const DASH = '—'
const COMMA = ', '
const SPACE = ' '
const joined = (mark: string, word: string) => `${mark}${word}`

/**
 * Sales by product (ERPCO-601, reports PR 4a): what each product sold in a shop or in all, returns and credit notes taken off.
 * With VAT in the report the amount is the one without it, followed by the VAT and the total with it.
 */
export function SalesByProductPage() {
  const intl = useIntl()
  const t = (key: MessageKey) => intl.formatMessage(message(key))
  const format = useDisplayFormat()
  const state = useProductReport<ProductSalesReport>(getProductSales)

  const money = (value: string | null) => (value === null ? DASH : amount(value, format))
  const unit = (code: string | null) => (code ? unitName(intl, code) : '')
  const figure = (value: string | null) => (value === null ? DASH : formatTrimmedQuantity(value, format))
  const negative = (value: string | null) => (value?.startsWith('-') ? 'negative' : undefined)

  return (
    <ProductReportFrame title={t('nav.item.salesByProduct')} state={state} exportLink={productSalesExportLink}>
      {({ currency, showVat, totals }, rows, totalLabel) => (
        // The roles keep the table a table where the phone rules lay its lines out as cards.
        <table role="table" data-cards className="product-report">
          <thead role="rowgroup">
            <tr role="row">
              <th role="columnheader" data-card="title">
                {t('reports.column.product')}
              </th>
              <th role="columnheader" className="text">
                {t('reports.column.code')}
              </th>
              <th role="columnheader" className="text">
                {t('reports.column.unit')}
              </th>
              <th role="columnheader">{t('reports.column.quantity')}</th>
              <th role="columnheader" data-card="aside">
                {t(showVat ? 'reports.column.amountWithoutVat' : 'reports.column.amount')}
                <span className="on-phone">{joined(COMMA, currency)}</span>
              </th>
              {showVat && <th role="columnheader">{t('reports.column.vat')}</th>}
              {showVat && <th role="columnheader">{t('reports.column.gross')}</th>}
            </tr>
          </thead>
          <tbody role="rowgroup">
            {rows.map((row) => {
              // Without VAT in the report what the documents show is the only amount.
              const main = showVat ? row.net : row.gross
              return (
                <tr key={row.productId} role="row">
                  <td role="cell" data-card="title">
                    {row.name}
                  </td>
                  <td role="cell" data-label="" className="text">
                    {row.code}
                  </td>
                  {/* On a phone the unit is said with the quantity. */}
                  <td role="cell" data-label="" data-empty className="text">
                    {unit(row.unit)}
                  </td>
                  <td role="cell" data-label="" className={negative(row.quantity)}>
                    {figure(row.quantity)}
                    <span className="on-phone">{joined(SPACE, unit(row.unit))}</span>
                  </td>
                  <td role="cell" data-card="aside" className={negative(main)}>
                    {money(main)}
                  </td>
                  {showVat && (
                    <td role="cell" data-label={t('reports.column.vat')} className={negative(row.vat)}>
                      {money(row.vat)}
                    </td>
                  )}
                  {showVat && (
                    <td role="cell" data-label={t('reports.column.gross')} className={negative(row.gross)}>
                      {money(row.gross)}
                    </td>
                  )}
                </tr>
              )
            })}
          </tbody>
          <tfoot role="rowgroup">
            <tr role="row" className="total">
              <td role="cell" data-card="title">
                {totalLabel}
              </td>
              <td role="cell" data-label="" data-empty />
              <td role="cell" data-label="" data-empty className="text">
                {unit(totals.unit)}
              </td>
              <td role="cell" data-label="" data-empty className={negative(totals.quantity)}>
                {figure(totals.quantity)}
              </td>
              <td role="cell" data-card="aside" className={negative(showVat ? totals.net : totals.gross)}>
                {money(showVat ? totals.net : totals.gross)}
                <span className="on-phone">{joined(SPACE, currency)}</span>
              </td>
              {showVat && (
                <td role="cell" data-label={t('reports.column.vat')} className={negative(totals.vat)}>
                  {money(totals.vat)}
                </td>
              )}
              {showVat && (
                <td role="cell" data-label={t('reports.column.gross')} className={negative(totals.gross)}>
                  {money(totals.gross)}
                </td>
              )}
            </tr>
          </tfoot>
        </table>
      )}
    </ProductReportFrame>
  )
}
