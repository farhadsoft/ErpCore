import { useEffect, useRef, useState } from 'react'
import { FormattedMessage, useIntl } from 'react-intl'
import { useAuth } from '../auth/AuthProvider'
import { can, isLimited } from '../auth/session'
import { useDocuments } from '../components/documentWindows'
import { LoadError, Skeleton } from '../components/states'
import { PaymentDialog } from '../documents/PaymentDialog'
import { MoneyText, useDisplayFormat } from '../i18n/displayFormat'
import { formatDate, formatMoney } from '../i18n/format'
import { message, type MessageKey } from '../i18n/locale'
import { useRead } from '../ledger/useRead'
import { ActionKeys } from '../sales/actionKeys'
import { readShopTill } from '../tills/api'
import { DayLines } from '../tills/DayLines'
import { useCompanyToday } from '../today'
import { getSoldUnpaid, type SoldUnpaid } from './api'
import { useReason } from '../i18n/useProblemTitle'

type Props = {
  /** The one shop the day total is read for. */
  warehouseId: string
  /** The date picked; empty for the company's today. */
  date: string
  /** Shows what should be in the till as one large figure above its lines. */
  lead?: boolean
  /** The till's opening cash is not entered yet. */
  notStarted?: boolean
  /** A payment was taken from the list: what was recorded for the day has changed. */
  onPaid: () => void
  /** Opens the count of this till; left out where it is not counted: another day, a closed shop, no right to record money. */
  onCount?: (currency: string) => void
  /** The company's money, for the count. */
  currency?: string
}

/**
 * The end of one shop's day (decision 183): what should be in its till, and what was sold on the date and is not paid for. The
 * till is for today only, and is shown to a member limited to the shop or holding the right to money paid out.
 */
export function ShopDay({ warehouseId, date, lead, notStarted, onPaid, onCount, currency }: Props) {
  const { user } = useAuth()
  const [version, setVersion] = useState(0)
  const today = useCompanyToday()
  const isToday = !date || date === today

  return (
    <div className="day-shop">
      {(isLimited(user) || can(user, 'payments.out')) && (
        <Till
          key={warehouseId}
          warehouseId={warehouseId}
          isToday={isToday}
          version={version}
          lead={lead}
          notStarted={notStarted}
        />
      )}
      {onCount && currency && (
        <p className="day-count">
          <button type="button" className="journal-button" onClick={() => onCount(currency)}>
            <FormattedMessage {...message('tillCount.title')} />
          </button>
        </p>
      )}
      <Unpaid
        warehouseId={warehouseId}
        date={date}
        isToday={isToday}
        version={version}
        onChanged={() => {
          setVersion((previous) => previous + 1)
          onPaid()
        }}
      />
    </div>
  )
}

function useLoadFailure() {
  const intl = useIntl()
  const reason = useReason('journal.forbidden')
  return (cause: unknown) => intl.formatMessage(message('journal.error'), { reason: reason(cause) })
}

function Till({
  warehouseId,
  isToday,
  version,
  lead,
  notStarted,
}: {
  warehouseId: string
  isToday: boolean
  version: number
  lead?: boolean
  notStarted?: boolean
}) {
  const intl = useIntl()
  const failed = useLoadFailure()
  const till = useRead(isToday ? `shop-till:${warehouseId}:${version}` : null, (signal) => readShopTill(warehouseId, signal))
  const heading = intl.formatMessage(message('dayTotal.inTill'))

  return (
    <div className="day-shop-till">
      {!isToday && <p className="day-note">{intl.formatMessage(message('dayTotal.inTillToday'))}</p>}
      {till.loading && <Skeleton />}
      {till.failure !== null && <LoadError text={failed(till.failure)} cause={till.failure} onRetry={till.retry} />}
      {till.data && <DayLines day={till.data} heading={heading} short lead={lead} />}
      {till.data && notStarted && <p className="muted">{intl.formatMessage(message('till.notStarted'))}</p>}
    </div>
  )
}

function Unpaid({
  warehouseId,
  date,
  isToday,
  version,
  onChanged,
}: {
  warehouseId: string
  date: string
  isToday: boolean
  version: number
  onChanged: () => void
}) {
  const failed = useLoadFailure()
  const read = useRead(`sold-unpaid:${warehouseId}:${date}:${version}`, (signal) => getSoldUnpaid(date, warehouseId, signal))
  // Kept here, above the list that is read again: a payment repeated after a lost answer must reuse its key.
  const [keys] = useState(() => new ActionKeys())
  const box = useRef<HTMLDivElement>(null)
  // The rows to go to, best first, once the list has been read again after the payment window.
  const wanted = useRef<string[] | null>(null)
  const invoices = read.data?.invoices

  useEffect(() => {
    const ids = wanted.current
    if (!ids || !invoices) return
    wanted.current = null
    // The person may have gone on meanwhile: focus is given back only when it was lost.
    if (document.activeElement && document.activeElement !== document.body) return
    const row = ids.find((id) => invoices.some((invoice) => invoice.invoiceId === id))
    const target = row ? `tr[data-invoice="${row}"] button.journal-button` : 'h3'
    box.current?.querySelector<HTMLElement>(target)?.focus()
  }, [invoices])

  return (
    <div className="day-shop-unpaid" ref={box}>
      {read.loading && <Skeleton />}
      {read.failure !== null && <LoadError text={failed(read.failure)} cause={read.failure} onRetry={read.retry} />}
      {read.data && (
        <Sold
          sold={read.data}
          warehouseId={warehouseId}
          isToday={isToday}
          keys={keys}
          onChanged={(next) => {
            wanted.current = next
            onChanged()
          }}
        />
      )}
    </div>
  )
}

