import { useEffect, useState, type ReactNode } from 'react'
import { useIntl } from 'react-intl'
import { ForbiddenError } from '../auth/apiFetch'
import { useWindowState } from '../components/windowContext'
import { MoneyText } from '../i18n/displayFormat'
import { message, type MessageKey } from '../i18n/locale'
import { getReceivable, type Receivable } from '../sales/payments'

export type PaymentStateRead =
  | { receivable: Receivable; retry: () => void }
  | { failed: true; retry: () => void }
  | null

/**
 * What a posted invoice is still owed, read from the server. `invoiceId` is null when there is nothing to ask (a draft, or a member
 * without `payments.read`). A new `version` asks again, after a payment, and so does showing the window again (money may have
 * been taken back elsewhere); the old figure is not shown in the meantime.
 */
export function usePaymentState(invoiceId: string | null, version: number): PaymentStateRead {
  const { visit } = useWindowState()
  const [attempt, setAttempt] = useState(0)
  const [read, setRead] = useState<{ request: string; receivable: Receivable | null; forbidden?: true } | null>(null)
  const request = `${invoiceId}:${version}:${attempt}:${visit}`

  useEffect(() => {
    if (!invoiceId) return
    const abort = new AbortController()
    getReceivable(invoiceId, abort.signal).then(
      // An answer without the amounts is a failed read, never a guessed state.
      (receivable) => !abort.signal.aborted && setRead({ request, receivable: hasAmounts(receivable) ? receivable : null }),
      (cause: unknown) =>
        !abort.signal.aborted &&
        setRead({ request, receivable: null, forbidden: cause instanceof ForbiddenError ? true : undefined }),
    )
    return () => abort.abort()
  }, [invoiceId, request])

  if (!invoiceId || read?.request !== request || read.forbidden) return null
  const retry = () => setAttempt((previous) => previous + 1)
  return read.receivable ? { receivable: read.receivable, retry } : { failed: true, retry }
}

const DECIMAL = /^-?\d+(\.\d+)?$/

function hasAmounts(answer: Receivable | null) {
  return (
    typeof answer?.currency === 'string' &&
    [answer.outstanding, answer.paid, answer.credited].every((amount) => typeof amount === 'string' && DECIMAL.test(amount))
  )
}

const isZero = (amount: string) => /^-?0*(\.0*)?$/.test(amount)
export const isNegative = (amount: string) => amount.startsWith('-') && !isZero(amount)

export const isPositive = (amount: string | undefined) => amount !== undefined && !isZero(amount) && !isNegative(amount)

type Mark = 'unpaid' | 'partial' | 'paid' | 'none' | 'owed'

const MARKS: Record<Mark, ReactNode> = {
  unpaid: <circle cx="10" cy="10" r="6.5" />,
  partial: (
    <>
      <circle cx="10" cy="10" r="6.5" />
      <path d="M10 3.5a6.5 6.5 0 0 0 0 13z" fill="currentColor" />
    </>
  ),
  paid: (
    <>
      <circle cx="10" cy="10" r="6.5" />
      <path d="M7 10.2l2 2 4-4.2" />
    </>
  ),
  none: (
    <>
      <circle cx="10" cy="10" r="6.5" />
      <path d="M7 10h6" />
    </>
  ),
  owed: <path d="M7 5L4 8l3 3M4 8h8a4 4 0 0 1 0 8H8" />,
}

/** The mark of a payment state; an order's states use the same three circles. */
export function MarkIcon({ mark }: { mark: Mark }) {
  return (
    <svg className="ico" viewBox="0 0 20 20" aria-hidden="true" focusable="false">
      {MARKS[mark]}
    </svg>
  )
}

/** Which of the marks an invoice carries, from the signs of the server's amounts. */
export function markOf({ outstanding, paid }: Pick<Receivable, 'outstanding' | 'paid'>): Mark {
  if (isNegative(outstanding)) return 'owed'
  if (!isZero(outstanding)) return isPositive(paid) ? 'partial' : 'unpaid'
  return isPositive(paid) ? 'paid' : 'none'
}

/** The one line that says paid, part paid, unpaid or owed back. The state is taken from the signs of the server's amounts. */
export function PaymentStateLine({ state }: { state: NonNullable<PaymentStateRead> }) {
  const intl = useIntl()
  const text = (key: MessageKey) => intl.formatMessage(message(key))

  if ('failed' in state) {
    return (
      <>
        <span role="status">{text('payment.state.unreadable')}</span>
        <button type="button" className="journal-button close-link" onClick={state.retry}>
          {text('journal.retry')}
        </button>
      </>
    )
  }

  const { outstanding, credited, currency } = state.receivable
  const money = (amount: string) => (
    <strong>
      <MoneyText amount={amount} currency={currency} />
    </strong>
  )
  const mark = markOf(state.receivable)

  const lead = (key: MessageKey) => `· ${text(key)} `

  return (
    <>
      <span className="paid-line-mark" data-state={mark}>
        <MarkIcon mark={mark} />
        {mark === 'owed' ? (
          <span>
            {text('payment.state.owed')} {money(outstanding.slice(1))}
          </span>
        ) : (
          <span>{text(`payment.state.${mark}`)}</span>
        )}
      </span>
      {(mark === 'unpaid' || mark === 'partial') && (
        <span>
          {lead('payment.state.outstanding')}{money(outstanding)}
        </span>
      )}
      {mark !== 'owed' && credited !== undefined && !isZero(credited) && (
        <span className="muted">
          {lead('payment.state.credited')}<MoneyText amount={`-${credited}`} currency={currency} />
        </span>
      )}
    </>
  )
}
