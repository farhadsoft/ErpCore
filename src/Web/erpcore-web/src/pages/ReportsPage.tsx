import { useEffect, useState, type ReactNode } from 'react'
import { useIntl } from 'react-intl'
import { ForbiddenError } from '../auth/apiFetch'
import { useAuth } from '../auth/AuthProvider'
import { can } from '../auth/session'
import { ExportLinks } from '../components/ExportLinks'
import { useDisplayFormat } from '../i18n/displayFormat'
import { formatDate } from '../i18n/format'
import { message, type MessageKey } from '../i18n/locale'
import { isPositive } from '../documents/PaymentState'
import { useRetailBuyers } from '../documents/useRetailBuyers'
import { useWarehouses } from '../inventory/useWarehouses'
import type { ReportTab } from '../navigation'
import { useFailureReason } from '../reporting/failureReason'
import { heavyReadRefusal } from '../reporting/heavyRead'
import { quantityText } from '../reporting/quantityText'
import {
  activeReconciliation,
  amount,
  exportLink,
  getReceivablesReport,
  getSalesReport,
  getStockReconciliation,
  getStockReport,
  noteText,
  receivablesQuery,
  reconciliationBanner,
  salesQuery,
  stockReconciliationLine,
  type ReceivablesReport,
  type Reconciliation,
  type ReconciliationLine,
  type SalesReport,
  type StockReport,
} from '../reporting/api'
import { OldAdvances } from '../reporting/OldAdvances'
import { ReconciliationNotice } from '../reporting/ReconciliationNotice'
import { ReportFrame } from '../reporting/ReportFrame'
import { NOTHING_PICKED, ReportReference, type Picked } from '../reporting/ReportPickers'
import { StockReportTable } from '../reporting/StockReportTable'
import { StockSettingsDialog } from '../reporting/StockSettingsDialog'
import { stockQuery, useStockSettings } from '../reporting/stockSettings'
import { Calculating, EmptyState, LoadError, NoPermission, Skeleton } from '../components/states'
import { useWindowState } from '../components/windowContext'
import { retailBuyer } from '../sales/retail'
import { UnpaidRetailSummary } from '../journal/UnpaidRetailSummary'
import { useUnpaidRetail } from '../journal/useUnpaidRetail'
import type { ListLink } from '../journal/listLink'
import { useCompanyToday } from '../today'
import { useVatWords } from '../sales/useVatWords'

type Tab = ReportTab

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

// The right that reads each report, as the menu and the server ask it.
const REPORTS = [
  ['sales', 'reporting.sales'],
  ['stock', 'reporting.stock'],
  ['receivables', 'reporting.receivables'],
] as const

