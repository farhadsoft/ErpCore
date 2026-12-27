import { useEffect, useState } from 'react'
import { useIntl } from 'react-intl'
import { useAuth } from '../auth/AuthProvider'
import { can } from '../auth/session'
import { useDisplayFormat } from '../i18n/displayFormat'
import { formatDate } from '../i18n/format'
import { message, type MessageKey } from '../i18n/locale'
import { getStockDocument, type StockDocument } from '../inventory/api'
import { documentMarks } from '../inventory/transit'
import { TransitMarks } from '../inventory/TransitMark'
import type { OrderTransfer } from '../sales/orderSend'

type Props = {
  transfers: readonly OrderTransfer[]
  /** One line each, under the send window's "nothing is left"; else a table under the order's lines. */
  compact?: boolean
  warehouseName: (id: string) => string | undefined
  /** Opens a transfer; without it the numbers are plain text. */
  onOpen?: (documentId: string) => void
}

/** The transfers made for an order: where each left from and where it stands. */
export function OrderTransfers({ transfers, compact, warehouseName, onOpen }: Props) {
  const intl = useIntl()
  const format = useDisplayFormat()
  // Without inventory.read, or for a warehouse the member may not see, the source and the state stay "—".
  const mayRead = can(useAuth().user, 'inventory.read')
  const [documents, setDocuments] = useState<Readonly<Record<string, StockDocument>>>({})
  const wanted = transfers.map((transfer) => transfer.documentId).join(',')
  useEffect(() => {
    if (!mayRead || !wanted) return
    const abort = new AbortController()
    for (const id of wanted.split(',')) {
      getStockDocument(id, abort.signal).then(
        (document) => !abort.signal.aborted && setDocuments((current) => ({ ...current, [id]: document })),
        () => undefined,
      )
    }
    return () => abort.abort()
  }, [wanted, mayRead])

  const t = (key: MessageKey) => intl.formatMessage(message(key))
  const missing = t('sales.missing')
  const link = (transfer: OrderTransfer) => {
    const name = transfer.number ?? t('nav.item.transfer')
    return onOpen ? (
      <button type="button" className="link-button" onClick={() => onOpen(transfer.documentId)}>
        {name}
      </button>
    ) : (
      name
    )
  }
  const state = (transfer: OrderTransfer) => {
    const document = documents[transfer.documentId]
    return document ? <TransitMarks marks={documentMarks(document)} /> : missing
  }

  if (compact) {
    return (
      <ul className="order-sent">
        {transfers.map((transfer) => (
          <li key={transfer.documentId}>
            {link(transfer)} <span className="muted">· {formatDate(transfer.documentDate, format)} ·</span> {state(transfer)}
          </li>
        ))}
      </ul>
    )
  }
  return (
    <div className="records">
      <table className="document-lines movements order-invoices">
        <caption>{t('order.send.transfers')}</caption>
        <thead>
          <tr>
            <th scope="col">{t('order.send.document')}</th>
            <th scope="col">{t('journal.column.date')}</th>
            <th scope="col">{t('posting.from')}</th>
            <th scope="col">{t('order.invoices.state')}</th>
          </tr>
        </thead>
        <tbody>
          {transfers.map((transfer) => {
            const from = documents[transfer.documentId]?.warehouseId
            return (
              <tr key={transfer.documentId}>
                <td>{link(transfer)}</td>
                <td>{formatDate(transfer.documentDate, format)}</td>
                <td>{(from && warehouseName(from)) || missing}</td>
                <td>{state(transfer)}</td>
              </tr>
            )
          })}
        </tbody>
      </table>
    </div>
  )
}
