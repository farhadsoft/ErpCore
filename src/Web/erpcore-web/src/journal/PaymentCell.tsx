import { useEffect, useState } from 'react'
import { useIntl } from 'react-intl'
import { useWindowState } from '../components/windowContext'
import { MarkIcon, markOf } from '../documents/PaymentState'
import { useDisplayFormat } from '../i18n/displayFormat'
import { formatMoney } from '../i18n/format'
import { message } from '../i18n/locale'
import { getReceivables, type Receivable } from '../sales/payments'

export type Balances = {
  of: ReadonlyMap<string, Receivable>
  /** Set when the read failed: the list says so, and no row says anything about money. */
  failed?: { cause: unknown; retry: () => void }
}

/**
 * What the posted invoices of the page on screen are still owed, in one read. Read again when the page's rows change, so also
 * after a payment reloads the list, and when the window is shown again.
 */
export function useBalances(invoiceIds: readonly string[]): Balances {
  const { visit } = useWindowState()
  const [tries, setTries] = useState(0)
  const wanted = invoiceIds.join(',')
  const [read, setRead] = useState<{ wanted: string; rows: Awaited<ReturnType<typeof getReceivables>>; cause?: unknown }>()

  useEffect(() => {
    if (!wanted) return
    const abort = new AbortController()
    getReceivables(wanted.split(','), abort.signal).then(
      (rows) => !abort.signal.aborted && setRead({ wanted, rows }),
      (cause: unknown) => !abort.signal.aborted && setRead({ wanted, rows: [], cause: cause ?? true }),
    )
    return () => abort.abort()
  }, [wanted, visit, tries])

  if (!wanted || read?.wanted !== wanted) return { of: new Map() }
  return {
    of: new Map(read.rows.map((row) => [row.invoiceId, row])),
    failed: read.cause ? { cause: read.cause, retry: () => setTries((count) => count + 1) } : undefined,
  }
}

/** The mark of one row of the sales list, as on the invoice; a phone's card says in full that it is partly paid. */
export function PaymentCell({ balance, phone }: { balance: Receivable; phone: boolean }) {
  const intl = useIntl()
  const format = useDisplayFormat()
  const mark = markOf(balance)
  const amount = formatMoney(balance.outstanding.replace(/^-/, ''), balance.currency, format)
  const said =
    mark === 'owed'
      ? `${intl.formatMessage(message('payment.state.owed'))} ${amount}`
      : mark === 'partial'
        ? intl.formatMessage(message(phone ? 'payment.column.partialCard' : 'payment.column.left'), { amount })
        : intl.formatMessage(message(`payment.state.${mark}`))

  return (
    <span className="paid-line-mark" data-state={mark}>
      <MarkIcon mark={mark} />
      <span>{said}</span>
    </span>
  )
}
