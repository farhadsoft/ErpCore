import { useEffect, useState } from 'react'
import { useIntl } from 'react-intl'
import { ForbiddenError } from '../auth/apiFetch'
import { ExportLinks } from '../components/ExportLinks'
import { useDisplayFormat } from '../i18n/displayFormat'
import { formatDate, formatQuantity } from '../i18n/format'
import { message, type MessageKey } from '../i18n/locale'
import { useWarehouses } from '../inventory/useWarehouses'
import type { ReportTab } from '../navigation'
import {
  activeReconciliation,
  amount,
  exportLink,
  getReceivablesReport,
  getSalesReport,
  getStockReport,
  noteText,
  receivablesQuery,
  reconciliationBanner,
  salesQuery,
  type ReceivablesReport,
  type SalesReport,
  type StockReport,
} from '../reporting/api'
import { ReportFrame } from '../reporting/ReportFrame'
import { NOTHING_PICKED, ReportReference, type Picked } from '../reporting/ReportPickers'
import { StockReportTable } from '../reporting/StockReportTable'
import { StockSettingsDialog } from '../reporting/StockSettingsDialog'
import { stockQuery, useStockSettings } from '../reporting/stockSettings'
import { Banner, EmptyState, LoadError, NoPermission, Skeleton } from '../components/states'
import { useWindowState } from '../components/windowContext'

type Tab = ReportTab

const today = new Date().toISOString().slice(0, 10)
const firstOfMonth = `${today.slice(0, 8)}01`

const GROUP_COLUMN: Record<string, MessageKey> = {
  customer: 'reports.column.customer',
  product: 'reports.column.product',
  period: 'reports.column.month',
}

const TITLES: Record<Tab, MessageKey> = {
  sales: 'nav.item.salesAnalysis',
  stock: 'nav.item.stockBalances',
  receivables: 'nav.item.receivables',
}

