import { useEffect, useState } from 'react'
import { useIntl } from 'react-intl'
import { unitName } from '../catalog/unitName'
import { useWindowState } from '../components/windowContext'
import { useDisplayFormat } from '../i18n/displayFormat'
import { formatTrimmedQuantity } from '../i18n/format'
import { message, type MessageKey } from '../i18n/locale'
import { getJson, type PriceList } from '../journal/api'
import { amount, getIncomeReport, incomeExportLink, type IncomeReport } from '../reporting/api'
import { ProductReportFrame } from '../reporting/ProductReportFrame'
import { useProductReport } from '../reporting/useProductReport'

/** Marks between words that are data, not text to translate. */
const DASH = '—'
const COMMA = ', '
const SPACE = ' '
const joined = (mark: string, word: string) => `${mark}${word}`

/**
 * Income by product (ERPCO-601, reports PR 4a): what each product sold for, less its booked cost or less a price list's prices on
 * the days of sale.
 */
export function IncomeByProductPage() {
  const intl = useIntl()
  const t = (key: MessageKey, values?: Record<string, string | number>) => intl.formatMessage(message(key), values)
  const format = useDisplayFormat()
  const [priceListId, setPriceListId] = useState('')
  const [priceLists, setPriceLists] = useState<PriceList[]>([])
  const state = useProductReport<IncomeReport>(getIncomeReport, { priceListId })
  const { visit } = useWindowState()
  const { report } = state
  // The company's currency, as a report says it. Kept: there is no report while the next one is read.
  const [currency, setCurrency] = useState('')
  if (report && report.currency !== currency) setCurrency(report.currency)
  // The server refuses a list in another currency, so none is offered.
  const offered = priceLists.filter((list) => list.currency === currency)

  useEffect(() => {
    const abort = new AbortController()
    // Without the right to read the catalog there is no list to compare with: the booked cost stays.
    getJson<PriceList[]>('/api/catalog/price-lists', abort.signal).then(
      (lists) => !abort.signal.aborted && setPriceLists(lists),
      () => undefined,
    )
    return () => abort.abort()
  }, [visit])

  const money = (value: string) => amount(value, format)
  const unit = (code: string | null) => (code ? unitName(intl, code) : '')
  const figure = (value: string | null) => (value === null ? DASH : formatTrimmedQuantity(value, format))
  const negative = (value: string | null) => (value?.startsWith('-') ? 'negative' : undefined)

  return (
    <ProductReportFrame
      title={t('nav.item.incomeByProduct')}
      state={state}
      exportLink={incomeExportLink}
      chosen={report ? t('reports.income.comparedWith', { p: report.priceListName ?? t('reports.income.cost') }) : undefined}
      formula={report ? t(report.priceListId ? 'reports.income.formulaList' : 'reports.income.formulaCost') : undefined}
      filter={
        <label>
          {t('reports.income.compare')}
          <select value={priceListId} onChange={(event) => setPriceListId(event.target.value)}>
            <optgroup label={t('reports.income.actual')}>
              <option value="">{t('reports.income.cost')}</option>
            </optgroup>
            {offered.length > 0 && (
              <optgroup label={t('reports.income.priceLists')}>
                {offered.map((list) => (
                  <option key={list.id} value={list.id}>
                    {list.name}
                  </option>
                ))}
              </optgroup>
            )}
          </select>
        </label>
      }
    >
      {({ currency, totals }, rows, totalLabel) => (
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
              <th role="columnheader">{t('reports.column.salesAmount')}</th>
              <th role="columnheader">{t('reports.column.costAmount')}</th>
              <th role="columnheader" data-card="aside">
                {t('reports.column.income')}
                <span className="on-phone">{joined(COMMA, currency)}</span>
              </th>
            </tr>
          </thead>
          <tbody role="rowgroup">
            {rows.map((row) => (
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
                <td role="cell" data-label={t('reports.column.salesAmount')} className={negative(row.sales)}>
                  {money(row.sales)}
                </td>
                <td
                  role="cell"
                  data-label={t('reports.column.costAmount')}
                  data-empty={row.cost === null || undefined}
                  className={negative(row.cost)}
                >
                  {row.cost !== null ? money(row.cost) : row.noPrice ? <em>{t('reports.income.noPrice')}</em> : DASH}
                </td>
                <td role="cell" data-card="aside" className={negative(row.income)}>
                  {row.income !== null ? (
                    money(row.income)
                  ) : (
                    <>
                      <span className="off-phone">{DASH}</span>
                      <em className="on-phone">{t('reports.income.noPrice')}</em>
                    </>
                  )}
                </td>
              </tr>
            ))}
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
              <td role="cell" data-label={t('reports.column.salesAmount')} className={negative(totals.sales)}>
                {money(totals.sales)}
              </td>
              <td role="cell" data-label={t('reports.column.costAmount')} className={negative(totals.cost)}>
                {money(totals.cost)}
              </td>
              <td role="cell" data-card="aside" className={negative(totals.income)}>
                {money(totals.income)}
                <span className="on-phone">{joined(SPACE, currency)}</span>
              </td>
            </tr>
            {totals.noPriceProducts > 0 && (
              <tr role="row" className="left-out">
                <td role="cell" colSpan={7}>
                  {t('reports.income.leftOut', {
                    n: totals.noPriceProducts,
                    v: amount(totals.leftOutSales, format, currency),
                  })}
                </td>
              </tr>
            )}
          </tfoot>
        </table>
      )}
    </ProductReportFrame>
  )
}
