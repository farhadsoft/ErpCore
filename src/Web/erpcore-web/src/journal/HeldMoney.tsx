import { useIntl } from 'react-intl'
import { ForbiddenError } from '../auth/apiFetch'
import { EmptyState, LoadError, NoPermission, Skeleton } from '../components/states'
import { message, type MessageKey } from '../i18n/locale'
import { getHeldMoney, type HeldMoney as Held } from './api'
import { DayPicker } from './DayPicker'
import { OrderAmounts } from './OrderAmounts'
import { useJournal } from './useJournal'

type Props = {
  /** Empty is the company's today. */
  date: string
  onChoose: (date: string) => void
  /** The member works in some warehouses only, and the server lists the orders of those. */
  limited: boolean
  onOpenOrder?: (id: string) => void
}

/** The customer orders that hold money at the end of a date, and the advances from the old program. Every figure is the server's. */
export function HeldMoney({ date, onChoose, limited, onOpenOrder }: Props) {
  const intl = useIntl()
  const t = (key: MessageKey) => intl.formatMessage(message(key))
  const journal = useJournal<Held>(
    date,
    async (_cursor, signal) => ({ rows: [await getHeldMoney(date, signal)], next: null }),
    'journal.forbidden',
  )
  const held = journal.rows[0]

  if (journal.cause instanceof ForbiddenError) return <NoPermission text={t('journal.forbidden')} onRetry={journal.reload} />

  return (
    <div className="journal-panel day-total" aria-busy={journal.loading}>
      <div className="journal-filters day-filters">
        <DayPicker date={date || (held?.date ?? '')} onChoose={onChoose} />
      </div>
      <p className="day-note">
        {t('held.note')}
        {limited && <strong> {t('held.ownShops')}</strong>}
      </p>
      {journal.error && <LoadError text={journal.error} cause={journal.cause} onRetry={journal.reload} />}
      {journal.loading && <Skeleton />}
      {held && held.orders.length + held.openingAdvances.length === 0 && <EmptyState title={t('held.empty')} />}
      {held && held.orders.length + held.openingAdvances.length > 0 && (
        <OrderAmounts
          name={t('dayTotal.tabHeld')}
          amountLabel="held.column"
          orders={held.orders}
          oldAdvances={held.openingAdvances}
          total={held.total}
          currency={held.currency}
          onOpenOrder={onOpenOrder}
        />
      )}
    </div>
  )
}