/** The three reports as tabs, each in the report pattern: its parameters, its table and its CSV/XLSX buttons. */
export function ReportsPage({ initialTab = 'sales', userId, tenantId }: { initialTab?: Tab; userId?: string; tenantId?: string }) {
  const intl = useIntl()
  const t = (key: MessageKey, values?: Record<string, string | number>) => intl.formatMessage(message(key), values)
  const format = useDisplayFormat()
  const [tab, setTab] = useState<Tab>(initialTab)
  const [from, setFrom] = useState(firstOfMonth)
  const [to, setTo] = useState(today)
  const [groupBy, setGroupBy] = useState('customer')
  const [asOf, setAsOf] = useState(today)
  // The records the sales and receivables reports are narrowed to; the receivables customer is its own choice.
  const [salesCustomer, setSalesCustomer] = useState<Picked>(NOTHING_PICKED)
  const [salesProduct, setSalesProduct] = useState<Picked>(NOTHING_PICKED)
  const [receivablesCustomer, setReceivablesCustomer] = useState<Picked>(NOTHING_PICKED)
  // Each report carries the query it answers, so changed settings never show over another query's rows.
  const [sales, setSales] = useState<{ query: string; report: SalesReport } | null>(null)
  const [stock, setStock] = useState<{ query: string; report: StockReport } | null>(null)
  const [stockSettings, saveStockSettings] = useStockSettings(userId, tenantId)
  const [settingsOpen, setSettingsOpen] = useState(false)
  // "Generate" reads the same query again.
  const [generation, setGeneration] = useState(0)
  const { visit } = useWindowState()
  const warehouses = useWarehouses()
  const salesSearch = salesQuery(from, to, groupBy, { customerId: salesCustomer.id, productId: salesProduct.id }).toString()
  const stockSearch = stockQuery(stockSettings, asOf).toString()
  const receivablesSearch = receivablesQuery(asOf, receivablesCustomer.id).toString()
  const [receivables, setReceivables] = useState<{ query: string; report: ReceivablesReport } | null>(null)
  const [error, setError] = useState<{ forbidden: boolean; reason: string; cause: unknown } | null>(null)

  useEffect(() => {
    const controller = new AbortController()
    const signal = controller.signal
    const failed = (cause: unknown) => {
      if (signal.aborted) return
      setError({ forbidden: cause instanceof ForbiddenError, reason: cause instanceof Error ? cause.message : String(cause), cause })
    }

    // Each read resolves into its own state: the tab that was open when the request left is the one that renders it.
    if (tab === 'sales') {
      getSalesReport(from, to, groupBy, signal, { customerId: salesCustomer.id, productId: salesProduct.id })
        .then((report) => {
          if (signal.aborted) return
          setError(null)
          setSales({ query: salesSearch, report })
        })
        .catch(failed)
    } else if (tab === 'stock') {
      getStockReport(new URLSearchParams(stockSearch), signal)
        .then((report) => {
          if (signal.aborted) return
          setError(null)
          setStock({ query: stockSearch, report })
        })
        .catch(failed)
    } else {
      getReceivablesReport(asOf, signal, receivablesCustomer.id)
        .then((report) => {
          if (signal.aborted) return
          setError(null)
          setReceivables({ query: receivablesSearch, report })
        })
        .catch(failed)
    }

    return () => controller.abort()
  }, [tab, from, to, groupBy, asOf, salesCustomer.id, salesProduct.id, receivablesCustomer.id, salesSearch, stockSearch, receivablesSearch, generation, visit])

  const query = new URLSearchParams(tab === 'sales' ? salesSearch : tab === 'stock' ? stockSearch : receivablesSearch)
  const salesReport = sales?.query === salesSearch ? sales.report : null
  const stockReport = stock?.query === stockSearch ? stock.report : null
  const receivablesReport = receivables?.query === receivablesSearch ? receivables.report : null
  const reconciliation = activeReconciliation(tab, { sales: salesReport, stock: stockReport, receivables: receivablesReport })
  const banner = reconciliation ? reconciliationBanner(reconciliation, format) : null
  const stockFiltered = stockSettings.warehouseId !== '' || stockSettings.product.trim() !== ''
  // The stock route sends no note of its own, but its filters narrow the rows and never the reconciliation.
  const unfilteredOnly = tab === 'stock' && stockFiltered && reconciliation ? 'reconciliation.unfiltered_only' : null
  const note = noteText(reconciliation?.note ?? unfilteredOnly, t)
  const stockSummary = [
    t('reports.stock.summary.asOf', { date: formatDate(asOf, format) }),
    t(stockSettings.groupBy === 'warehouse' ? 'reports.stock.byWarehouse' : 'reports.stock.byProduct'),
    stockSettings.warehouseId &&
      t('reports.stock.summary.warehouse', {
        name: warehouses.find((warehouse) => warehouse.id === stockSettings.warehouseId)?.name ?? '…',
      }),
    stockSettings.product.trim() && t('reports.stock.summary.product', { text: stockSettings.product.trim() }),
  ]
    .filter(Boolean)
    .join(' · ')

  function generate() {
    setError(null)
    setGeneration((current) => current + 1)
  }

  const answer = tab === 'sales' ? salesReport : tab === 'stock' ? stockReport : receivablesReport
  const summary =
    tab === 'sales'
      ? [
          t('reports.summary.period', { from: formatDate(from, format), to: formatDate(to, format) }),
          `${t('reports.groupBy')}: ${t(groupBy === 'customer' ? 'reports.group.customer' : groupBy === 'product' ? 'reports.group.product' : 'reports.group.month')}`,
          salesCustomer.id && t('reports.summary.customer', { name: salesCustomer.label }),
          salesProduct.id && t('reports.summary.product', { name: salesProduct.label }),
        ]
      : tab === 'stock'
        ? [stockSummary]
        : [
            t('reports.stock.summary.asOf', { date: formatDate(asOf, format) }),
            receivablesCustomer.id && t('reports.summary.customer', { name: receivablesCustomer.label }),
          ]

  return (
    <ReportFrame
      title={t(TITLES[tab])}
      currency={tab === 'stock' ? stockReport?.currency : undefined}
      answer={answer}
      rows={answer?.rows.length}
      summary={summary}
      onGenerate={generate}
      exports={
        <span className="exports">
          <ExportLinks href={(format) => exportLink(tab, format, query)} />
        </span>
      }
      tabs={
        <nav className="tabs report-tabs" aria-label={t('reports.tabs')}>
          {(['sales', 'stock', 'receivables'] as const).map((name) => (
            <button key={name} type="button" aria-pressed={tab === name} onClick={() => setTab(name)}>
              {t(`reports.tab.${name}`)}
            </button>
          ))}
        </nav>
      }
      parameters={
        tab === 'sales' ? (
          <>
            <label>
              {t('reports.from')}
              <input type="date" value={from} onChange={(event) => setFrom(event.target.value)} />
            </label>
            <label>
              {t('reports.to')}
              <input type="date" value={to} onChange={(event) => setTo(event.target.value)} />
            </label>
            <label>
              {t('reports.groupBy')}
              <select value={groupBy} onChange={(event) => setGroupBy(event.target.value)}>
                <option value="customer">{t('reports.group.customer')}</option>
                <option value="product">{t('reports.group.product')}</option>
                <option value="period">{t('reports.group.month')}</option>
              </select>
            </label>
            <ReportReference entity="customer" name={t('reports.filter.customer')} picked={salesCustomer} onPick={setSalesCustomer} />
            <ReportReference entity="product" name={t('reports.filter.product')} picked={salesProduct} onPick={setSalesProduct} />
          </>
        ) : tab === 'stock' ? (
          <button type="button" className="journal-button" onClick={() => setSettingsOpen(true)}>
            {t('reports.stock.settings')}
          </button>
        ) : (
          <>
            <label>
              {t('reports.asOf')}
              <input type="date" value={asOf} onChange={(event) => setAsOf(event.target.value)} />
            </label>
            <ReportReference
              entity="customer"
              name={t('reports.filter.customer')}
              picked={receivablesCustomer}
              onPick={setReceivablesCustomer}
            />
          </>
        )
      }
    >
      {tab === 'stock' && settingsOpen && (
        <StockSettingsDialog
          settings={stockSettings}
          asOf={asOf}
          today={today}
          warehouses={warehouses}
          onCancel={() => setSettingsOpen(false)}
          onApply={(settings, date) => {
            saveStockSettings(settings)
            setAsOf(date)
            setSettingsOpen(false)
            generate()
          }}
        />
      )}

      {error &&
        (error.forbidden ? (
          <NoPermission text={t('reports.forbidden')} />
        ) : (
          <LoadError text={t('reports.failed', { reason: error.reason })} cause={error.cause} onRetry={generate} />
        ))}
      {banner && <Banner>{t(banner.key, banner.values)}</Banner>}
      {note && <p className="note">{note}</p>}
      {!answer && !error && <Skeleton />}
      {answer && answer.rows.length === 0 && <EmptyState title={t('journal.empty.rowsFiltered')} />}

      {tab === 'sales' && salesReport && (
        <table>
          <thead>
            <tr>
              <th>{t(GROUP_COLUMN[salesReport.groupBy] ?? 'reports.column.product')}</th>
              <th>{t('reports.column.net')}</th>
              <th>{t('reports.column.vat')}</th>
              <th>{t('reports.column.gross')}</th>
              <th>{t('reports.column.quantity')}</th>
            </tr>
          </thead>
          <tbody>
            {salesReport.rows.map((row) => (
              <tr key={row.key}>
                <td>{row.label}</td>
                <td>{amount(row.net, format)}</td>
                <td>{amount(row.vat, format)}</td>
                <td>{amount(row.gross, format)}</td>
                <td>{formatQuantity(row.quantity, format)}</td>
              </tr>
            ))}
            <tr className="total">
              <td>{t('reports.total')}</td>
              <td>{amount(salesReport.totals.net, format)}</td>
              <td>{amount(salesReport.totals.vat, format)}</td>
              <td>{amount(salesReport.totals.gross, format)}</td>
              <td>{formatQuantity(salesReport.totals.quantity, format)}</td>
            </tr>
          </tbody>
        </table>
      )}

      {tab === 'stock' && stockReport && <StockReportTable report={stockReport} settings={stockSettings} />}

      {tab === 'receivables' && receivablesReport && (
        <table>
          <thead>
            <tr>
              <th>{t('reports.column.customer')}</th>
              <th>{t('reports.column.current')}</th>
              <th>1-30</th>
              <th>31-60</th>
              <th>61-90</th>
              <th>90+</th>
              <th>{t('reports.column.creditBalance')}</th>
              <th>{t('reports.total')}</th>
            </tr>
          </thead>
          <tbody>
            {receivablesReport.rows.map((row) => (
              <tr key={row.customerId}>
                <td>{row.customerName}</td>
                <td>{amount(row.current, format)}</td>
                <td>{amount(row.days1To30, format)}</td>
                <td>{amount(row.days31To60, format)}</td>
                <td>{amount(row.days61To90, format)}</td>
                <td>{amount(row.over90, format)}</td>
                <td>{amount(row.creditBalance, format)}</td>
                <td>{amount(row.total, format)}</td>
              </tr>
            ))}
            <tr className="total">
              <td>{t('reports.total')}</td>
              <td>{amount(receivablesReport.totals.current, format)}</td>
              <td>{amount(receivablesReport.totals.days1To30, format)}</td>
              <td>{amount(receivablesReport.totals.days31To60, format)}</td>
              <td>{amount(receivablesReport.totals.days61To90, format)}</td>
              <td>{amount(receivablesReport.totals.over90, format)}</td>
              <td>{amount(receivablesReport.totals.creditBalance, format)}</td>
              <td>{amount(receivablesReport.totals.total, format)}</td>
            </tr>
          </tbody>
        </table>
      )}

      <p className="muted">
        {t('reports.footer')}
      </p>
    </ReportFrame>
  )
}