function Sold({
  sold,
  warehouseId,
  isToday,
  keys,
  onChanged,
}: {
  sold: SoldUnpaid
  warehouseId: string
  isToday: boolean
  keys: ActionKeys
  /** The payment window closed; the invoices to give focus to, best first. */
  onChanged: (next: string[]) => void
}) {
  const intl = useIntl()
  const format = useDisplayFormat()
  const { user } = useAuth()
  const opens = can(user, 'sales.read')
  const takes = can(user, 'payments.write')
  const [paying, setPaying] = useState<SoldUnpaid['invoices'][number] | null>(null)
  const t = (key: MessageKey) => intl.formatMessage(message(key))
  const day = { date: formatDate(sold.date, format) }
  const heading = sold.invoices.length
    ? intl.formatMessage(message(isToday ? 'dayTotal.unpaid.today' : 'dayTotal.unpaid.date'), {
        ...day,
        count: sold.invoices.length,
        amount: sold.totals.map((total) => formatMoney(total.amount, total.currency, format)).join(', '),
      })
    : intl.formatMessage(message(isToday ? 'dayTotal.unpaid.noneToday' : 'dayTotal.unpaid.noneDate'), day)
  // After a payment the next row, after a cancel the same one; where that is gone, the nearest before it.
  const close = (paid: boolean) => {
    const ids = sold.invoices.map((invoice) => invoice.invoiceId)
    const from = ids.indexOf(paying?.invoiceId ?? '') + (paid ? 1 : 0)
    setPaying(null)
    // Money may have been recorded even where the answer was lost.
    onChanged([...ids.slice(from), ...ids.slice(0, from).reverse()])
  }

  return (
    <>
      <h3 className="day-heading" tabIndex={-1}>
        {heading}
      </h3>
      {sold.invoices.length > 0 && (
        <table className="journal-table day-unpaid" data-cards aria-label={heading}>
          <thead>
            <tr>
              <th scope="col">{t('dayTotal.unpaid.invoice')}</th>
              <th scope="col">{t('journal.column.customer')}</th>
              <th scope="col" className="amount">
                {t('journal.column.amount')}
              </th>
              <th scope="col" className="amount">
                {t('dayTotal.unpaid.left')}
              </th>
              {takes && (
                <th scope="col">
                  <span className="visually-hidden">{t('retail.unpaid.take')}</span>
                </th>
              )}
            </tr>
          </thead>
          <tbody>
            {sold.invoices.map((invoice) => (
              <tr key={invoice.invoiceId} data-invoice={invoice.invoiceId}>
                <td data-card="title" data-label={t('dayTotal.unpaid.invoice')}>
                  {opens ? <InvoiceLink id={invoice.invoiceId} number={invoice.number} /> : invoice.number}
                </td>
                <td data-label={t('journal.column.customer')}>{invoice.customerName}</td>
                <td className="amount" data-label={t('journal.column.amount')}>
                  <MoneyText amount={invoice.amount} currency={invoice.currency} />
                </td>
                <td className="amount" data-card="amount" data-label={t('dayTotal.unpaid.left')}>
                  <MoneyText amount={invoice.outstanding} currency={invoice.currency} />
                </td>
                {takes && (
                  <td>
                    <button type="button" className="journal-button" onClick={() => setPaying(invoice)}>
                      {t('retail.unpaid.take')}
                    </button>
                  </td>
                )}
              </tr>
            ))}
          </tbody>
        </table>
      )}
      {paying && (
        <PaymentDialog
          invoiceId={paying.invoiceId}
          number={paying.number}
          customerName={paying.customerName}
          warehouseId={warehouseId}
          keys={keys}
          onClose={() => close(false)}
          onPaid={() => close(true)}
        />
      )}
    </>
  )
}

/** The number that opens its invoice. */
function InvoiceLink({ id, number }: { id: string; number: string }) {
  const documents = useDocuments()
  return (
    <button type="button" className="journal-number" onClick={() => documents.open({ type: 'invoice', id })}>
      {number}
    </button>
  )
}
