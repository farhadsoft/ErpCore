import { useEffect, useState } from 'react'
import { useIntl } from 'react-intl'
import { ForbiddenError } from '../auth/apiFetch'
import { useAuth } from '../auth/AuthProvider'
import { can, isLimited } from '../auth/session'
import { LoadError } from '../components/states'
import { useDisplayFormat } from '../i18n/displayFormat'
import { formatMoney } from '../i18n/format'
import { message, type MessageKey } from '../i18n/locale'
import { useRead } from '../ledger/useRead'
import { getShopsDay } from '../reporting/api'
import { useVatWords } from '../sales/useVatWords'
import { listTills, type Till } from '../tills/api'

type OnOpen = (sectionId: string, itemId: string, recordId?: string) => void

/**
 * "Today" above Home's section cards (ERPCO-809): what each shop sold and took, and for a member who may read the tills what
 * should be in them now. For a member who may read sales and money and is not limited to a shop. It reads on its own, so the
 * rest of Home never waits for it.
 */
export function TodayCard({ onOpen }: { onOpen: OnOpen }) {
  const { user } = useAuth()
  return can(user, 'reporting.sales') && can(user, 'payments.read') && !isLimited(user) ? <Today onOpen={onOpen} /> : null
}

function Today({ onOpen }: { onOpen: OnOpen }) {
  const { user } = useAuth()
  const intl = useIntl()
  const words = useVatWords()
  const t = (key: MessageKey) => intl.formatMessage(message(words(key)))
  const format = useDisplayFormat()
  const [attempt, setAttempt] = useState(0)
  const [read, setRead] = useState<{ data: Awaited<ReturnType<typeof getShopsDay>> } | { cause: unknown } | null>(null)

  useEffect(() => {
    const abort = new AbortController()
    getShopsDay(abort.signal).then(
      (data) => !abort.signal.aborted && setRead({ data }),
      (cause: unknown) => !abort.signal.aborted && setRead({ cause }),
    )
    return () => abort.abort()
  }, [attempt])

  // The right was taken away since the member signed in.
  if (read && 'cause' in read && read.cause instanceof ForbiddenError) return null

  function again() {
    setRead(null)
    setAttempt(attempt + 1)
  }

  function figures() {
    if (!read) return <p role="status" className="muted">{t('dashboard.loading')}</p>
    if ('cause' in read) return <LoadError text={t('home.today.failed')} onRetry={again} cause={read.cause} />
    const { currency, day } = read.data
    if (day.shops.length === 0) return <p className="muted">{t('dashboard.day.none')}</p>
    const amounts = ({ sales, money }: { sales: string | null; money: string | null }) => (
      <>
        <td className="amount">{formatMoney(sales ?? '0', currency, format)}</td>
        <td className="amount">{formatMoney(money ?? '0', currency, format)}</td>
      </>
    )
    return (
      <>
        <table>
          <thead>
            <tr>
              <th scope="col">{t('dashboard.day.shop')}</th>
              <th scope="col" className="amount">{t('dashboard.day.sales.noVat')}</th>
              <th scope="col" className="amount">{t('home.today.money')}</th>
            </tr>
          </thead>
          <tbody>
            {day.shops.map(({ warehouseId, name, ...shop }) => (
              <tr key={warehouseId ?? ''}>
                <th scope="row">
                  {warehouseId ? (
                    <button type="button" className="home-link" onClick={() => onOpen('sales', 'sales.receipts', warehouseId)}>
                      {name}
                    </button>
                  ) : (
                    t('dashboard.day.noShop')
                  )}
                </th>
                {amounts(shop)}
              </tr>
            ))}
          </tbody>
          <tfoot>
            <tr>
              <th scope="row">{t('dashboard.day.total')}</th>
              {amounts(day)}
            </tr>
          </tfoot>
        </table>
        <p className="muted">
          {t('dashboard.day.note.sales')} {t('home.today.note.money')}
        </p>
      </>
    )
  }

  return (
    <section className="home-card home-today" aria-labelledby="home-today-title">
      <header className="home-card-heading">
        <h3 id="home-today-title">{t('home.today.title')}</h3>
        <button type="button" className="home-link" onClick={() => onOpen('sales', 'sales.dayTotal')}>
          {t('dayTotal.tab')} <span aria-hidden="true">→</span>
        </button>
      </header>
      {figures()}
      {can(user, 'payments.out') && <InTills onOpen={onOpen} />}
    </section>
  )
}

/** What should be in each till now (decision 222): the figure of the day's end, without going there. */
function InTills({ onOpen }: { onOpen: OnOpen }) {
  const intl = useIntl()
  const format = useDisplayFormat()
  const t = (key: MessageKey) => intl.formatMessage(message(key))
  const tills = useRead('home-tills', listTills)

  if (tills.failure instanceof ForbiddenError) return null
  if (tills.failure !== null) return <LoadError text={t('home.today.tills.failed')} onRetry={tills.retry} cause={tills.failure} />
  if (!tills.data) return <p role="status" className="muted">{t('dashboard.loading')}</p>
  const { rows, total, currency } = tills.data
  // As on the day's end: a closed shop or the cash of no shop is named only while money was recorded in it.
  const listed = rows.filter((row) => row.hasMoney || (row.warehouseId !== null && row.active))
  if (listed.length === 0) return null
  const nameOf = (till: Till) => {
    const name = till.name ?? t('till.noShop')
    return till.active || till.warehouseId === null ? name : intl.formatMessage(message('till.closed'), { name })
  }

  return (
    <table className="home-tills">
      <thead>
        <tr>
          <th scope="col">{t('home.today.till')}</th>
          <th scope="col" className="amount">{t('dayTotal.inTills')}</th>
        </tr>
      </thead>
      <tbody>
        {listed.map((till) => (
          <tr key={till.warehouseId ?? ''}>
            <th scope="row">
              <button type="button" className="home-link" onClick={() => onOpen('cash', 'cash.tills')}>
                {nameOf(till)}
              </button>
            </th>
            <td className="amount">{formatMoney(till.balance, currency, format)}</td>
          </tr>
        ))}
      </tbody>
      {total !== null && listed.length > 1 && (
        <tfoot>
          <tr>
            <th scope="row">{t('dashboard.day.total')}</th>
            <td className="amount">{formatMoney(total, currency, format)}</td>
          </tr>
        </tfoot>
      )}
    </table>
  )
}
