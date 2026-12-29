import { useEffect, useState, type ReactNode } from 'react'
import { useIntl } from 'react-intl'
import { ProductName } from '../catalog/ProductName'
import { MoneyText, useDisplayFormat } from '../i18n/displayFormat'
import { formatAmount, formatDate } from '../i18n/format'
import { message, type MessageKey } from '../i18n/locale'
import { getJson, withQuery, type Movement } from '../journal/api'
import { useReason } from '../i18n/useProblemTitle'
import { useRecordSummaries } from '../metadata/useRecordNames'
import { quantityText } from '../reporting/quantityText'
import { DocumentDialog } from './DocumentDialog'
import { useAuth } from '../auth/AuthProvider'
import { isLimited } from '../auth/session'

type Entry = {
  id: string
  date: string
  description: string
  currency: string
  lines: { lineNo: number; accountCode: string; accountName: string; debit: string; credit: string }[]
}

const KINDS: Record<Movement['kind'], MessageKey> = {
  receipt: 'journal.movement.receipt',
  issue: 'journal.movement.issue',
  transfer: 'journal.movement.transfer',
  count_adjustment: 'journal.movement.countAdjustment',
  opening: 'journal.movement.opening',
  opening_cancel: 'journal.movement.openingCancel',
  receipt_cancel: 'journal.movement.receiptCancel',
}

type Loaded<T> = { rows: T[] } | { error: string } | null

/** One half of the panel: each asks on its own, so a user who may read only one of them still sees it. */
function useRows<T>(load: (signal: AbortSignal) => Promise<T[]>): Loaded<T> {
  const reason = useReason('journal.forbidden')
  const [loaded, setLoaded] = useState<Loaded<T>>(null)
  useEffect(() => {
    const abort = new AbortController()
    load(abort.signal).then(
      (rows) => !abort.signal.aborted && setLoaded({ rows }),
      (cause: unknown) => !abort.signal.aborted && setLoaded({ error: reason(cause) }),
    )
    return () => abort.abort()
    // Asked once per opening of the panel.
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [])
  return loaded
}

function Section<T>({ title, loaded, children }: { title: MessageKey; loaded: Loaded<T>; children: (rows: T[]) => ReactNode }) {
  const intl = useIntl()
  return (
    <section>
      <h4>{intl.formatMessage(message(title))}</h4>
      {!loaded ? (
        <p className="muted" role="status">
          {intl.formatMessage(message('sales.list.loading'))}
        </p>
      ) : 'error' in loaded ? (
        <p role="alert" className="error">
          {loaded.error}
        </p>
      ) : loaded.rows.length === 0 ? (
        <p className="muted">{intl.formatMessage(message('movements.none'))}</p>
      ) : (
        children(loaded.rows)
      )}
    </section>
  )
}

async function stockOf(sourceType: string, sourceId: string, signal: AbortSignal): Promise<Movement[]> {
  const rows: Movement[] = []
  let cursor: string | null = null
  do {
    const page: { items: Movement[]; nextCursor: string | null } = await getJson(
      withQuery('/api/inventory/movements', { sourceType, sourceId, cursor, limit: 200 }),
      signal,
    )
    rows.push(...page.items)
    cursor = page.nextCursor
  } while (cursor)
  return rows
}

/** What one movement row shows. */
type StockRow = Pick<Movement, 'id' | 'kind' | 'productId' | 'warehouseName' | 'quantity' | 'totalCost'>

export function StockMovementsTable({ rows, products }: { rows: StockRow[]; products: ReturnType<typeof useRecordSummaries> }) {
  const intl = useIntl()
  const format = useDisplayFormat()
  const missing = intl.formatMessage(message('sales.missing'))
  const label = (key: MessageKey) => intl.formatMessage(message(key))
  // The server leaves the costs out for a user it does not show them to. On a phone each movement is a block
  // (phone.css), so every cell says what it is.
  const withCost = rows.some((row) => row.totalCost !== undefined && row.totalCost !== null)

  return (
    <table className="document-lines movements stock-movements">
      <thead>
        <tr>
          <th>{label('journal.column.movement')}</th>
          <th>{label('journal.column.product')}</th>
          <th>{label('journal.column.warehouse')}</th>
          <th className="amount">{label('journal.column.quantity')}</th>
          {withCost && <th className="amount">{label('journal.column.totalCost')}</th>}
        </tr>
      </thead>
      <tbody>
        {rows.map((row) => (
          <tr key={row.id}>
            <td data-label={label('journal.column.movement')}>{label(KINDS[row.kind])}</td>
            <td data-card="title">
              <ProductName product={products[row.productId]} />
            </td>
            <td data-label={label('journal.column.warehouse')}>{row.warehouseName || missing}</td>
            <td className="amount" data-label={label('journal.column.quantity')}>
              {quantityText(intl, format, row.quantity, products[row.productId]?.unit ?? null)}
            </td>
            {withCost && (
              <td className="amount" data-label={label('journal.column.totalCost')}>
                {row.totalCost ? <MoneyText amount={row.totalCost.amount} currency={row.totalCost.currency} /> : missing}
              </td>
            )}
          </tr>
        ))}
      </tbody>
    </table>
  )
}

/** "Hərəkətlər": the journal entries and the stock movements a posted document made. */
export function MovementsDialog({
  sourceType,
  sourceId,
  onClose,
}: {
  sourceType: 'sales.invoice' | 'sales.credit_note'
  sourceId: string
  onClose: () => void
}) {
  const intl = useIntl()
  const format = useDisplayFormat()
  // The journal is the whole company's: the host refuses it to a member limited to some shops (GH #620).
  const limited = isLimited(useAuth().user)
  const entries = useRows<Entry>(async (signal) => {
    if (limited) return []
    const answer = await getJson<{ items: Entry[] }>(withQuery('/api/ledger/entries', { sourceType, sourceId }), signal)
    return answer.items
  })
  const stock = useRows<Movement>((signal) => stockOf(sourceType, sourceId, signal))
  const products = useRecordSummaries('product', stock && 'rows' in stock ? stock.rows.map((row) => row.productId) : [])
  const label = (key: MessageKey) => intl.formatMessage(message(key))

  return (
    <DocumentDialog title={label('form.action.more')} onClose={onClose}>
      {!limited && (
        <Section title="movements.ledger" loaded={entries}>
          {(rows) =>
            rows.map((entry) => (
              <table key={entry.id} className="document-lines movements">
                <caption>{[formatDate(entry.date, format), entry.description, entry.currency].join(' · ')}</caption>
                <thead>
                  <tr>
                    <th colSpan={2}>{label('movements.account')}</th>
                    <th className="amount">{label('movements.debit')}</th>
                    <th className="amount">{label('movements.credit')}</th>
                  </tr>
                </thead>
                <tbody>
                  {entry.lines.map((line) => (
                    <tr key={line.lineNo}>
                      <td>{line.accountCode}</td>
                      <td>{line.accountName}</td>
                      <td className="amount">{formatAmount(line.debit, format)}</td>
                      <td className="amount">{formatAmount(line.credit, format)}</td>
                    </tr>
                  ))}
                </tbody>
              </table>
            ))
          }
        </Section>
      )}
      <Section title="movements.stock" loaded={stock}>
        {(rows) => <StockMovementsTable rows={rows} products={products} />}
      </Section>
      <div className="modal-actions">
        <button type="button" className="journal-button" onClick={onClose}>
          {label('movements.close')}
          <kbd aria-hidden="true">Esc</kbd>
        </button>
      </div>
    </DocumentDialog>
  )
}
