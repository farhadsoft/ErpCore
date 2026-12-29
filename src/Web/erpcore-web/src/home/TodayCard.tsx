import { useEffect, useState } from 'react'
import { useIntl } from 'react-intl'
import { ForbiddenError } from '../auth/apiFetch'
import { useAuth } from '../auth/AuthProvider'
import { can, isLimited } from '../auth/session'
import { LoadError } from '../components/states'
import { useDisplayFormat } from '../i18n/displayFormat'
import { formatMoney } from '../i18n/format'
import { message, type MessageKey } from '../i18n/locale'
import { getShopsDay } from '../reporting/api'
import { useVatWords } from '../sales/useVatWords'

type OnOpen = (sectionId: string, itemId: string, recordId?: string) => void

/**
 * "Today" above Home's section cards (ERPCO-809): what each shop sold and took. For a member who may read both and is not limited
 * to a shop. It reads on its own, so the rest of Home never waits for it.
 */
export function TodayCard({ onOpen }: { onOpen: OnOpen }) {
  const { user } = useAuth()
  return can(user, 'reporting.sales') && can(user, 'payments.read') && !isLimited(user) ? <Today onOpen={onOpen} /> : null
}

function Today({ onOpen }: { onOpen: OnOpen }) {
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
    </section>
  )
}
