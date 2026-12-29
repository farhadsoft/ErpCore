import type { ReactNode } from 'react'
import { useIntl } from 'react-intl'
import { useAuth } from '../auth/AuthProvider'
import { can } from '../auth/session'
import { ExportLinks } from '../components/ExportLinks'
import { Calculating, EmptyState, LoadError, NoPermission, Skeleton } from '../components/states'
import { useDisplayFormat } from '../i18n/displayFormat'
import { formatDate } from '../i18n/format'
import { message, type MessageKey } from '../i18n/locale'
import { reconciliationBanner, type ProductPage } from './api'
import { useFailureReason } from './failureReason'
import { heavyReadRefusal } from './heavyRead'
import { ReconciliationNotice } from './ReconciliationNotice'
import { ReportFrame } from './ReportFrame'
import { PAGE_STEP, type useProductReport } from './useProductReport'

interface Props<R extends ProductPage<unknown, unknown>> {
  title: string
  state: ReturnType<typeof useProductReport<R>>
  exportLink: (format: 'csv' | 'xlsx', query: URLSearchParams) => string
  /** A filter only one of the reports has, after the period. */
  filter?: ReactNode
  /** What that filter chose, for the line that says what the report covers. */
  chosen?: string
  /** How the figures are worked out, when the column names do not say it. */
  formula?: string
  /** The table of the lines on screen; `totalLabel` says what its total covers. */
  children: (report: R, rows: R['rows'], totalLabel: string) => ReactNode
}

/** The screen the reports by product share: filters, search, the states, further pages and what is printed of them. */
export function ProductReportFrame<R extends ProductPage<unknown, unknown>>({
  title,
  state,
  exportLink,
  filter,
  chosen,
  formula,
  children,
}: Props<R>) {
  const intl = useIntl()
  const failureReason = useFailureReason()
  const t = (key: MessageKey, values?: Record<string, string | number>) => intl.formatMessage(message(key), values)
  const format = useDisplayFormat()
  const { user } = useAuth()
  const exportable = can(user, 'reporting.export')
  const { from, to, warehouseId, warehouses, typed, search, current, report, more, error, waiting } = state

  const summary = report
    ? [
        t('reports.summary.period', { from: formatDate(report.from, format), to: formatDate(report.to, format) }),
        warehouseId
          ? (warehouses.find((warehouse) => warehouse.id === warehouseId)?.name ?? '…')
          : t('reports.stock.allWarehouses'),
        chosen,
        report.showVat && t('reports.product.withoutVat'),
        t('reports.product.returnsTaken'),
        search && t('reports.product.searched', { q: search }),
      ]
    : []
  const banner = report?.reconciliation ? reconciliationBanner(report.reconciliation, format) : null
  const remaining = current && report ? Math.max(report.rowCount - current.rows.length, 0) : 0
  // A report of more than one page says what its total covers.
  const paged = current !== null && report !== null && report.rowCount > report.rows.length
  const totalLabel: MessageKey = search ? 'reports.product.totalFound' : paged ? 'reports.product.totalWhole' : 'reports.total'

  return (
    <ReportFrame
      title={title}
      currency={report?.currency}
      answer={report}
      rows={report?.rowCount}
      summary={summary}
      onGenerate={state.generate}
      exports={
        exportable && (
          <span className="exports">
            <ExportLinks href={(type) => exportLink(type, state.parameters)} />
          </span>
        )
      }
      parameters={
        <>
          <label>
            {t('reports.stock.warehouse')}
            <select value={warehouseId} onChange={(event) => state.setWarehouseId(event.target.value)}>
              <option value="">{t('reports.stock.allWarehouses')}</option>
              {warehouses.map((warehouse) => (
                <option key={warehouse.id} value={warehouse.id}>
                  {warehouse.name}
                </option>
              ))}
            </select>
          </label>
          <label>
            {t('reports.from')}
            <input type="date" value={from} onChange={(event) => state.setFrom(event.target.value)} />
          </label>
          <label>
            {t('reports.to')}
            <input type="date" value={to} onChange={(event) => state.setTo(event.target.value)} />
          </label>
          {filter}
        </>
      }
    >
      {report && formula && <p className="report-formula">{formula}</p>}
      <div className="report-search">
        <label>
          {t('reports.product.find')}
          <input
            type="search"
            value={typed}
            maxLength={100}
            placeholder={t('reports.product.findHint')}
            onChange={(event) => state.setTyped(event.target.value)}
          />
        </label>
        {typed && (
          <button
            type="button"
            className="journal-button"
            onClick={() => {
              state.setTyped('')
              state.setSearch('')
            }}
          >
            {t('stockLookup.clear')}
          </button>
        )}
      </div>

      {waiting && <Calculating />}
      {error &&
        (error.forbidden ? (
          <NoPermission text={t('reports.forbidden')} />
        ) : (
          <LoadError
            text={t(heavyReadRefusal(error.cause) ?? 'reports.failed', { reason: failureReason(error.cause) })}
            cause={error.cause}
            onRetry={state.generate}
          />
        ))}
      {banner && <ReconciliationNotice line={{ tone: 'warn', text: banner }} />}
      {!report && !error && <Skeleton silent={waiting} />}
      {report && current?.rows.length === 0 && (
        <EmptyState title={search ? t('reports.product.notFound', { q: search }) : t('reports.product.empty')} />
      )}

      {report && current && current.rows.length > 0 && children(report, current.rows, t(totalLabel))}

      {current && report && current.changed && (
        <div className="report-changed" role="status">
          <span>{t('reports.product.changed')}</span>
          <button type="button" className="journal-button" onClick={state.generate}>
            {t('reports.product.again')}
          </button>
        </div>
      )}

      {current && report && current.next && remaining > 0 && (
        <div className="report-more">
          {more === 'failed' ? (
            <>
              <span role="alert">{t('reports.product.moreFailed')}</span>
              <button type="button" className="journal-button" onClick={() => state.showMore(current)}>
                {t('journal.retry')}
              </button>
            </>
          ) : (
            <button type="button" className="journal-button" disabled={more === 'loading'} onClick={() => state.showMore(current)}>
              {more === 'loading'
                ? t('reports.product.loadingMore')
                : t('reports.product.showMore', { n: Math.min(remaining, PAGE_STEP) })}
            </button>
          )}
          <span className="muted">{t('reports.product.showing', { a: current.rows.length, b: report.rowCount })}</span>
        </div>
      )}

      {current && report && remaining > 0 && (
        <p className="report-print-note">
          {[
            t('reports.product.printPartial', { a: current.rows.length, b: report.rowCount }),
            !search && t('reports.product.printTotals'),
            exportable && t('reports.product.printXlsx'),
          ]
            .filter(Boolean)
            .join(' ')}
        </p>
      )}
    </ReportFrame>
  )
}