/** The three reports as tabs, each in the report pattern: its parameters, its table and its CSV/XLSX buttons. */
export function ReportsPage({
  initialTab = 'sales',
  initial,
  userId,
  tenantId,
  onOpenCustomer,
  onOpenMonthEnd,
}: {
  initialTab?: Tab
  /** The period or the day a link asked for, in place of this month and today. */
  initial?: ListLink
  userId?: string
  tenantId?: string
  /** Opens a customer's card from the debts report (GH #1590). */
  onOpenCustomer?: (customerId: string) => void
  /** Opens Month end from the stock report's warning, for who reads the journal. */
  onOpenMonthEnd?: () => void
}) {
  const intl = useIntl()
  const failureReason = useFailureReason()
  const words = useVatWords()
  const t = (key: MessageKey, values?: Record<string, string | number>) => intl.formatMessage(message(words(key)), values)
  const format = useDisplayFormat()
  const { user } = useAuth()
  const allowed: Tab[] = REPORTS.filter(([, right]) => can(user, right)).map(([name]) => name)
  const [chosen, setTab] = useState<Tab>(initialTab)
  // The tab asked for, or the first one the member may read; with none, the server's refusal says why.
  const tab = allowed.includes(chosen) ? chosen : (allowed[0] ?? chosen)
  const retail = useRetailBuyers(undefined, tab === 'receivables')
  const [from, setFrom] = useState(initial?.from ?? '')
  const [to, setTo] = useState(initial?.to ?? '')
  const [groupBy, setGroupBy] = useState('customer')
  const [asOf, setAsOf] = useState(initial?.asOf ?? '')
  // The reports wait for the company's date; a date typed meanwhile stays. Without an answer the server's own defaults apply.
  const [calendarRead, setCalendarRead] = useState(false)
  const today = useCompanyToday((date) => {
    setCalendarRead(true)
    if (!date) return
    setFrom((typed) => typed || `${date.slice(0, 8)}01`)
    setTo((typed) => typed || date)
    setAsOf((typed) => typed || date)
  })
  // The records the sales and receivables reports are narrowed to; the receivables customer is its own choice.
  const [salesCustomer, setSalesCustomer] = useState<Picked>(NOTHING_PICKED)
  const [salesProduct, setSalesProduct] = useState<Picked>(NOTHING_PICKED)
  const [receivablesCustomer, setReceivablesCustomer] = useState<Picked>(NOTHING_PICKED)
  // Each report carries the query it answers, so changed settings never show over another query's rows.
  const [sales, setSales] = useState<{ query: string; report: SalesReport } | null>(null)
  const [stock, setStock] = useState<{ query: string; report: StockReport } | null>(null)
  // The comparison with the journal comes after the rows; it belongs to the report it was asked for, and never shows over another.
  const [stockCheck, setStockCheck] = useState<{ of: StockReport; found?: Reconciliation | null; failed?: unknown } | null>(null)
  const [keptStockSettings, keepStockSettings] = useStockSettings(userId, tenantId)
  // A link to the stock of a day asks for all of it: the kept warehouse and product are left aside, not changed.
  const [wholeStock, setWholeStock] = useState(initialTab === 'stock' && initial?.asOf !== undefined)
  const stockSettings = wholeStock ? { ...keptStockSettings, warehouseId: '', product: '' } : keptStockSettings
  const [settingsOpen, setSettingsOpen] = useState(false)
  // "Generate" reads the same query again.
  const [generation, setGeneration] = useState(0)
  const { visit } = useWindowState()
  // The company's unpaid retail sales, whatever date and customer the receivables are narrowed to (ERPCO-725).
  const unpaid = useUnpaidRetail('', tab === 'receivables', generation)
  const warehouses = useWarehouses()
  const salesSearch = salesQuery(from, to, groupBy, { customerId: salesCustomer.id, productId: salesProduct.id }).toString()
  const stockSearch = stockQuery(stockSettings, asOf).toString()
  const receivablesSearch = receivablesQuery(asOf, receivablesCustomer.id).toString()
  const [receivables, setReceivables] = useState<{ query: string; report: ReceivablesReport } | null>(null)
  const [error, setError] = useState<{ forbidden: boolean; cause: unknown } | null>(null)
  // Which request has been answered: until it is the one asked, the page says the report is on its way (ERPCO-746).
  const [answered, setAnswered] = useState('')
  const asked = JSON.stringify([
    tab,
    tab === 'sales' ? salesSearch : tab === 'stock' ? stockSearch : receivablesSearch,
    generation,
    visit,
  ])

  useEffect(() => {
    const controller = new AbortController()
    const signal = controller.signal
    const failed = (cause: unknown) => {
      if (signal.aborted) return
      setAnswered(asked)
      setError({ forbidden: cause instanceof ForbiddenError, cause })
    }

    if (!calendarRead) return

    // Each read resolves into its own state: the tab that was open when the request left is the one that renders it.
    if (tab === 'sales') {
      getSalesReport(from, to, groupBy, signal, { customerId: salesCustomer.id, productId: salesProduct.id })
        .then((report) => {
          if (signal.aborted) return
          setAnswered(asked)
          setError(null)
          setSales({ query: salesSearch, report })
        })
        .catch(failed)
    } else if (tab === 'stock') {
      getStockReport(new URLSearchParams(stockSearch), signal)
        .then((report) => {
          if (signal.aborted) return
          setAnswered(asked)
          setError(null)
          setStock({ query: stockSearch, report })
        })
        .catch(failed)
    } else {
      getReceivablesReport(asOf, signal, receivablesCustomer.id)
        .then((report) => {
          if (signal.aborted) return
          setAnswered(asked)
          setError(null)
          setReceivables({ query: receivablesSearch, report })
        })
        .catch(failed)
    }

    return () => controller.abort()
  }, [tab, from, to, groupBy, asOf, salesCustomer.id, salesProduct.id, receivablesCustomer.id, salesSearch, stockSearch, receivablesSearch, generation, visit, calendarRead, asked])

  // Without the right to see costs the report has no value, and there is nothing to compare.
  const toCheck = tab === 'stock' && stock?.query === stockSearch && stock.report.totalValue != null ? stock.report : null
  const checked = toCheck !== null && stockCheck?.of === toCheck ? stockCheck : null
  const checking = toCheck !== null && checked === null
  useEffect(() => {
    if (!checking) return
    const controller = new AbortController()
    getStockReconciliation(toCheck.asOf, controller.signal)
      .then((found) => {
        if (!controller.signal.aborted) setStockCheck({ of: toCheck, found })
      })
      .catch((failed: unknown) => {
        if (!controller.signal.aborted) setStockCheck({ of: toCheck, failed })
      })
    return () => controller.abort()
  }, [checking, toCheck])

  const query = new URLSearchParams(tab === 'sales' ? salesSearch : tab === 'stock' ? stockSearch : receivablesSearch)
  const salesReport = sales?.query === salesSearch ? sales.report : null
  const stockReport = stock?.query === stockSearch ? stock.report : null
  const receivablesReport = receivables?.query === receivablesSearch ? receivables.report : null
  const reconciliation = activeReconciliation(tab, { sales: salesReport, stock: { reconciliation: checked?.found ?? null }, receivables: receivablesReport })
  const stockFiltered = stockSettings.warehouseId !== '' || stockSettings.product.trim() !== ''
  let line: ReconciliationLine | null = null
  if (reconciliation && tab === 'stock') {
    line = stockReconciliationLine(reconciliation, format, stockFiltered, onOpenMonthEnd !== undefined && can(user, 'ledger.read'))
  } else if (reconciliation) {
    const banner = reconciliationBanner(reconciliation, format)
    line = banner && { tone: 'warn', text: banner }
  }
  // The stock route sends no note of its own, but its filters narrow the rows and never the reconciliation.
  const unfilteredOnly = tab === 'stock' && stockFiltered && reconciliation ? 'reconciliation.unfiltered_only' : null
  const note = noteText(reconciliation?.note ?? unfilteredOnly, t)
  // Without the company's date nothing was asked for, so the summary names the date the server answered for.
  const summaryAsOf = asOf || (tab === 'stock' ? stockReport?.asOf : receivablesReport?.asOf) || ''
  const stockSummary = [
    t('reports.stock.summary.asOf', { date: formatDate(summaryAsOf, format) }),
    t(stockSettings.groupBy === 'warehouse' ? 'reports.stock.byWarehouse' : 'reports.stock.byProduct'),
    stockSettings.warehouseId &&
      t('reports.stock.summary.warehouse', {
        name: warehouses.find((warehouse) => warehouse.id === stockSettings.warehouseId)?.name ?? '…',
      }),
    stockSettings.product.trim() && t('reports.stock.summary.product', { text: stockSettings.product.trim() }),
  ]
    .filter(Boolean)
    .join(' · ')

  /** Why the comparison did not come: a busy or too-large refusal in its own words, anything else as the server said it. */
  function checkReason(failed: unknown): string {
    const heavy = heavyReadRefusal(failed)
    return heavy ? t(heavy) : failureReason(failed)
  }

  function generate() {
    setError(null)
    setGeneration((current) => current + 1)
  }

  const answer = tab === 'sales' ? salesReport : tab === 'stock' ? stockReport : receivablesReport
  const summary =
    tab === 'sales'
      ? [
          t('reports.summary.period', { from: formatDate(from || salesReport?.from || '', format), to: formatDate(to || salesReport?.to || '', format) }),
          `${t('reports.groupBy')}: ${t(groupBy === 'customer' ? 'reports.group.customer' : groupBy === 'product' ? 'reports.group.product' : 'reports.group.month')}`,
          salesCustomer.id && t('reports.summary.customer', { name: salesCustomer.label }),
          salesProduct.id && t('reports.summary.product', { name: salesProduct.label }),
        ]
      : tab === 'stock'
        ? [stockSummary]
        : [
            t('reports.stock.summary.asOf', { date: formatDate(summaryAsOf, format) }),
            receivablesCustomer.id && t('reports.summary.customer', { name: receivablesCustomer.label }),
          ]

  // A line is a row of the table, and on a phone a card: the name and the main figure, then the others under their labels.
  const salesLine = (
    key: string,
    name: string,
    line: { net: string; vat: string; gross: string; quantity: string | null; unit?: string | null },
    className?: string,
  ) => (
    <tr key={key} role="row" className={className}>
      <td role="cell" data-card="title">
        {name}
      </td>
      <td role="cell" data-label={t('reports.column.net')}>
        {amount(line.net, format)}
      </td>
      <td role="cell" data-label={t('reports.column.vat')}>
        {amount(line.vat, format)}
      </td>
      <td role="cell" data-card="aside">
        {amount(line.gross, format)}
      </td>
      <td role="cell" data-label={t('reports.column.quantity')}>
        {quantityText(intl, format, line.quantity, line.unit ?? null)}
      </td>
    </tr>
  )

  const age = (range: string) => t('reports.column.ageDays', { range })

  // A retail sale is never on credit, so a shop's retail buyer who owes has an unpaid one (ERPCO-512).
  const unpaidRetailMark = (row: ReceivablesReport['rows'][number]) =>
    retailBuyer(retail.buyers, row.customerId) &&
    [row.current, row.days1To30, row.days31To60, row.days61To90, row.over90].some(isPositive)
      ? t('retail.unpaid.mark')
      : undefined

  const openCustomer = can(user, 'parties.read') ? onOpenCustomer : undefined

  const receivablesLine = (
    key: string,
    name: ReactNode,
    line: ReceivablesReport['totals'],
    className?: string,
    mark?: string,
  ) => (
    <tr key={key} role="row" className={className}>
      <td role="cell" data-card="title">
        {name}
        {mark && <span className="tag retail-unpaid-mark">{mark}</span>}
      </td>
      {(
        [
          [t('reports.column.current'), line.current],
          [age('1–30'), line.days1To30],
          [age('31–60'), line.days31To60],
          [age('61–90'), line.days61To90],
          [age('90+'), line.over90],
          [t('reports.column.creditBalance'), line.creditBalance],
        ] as const
      ).map(([label, value]) => (
        // A customer's empty buckets are left off the phone; the total line names all six.
        <td key={label} role="cell" data-label={label} data-empty={(!className && Number(value) === 0) || undefined}>
          {amount(value, format)}
        </td>
      ))}
      <td role="cell" data-card="aside">
        {amount(line.total, format)}
      </td>
    </tr>
  )

  return (
    <ReportFrame
      title={t(TITLES[tab])}
      currency={tab === 'stock' ? stockReport?.currency : undefined}
      answer={answer}
      rows={answer?.rows.length}
      summary={summary}
      onGenerate={generate}
      printable={allowed.includes(tab)}
      exports={
        allowed.includes(tab) &&
        can(user, 'reporting.export') && (
          <span className="exports">
            <ExportLinks href={(format) => exportLink(tab, format, query)} />
          </span>
        )
      }
      tabs={
        allowed.length > 0 && (
          <nav className="tabs report-tabs" aria-label={t('reports.tabs')}>
            {allowed.map((name) => (
              <button key={name} type="button" aria-pressed={tab === name} onClick={() => setTab(name)}>
                {t(`reports.tab.${name}`)}
              </button>
            ))}
          </nav>
        )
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
          seesCost={can(user, 'inventory.cost.read')}
          offersSplit={!stockSettings.split || (stockReport?.rows.some((row) => row.parts?.length) ?? false)}
          onCancel={() => setSettingsOpen(false)}
          onApply={(settings, date) => {
            keepStockSettings(settings)
            setWholeStock(false)
            setAsOf(date)
            setSettingsOpen(false)
            generate()
          }}
        />
      )}

      {answered !== asked && <Calculating />}
      {error &&
        (error.forbidden ? (
          <NoPermission text={t('reports.forbidden')} />
        ) : (
          <LoadError
            text={t(heavyReadRefusal(error.cause) ?? 'reports.failed', { reason: failureReason(error.cause) })}
            cause={error.cause}
            onRetry={generate}
          />
        ))}
      {checking && !stockFiltered && (
        <p role="status" className="muted">
          {t('reports.stock.ledger.checking')}
        </p>
      )}
      {checked?.failed !== undefined && (
        <LoadError
          text={t('reports.stock.ledger.checkFailed', { reason: checkReason(checked.failed) })}
          cause={checked.failed}
          onRetry={() => setStockCheck(null)}
        />
      )}
      {line && <ReconciliationNotice line={line} onMonthEnd={onOpenMonthEnd} />}
      {note && <p className="note">{note}</p>}
      {!answer && !error && <Skeleton silent={answered !== asked} />}
      {answer && answer.rows.length === 0 && <EmptyState title={t('journal.empty.rowsFiltered')} />}

      {tab === 'sales' && salesReport && (
        // The roles keep the table a table where the phone rules lay its lines out as cards.
        <table role="table" data-cards>
          <thead role="rowgroup">
            <tr role="row">
              <th role="columnheader" data-card="title">
                {t(GROUP_COLUMN[salesReport.groupBy] ?? 'reports.column.product')}
              </th>
              <th role="columnheader">{t('reports.column.net')}</th>
              <th role="columnheader">{t('reports.column.vat')}</th>
              <th role="columnheader" data-card="aside">
                {t('reports.column.gross')}
              </th>
              <th role="columnheader">{t('reports.column.quantity')}</th>
            </tr>
          </thead>
          <tbody role="rowgroup">
            {salesReport.rows.map((row) => salesLine(row.key, row.label, row))}
            {salesLine('total', t('reports.total'), salesReport.totals, 'total')}
          </tbody>
        </table>
      )}

      {tab === 'stock' && stockReport && <StockReportTable report={stockReport} settings={stockSettings} />}

      {unpaid && <UnpaidRetailSummary state={unpaid} />}

      {tab === 'receivables' && receivablesReport && (
        <table role="table" data-cards>
          <thead role="rowgroup">
            <tr role="row">
              <th role="columnheader" data-card="title">
                {t('reports.column.customer')}
              </th>
              <th role="columnheader">{t('reports.column.current')}</th>
              <th role="columnheader">1-30</th>
              <th role="columnheader">31-60</th>
              <th role="columnheader">61-90</th>
              <th role="columnheader">90+</th>
              <th role="columnheader">{t('reports.column.creditBalance')}</th>
              <th role="columnheader" data-card="aside">
                {t('reports.total')}
              </th>
            </tr>
          </thead>
          <tbody role="rowgroup">
            {receivablesReport.rows.map((row) =>
              receivablesLine(
                row.customerId,
                openCustomer ? (
                  <button type="button" className="link-button" onClick={() => openCustomer(row.customerId)}>
                    {row.customerName}
                  </button>
                ) : (
                  row.customerName
                ),
                row,
                undefined,
                unpaidRetailMark(row),
              ),
            )}
            {receivablesLine('total', t('reports.total'), receivablesReport.totals, 'total')}
          </tbody>
        </table>
      )}
      {tab === 'receivables' && receivablesReport && receivablesReport.oldAdvances.rows.length > 0 && (
        <OldAdvances advances={receivablesReport.oldAdvances} currency={receivablesReport.currency} />
      )}

      <p className="muted">
        {t('reports.footer')}
      </p>
    </ReportFrame>
  )
}
