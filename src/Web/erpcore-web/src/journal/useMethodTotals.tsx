import { useEffect, useState } from 'react'
import { useIntl } from 'react-intl'
import { useAuth } from '../auth/AuthProvider'
import { can } from '../auth/session'
import { LoadError } from '../components/states'
import { useWindowState } from '../components/windowContext'
import { MoneyText } from '../i18n/displayFormat'
import { message } from '../i18n/locale'
import { useReason } from '../i18n/useProblemTitle'
import { heavyReadRefusal } from '../reporting/heavyRead'
import { getJson, type MethodTotals, type Payment } from './api'
import type { PeriodTotal } from './JournalView'
import { PAYMENT_METHODS } from './paymentText'
import type { PeriodChoice } from './period'

type Read = { key: string; totals?: MethodTotals; cause?: unknown }

/** The accounts of the company's cash and bank, for who may read the journal; a chart has its own codes. */
function useMoneyAccounts(wanted: boolean): Partial<Record<string, string>> {
  const [codes, setCodes] = useState<Partial<Record<string, string>>>({})

  useEffect(() => {
    if (!wanted) return
    const abort = new AbortController()
    getJson<{ role: string; accountCode: string }[]>('/api/ledger/roles', abort.signal)
      .then((roles) => !abort.signal.aborted && setCodes(Object.fromEntries(roles.map((row) => [row.role, row.accountCode]))))
      // The link is a shortcut; without the roles the totals stand without it.
      .catch(() => undefined)
    return () => abort.abort()
  }, [wanted])

  return codes
}

/**
 * The lines under a money list: what each method and all of them add up to over the whole period, as the server adds it up.
 * `url` carries the list's filters; `reload` reads again after the list changed. `openItem` gives each method a link to
 * its account card on the same period.
 */
export function useMethodTotals({
  url,
  method,
  period,
  openItem,
}: {
  url: string
  /** The method the list is filtered to; empty is every method. */
  method: Payment['method'] | ''
  period: PeriodChoice
  openItem?: (sectionId: string, itemId: string, recordId?: string) => void
}) {
  const intl = useIntl()
  const reason = useReason('journal.forbidden')
  const { user } = useAuth()
  const { visit } = useWindowState()
  const [read, setRead] = useState<Read | null>(null)
  const [tries, setTries] = useState(0)
  const linked = openItem !== undefined && can(user, 'ledger.read')
  const accounts = useMoneyAccounts(linked)
  const key = `${url}|${tries}`
  const reload = () => setTries((count) => count + 1)

  useEffect(() => {
    const abort = new AbortController()
    getJson<MethodTotals>(url, abort.signal).then(
      (totals) => !abort.signal.aborted && setRead({ key, totals }),
      (cause) => !abort.signal.aborted && setRead({ key, cause }),
    )
    return () => abort.abort()
    // `url` is in `key`; `visit` reads the same totals again when the window is shown.
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [key, visit])

  // Never the figures of another filter beside these rows.
  const current = read?.key === key ? read : null
  const totals = current?.totals
  const money = (amount: string) => <MoneyText amount={amount} currency={totals!.currency} />

  const lines: PeriodTotal[] = []
  if (!current) {
    lines.push({ key: 'reading', label: <span className="muted">{intl.formatMessage(message('sales.list.loading'))}</span>, value: null })
  } else if (totals?.methods) {
    // Cash and bank are said even when nothing came that way; card only where the company had card money.
    const shown = totals.methods.filter((line) => (method ? line.method === method : line.method !== 'card' || line.count > 0))
    for (const line of shown) {
      // Card money is booked on the bank's account.
      const code = accounts[line.method === 'cash' ? 'cash' : 'bank']
      lines.push({
        key: line.method,
        label: (
          <>
            {intl.formatMessage(message('journal.total.methodPeriod'), {
              method: intl.formatMessage(message(PAYMENT_METHODS[line.method])),
            })}
            {linked && code && (
              <>
                {' · '}
                <button
                  type="button"
                  className="link-button"
                  onClick={() => openItem!('reports', 'reports.accountCard', JSON.stringify({ code, period }))}
                >
                  {intl.formatMessage(message('journal.total.accountCard'), { code })}
                </button>
              </>
            )}
          </>
        ),
        value: money(line.amount),
      })
    }

    if (!method) {
      lines.push({ key: 'all', label: intl.formatMessage(message('journal.total.period')), value: money(totals.total) })
    }
  }

  const refusal = current?.cause === undefined ? null : heavyReadRefusal(current.cause)
  const failure =
    current?.cause === undefined ? null : (
      <LoadError
        text={
          refusal
            ? intl.formatMessage(message(refusal))
            : intl.formatMessage(message('journal.total.failed'), { reason: reason(current.cause) })
        }
        cause={current.cause}
        onRetry={reload}
      />
    )

  return { lines, failure, reload }
}
