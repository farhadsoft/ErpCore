import { useEffect, useId, useState } from 'react'
import { useIntl } from 'react-intl'
import { useAuth } from '../auth/AuthProvider'
import { useWindowState } from '../components/windowContext'
import { useDisplayFormat } from '../i18n/displayFormat'
import { formatDate, formatDateTime } from '../i18n/format'
import { message, type MessageKey } from '../i18n/locale'
import type { PriceList } from '../journal/api'
import { Pager } from '../journal/Pager'
import { useMemberNames } from '../journal/useMemberNames'
import { useRecordRefusal } from '../metadata/useRecordRefusal'
import { HISTORY_PAGE, readPriceHistory, type PriceHistoryRow } from './prices'
import { priceText } from './priceText'

/** Every price the product was given, the newest first (decision 172). `lists` are those the member may see. */
export function ProductPriceHistory({
  productId,
  lists,
  onOpenDocument,
}: {
  productId: string
  lists: PriceList[]
  onOpenDocument?: (id: string) => void
}) {
  const intl = useIntl()
  // Two product cards can be open in two windows: each heading needs its own id.
  const titleId = useId()
  const t = (key: MessageKey, values?: Record<string, string | number>) => intl.formatMessage(message(key), values)
  const format = useDisplayFormat()
  const refusal = useRecordRefusal()
  const { user } = useAuth()
  const { visit } = useWindowState()
  const names = useMemberNames(true)
  const [offset, setOffset] = useState(0)
  const [attempt, setAttempt] = useState(0)
  const [page, setPage] = useState<{ total: number; offset: number; rows: PriceHistoryRow[] } | null>(null)
  const [failure, setFailure] = useState<{ cause: unknown } | null>(null)

  useEffect(() => {
    const abort = new AbortController()
    readPriceHistory(productId, offset, abort.signal).then(
      (found) => {
        if (abort.signal.aborted) return
        setFailure(null)
        setPage({ ...found, offset })
      },
      (cause: unknown) => !abort.signal.aborted && setFailure({ cause }),
    )
    return () => abort.abort()
    // `visit`: a document posted in another window shows when this one is shown again.
  }, [productId, offset, attempt, visit])

  if (!failure && !page?.total) return null
  const missing = t('sales.missing')
  const person = (id: string | null) => (id && (names.get(id) ?? (id === user?.userId ? user.email : null))) || missing
  const source = (row: PriceHistoryRow) => {
    if (row.kind === 'card') return t('priceHistory.card')
    const { documentId } = row
    const number = row.number ?? missing
    return documentId && onOpenDocument ? (
      <button type="button" className="link-button" onClick={() => onOpenDocument(documentId)}>
        {number}
      </button>
    ) : (
      number
    )
  }

  return (
    <section className="price-history" aria-labelledby={titleId}>
      <h3 id={titleId}>
        {t('priceHistory.title')}
        {page && ` (${page.total})`}
      </h3>
      {failure && (
        <p role="alert" className="error">
          {t('product.price.failed', { reason: refusal.text(failure.cause) })}{' '}
          <button type="button" onClick={() => setAttempt((now) => now + 1)}>
            {t('record.reload')}
          </button>
        </p>
      )}
      {page && page.total > 0 && (
        <div className="journal">
          <table className="journal-table" data-cards>
            <thead>
              <tr>
                <th scope="col">{t('product.price.from')}</th>
                <th scope="col">{t('priceHistory.postedAt')}</th>
                <th scope="col">{t('priceSetting.document')}</th>
                {lists.map((list) => (
                  <th key={list.id} scope="col" className="amount">
                    {list.name}
                  </th>
                ))}
                <th scope="col">{t('priceHistory.postedBy')}</th>
              </tr>
            </thead>
            <tbody>
              {page.rows.map((row, index) => (
                <tr key={page.offset + index} className={row.status === 'unposted' ? 'muted' : undefined}>
                  <td className="price-history-from" data-label={t('priceHistory.validFrom')}>
                    {formatDate(row.validFrom, format)}
                  </td>
                  <td data-label={t('priceHistory.postedAt')}>{row.setAt ? formatDateTime(row.setAt, format) : missing}</td>
                  <td data-card="title">
                    {source(row)}
                    {row.status === 'unposted' && <> <small className="tag price-history-off">{t('journal.status.cancelled')}</small></>}
                  </td>
                  {lists.map((list) => {
                    const own = row.prices.find((price) => price.priceListId === list.id)
                    return (
                      <td key={list.id} className="amount" data-label={list.name} data-empty={own ? undefined : ''}>
                        {own ? priceText(own.price, format) : missing}
                        {own?.inForce && <small className="in-force"> {t('priceWarn.inForce')}</small>}
                      </td>
                    )
                  })}
                  <td data-label={t('priceHistory.postedBy')}>{person(row.setBy)}</td>
                </tr>
              ))}
            </tbody>
          </table>
          {page.total > HISTORY_PAGE && (
            <Pager
              range={`${page.offset + 1}–${page.offset + page.rows.length}`}
              hasPrev={offset > 0}
              hasNext={offset + HISTORY_PAGE < page.total}
              onPrev={() => setOffset(Math.max(0, offset - HISTORY_PAGE))}
              onNext={() => setOffset(offset + HISTORY_PAGE)}
            />
          )}
        </div>
      )}
    </section>
  )
}
