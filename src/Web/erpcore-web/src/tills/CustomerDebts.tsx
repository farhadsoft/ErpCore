import { useId, useState } from 'react'
import { useIntl } from 'react-intl'
import { useAuth } from '../auth/AuthProvider'
import { can, isLimited } from '../auth/session'
import { LoadError } from '../components/states'
import { PaidNotice } from '../documents/PaidNotice'
import { PaymentDialog } from '../documents/PaymentDialog'
import { MoneyText, useDisplayFormat } from '../i18n/displayFormat'
import { formatDate } from '../i18n/format'
import { message, type MessageKey } from '../i18n/locale'
import type { Payment } from '../journal/api'
import { addDecimals } from '../journal/decimal'
import { useReason } from '../i18n/useProblemTitle'
import { useRead } from '../ledger/useRead'
import { ActionKeys } from '../sales/actionKeys'
import { useCompanyToday } from '../today'
import { readOpeningDebts, type OpeningDebt } from './api'
import { nonZero, unpaidFirst } from './OpeningDebts'

const WAITING: Partial<Record<OpeningDebt['books'], MessageKey>> = { pending: 'expense.books.pending', failed: 'expense.books.failed' }

/**
 * What one customer still owes from before ErpCore, on the customer's card. Nothing is shown for a customer with no such debt, to
 * a member who may not read payments, or to one limited to shops: the server refuses that member's payment of an old debt.
 */
export function CustomerDebts({
  customerId,
  refresh = 0,
  onChanged,
}: {
  customerId: string
  /** Changes when the sum above took money: the debts are read again. */
  refresh?: number
  /** A debt was paid from this table, or may have been. */
  onChanged?: () => void
}) {
  const intl = useIntl()
  const format = useDisplayFormat()
  const { user } = useAuth()
  const reason = useReason('journal.forbidden')
  const titleId = useId()
  const label = (key: MessageKey) => intl.formatMessage(message(key))
  const reads = can(user, 'payments.read') && !isLimited(user)
  const pays = reads && can(user, 'payments.write')
  const [version, setVersion] = useState(0)
  const [keys] = useState(() => new ActionKeys())
  const [paying, setPaying] = useState<OpeningDebt | null>(null)
  const [paid, setPaid] = useState<Payment | null>(null)
  const read = useRead(reads ? `customerDebts:${customerId}:${version}:${refresh}` : null, (signal) => readOpeningDebts(signal, customerId))
  // The block stays while the debts are read again.
  const [shown, setShown] = useState(read.data)
  if (read.data && read.data !== shown) setShown(read.data)
  const rows = shown?.rows ?? []
  const today = useCompanyToday(undefined, rows.length > 0)

  if (read.failure !== null) {
    return (
      <LoadError
        text={intl.formatMessage(message('journal.error'), { reason: reason(read.failure) })}
        cause={read.failure}
        onRetry={read.retry}
      />
    )
  }
  if (rows.length === 0) return null

  const left = addDecimals(rows.map((row) => row.remaining))
  const reread = () => {
    setPaying(null)
    setVersion((current) => current + 1)
    onChanged?.()
  }

  return (
    <section className="party-panel customer-debts" aria-labelledby={titleId}>
      {paid && (
        <PaidNotice key={paid.id} of={{ payment: paid }} onClose={() => setPaid(null)} />
      )}
      <div className="party-panel-bar">
        <h3 id={titleId}>{label('debts.card.title')}</h3>
        <span className="muted">({rows.length})</span>
        <span className="muted">{label('debts.card.note')}</span>
        {left !== null && (
          <span className="customer-debts-left">
            {label('opening.debt.leftTotal')}{' '}
            <strong>
              <MoneyText amount={left} currency={rows[0].currency} />
            </strong>
          </span>
        )}
      </div>
      <div className="records">
        <table className="journal-table" data-cards aria-labelledby={titleId}>
          <thead>
            <tr>
              <th>{label('journal.column.number')}</th>
              <th>{label('opening.debt.documentDate')}</th>
              <th>{label('opening.debt.dueDate')}</th>
              <th className="amount">{label('opening.debt.debt')}</th>
              <th className="amount">{label('opening.debt.paid')}</th>
              <th className="amount">{label('opening.debt.left')}</th>
              <th>{label('debts.card.state')}</th>
              <th>
                <span className="visually-hidden">{label('opening.debt.actions')}</span>
              </th>
            </tr>
          </thead>
          <tbody>
            {unpaidFirst(rows).map((row) => {
              const owes = nonZero(row.remaining)
              const overdue = owes && row.dueDate !== null && today !== '' && row.dueDate < today
              const state = WAITING[row.books] ?? (!owes ? 'payment.state.paid' : nonZero(row.paid) ? 'payment.state.partial' : 'payment.state.unpaid')
              const offers = pays && owes && row.books === 'posted'
              return (
                <tr key={row.id}>
                  <td data-card="title" data-label={label('journal.column.number')}>
                    {row.number}
                  </td>
                  <td data-label={label('opening.debt.documentDate')}>{formatDate(row.documentDate, format)}</td>
                  <td data-label={label('opening.debt.dueDate')}>
                    {row.dueDate === null ? '—' : formatDate(row.dueDate, format)}
                    {overdue && <strong className="field-error"> {label('opening.debt.overdue')}</strong>}
                  </td>
                  <td className="amount" data-label={label('opening.debt.debt')}>
                    <MoneyText amount={row.amount} currency={row.currency} />
                  </td>
                  <td className="amount" data-label={label('opening.debt.paid')}>
                    <MoneyText amount={row.paid} currency={row.currency} />
                  </td>
                  <td className="amount" data-card="amount" data-label={label('opening.debt.left')}>
                    <strong>
                      <MoneyText amount={row.remaining} currency={row.currency} />
                    </strong>
                  </td>
                  <td data-label={label('debts.card.state')}>{label(state)}</td>
                  <td data-empty={!offers || undefined}>
                    {offers && (
                      <button
                        type="button"
                        className="journal-button opening-debt-pay"
                        aria-label={`${label('opening.debt.pay')}: ${row.customerName}, ${row.number}`}
                        onClick={() => {
                          setPaid(null)
                          setPaying(row)
                        }}
                      >
                        {label('opening.debt.pay')}
                      </button>
                    )}
                  </td>
                </tr>
              )
            })}
          </tbody>
        </table>
      </div>
      {paying && (
        <PaymentDialog
          debt={paying}
          keys={keys}
          // A lost or refused answer can leave the list old: read it again.
          onClose={reread}
          onPaid={(payment) => {
            reread()
            setPaid(payment)
          }}
        />
      )}
    </section>
  )
}
