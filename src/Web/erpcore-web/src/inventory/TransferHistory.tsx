import { useIntl } from 'react-intl'
import { useDisplayFormat, MoneyText } from '../i18n/displayFormat'
import { formatDate, formatDateTime } from '../i18n/format'
import { message, type MessageKey } from '../i18n/locale'
import { quantityText } from '../reporting/quantityText'
import type { StockDocument, TransferReceipt } from './api'
import type { LineSeries, Products } from './TransferView'

/** What a history line says of one quantity; a confirmed return and goods as sent need no word. */
const OUTCOMES: Record<string, MessageKey> = {
  damaged_in: 'transit.history.damagedIn',
  damaged_back: 'transit.history.damagedBack',
  short: 'transit.history.short',
  extra: 'transit.history.extra',
}

/** A receipt that was as sent is said by its heading alone. */
export function headingOf(receipt: TransferReceipt): MessageKey {
  if (receipt.kind === 'written_off') return 'transit.history.writtenOff'
  if (receipt.kind === 'returned') {
    return receipt.lines.some((line) => line.outcome === 'back_marked') ? 'transit.history.returnedReceived' : 'transit.history.returned'
  }
  return receipt.lines.every((line) => line.outcome === 'good') ? 'transit.history.received' : 'transit.history.receivedDiffering'
}

export function TransferHistory({
  document,
  products,
  series,
}: {
  document: StockDocument
  products: Products
  series: LineSeries
}) {
  const intl = useIntl()
  const format = useDisplayFormat()
  const text = (key: MessageKey) => intl.formatMessage(message(key))
  // Goods that were not sent have no line number, so no series to name.
  const named = (productId: string, lineNo?: number | null) => {
    const product = products[productId]?.name || text('sales.missing')
    const name = lineNo == null ? undefined : series[lineNo]
    return name ? intl.formatMessage(message('series.ofProduct'), { product, series: name }) : product
  }
  return (
    <section className="transfer-history">
      <h3>{text('transit.history')}</h3>
      <ol>
        <li>
          <p>
            <b>{text('transit.sent')}</b> <span>{formatDate(document.documentDate, format)}</span>{' '}
            <span className="muted">{document.employeeName}</span>
          </p>
        </li>
        {(document.receipts ?? []).map((receipt) => (
          <li key={receipt.id}>
            <p>
              <b>{text(headingOf(receipt))}</b> <span>{formatDateTime(receipt.recordedAt, format)}</span>{' '}
              <span className="muted">{receipt.employeeName}</span>
            </p>
            {receipt.lines
              .filter((line) => line.outcome !== 'good')
              .map((line, index) => (
                <p key={index}>
                  {named(line.productId, line.lineNo)}
                  {': '}
                  {quantityText(intl, format, line.quantity, products[line.productId]?.unit ?? null)}
                  {OUTCOMES[line.outcome] ? ` ${text(line.outcome === 'short' && line.reason === 'wrong_goods' ? 'transit.history.wrongGoods' : OUTCOMES[line.outcome])}` : ''}
                  {line.cost && receipt.kind === 'written_off' ? (
                    <>
                      {' · '}
                      <MoneyText amount={line.cost.amount} currency={line.cost.currency} />
                    </>
                  ) : null}
                  {line.note ? ` — ${line.note}` : ''}
                </p>
              ))}
            {receipt.note && <p>{receipt.note}</p>}
          </li>
        ))}
      </ol>
    </section>
  )
}
