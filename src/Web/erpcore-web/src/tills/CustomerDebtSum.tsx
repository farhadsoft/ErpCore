import { useState } from 'react'
import { useIntl } from 'react-intl'
import { useAuth } from '../auth/AuthProvider'
import { can } from '../auth/session'
import { LoadError } from '../components/states'
import { isNotPositive } from '../documents/money'
import { MoneyText } from '../i18n/displayFormat'
import { message, type MessageKey } from '../i18n/locale'
import { useReason } from '../i18n/useProblemTitle'
import { useRead } from '../ledger/useRead'
import { ActionKeys } from '../sales/actionKeys'
import { readCustomerDebt, type CustomerPayment } from './customerDebt'
import { CustomerDebts } from './CustomerDebts'
import { DebtPaid } from './DebtPaid'
import { DebtPaymentDialog } from './DebtPaymentDialog'

/**
 * What a customer owes, on the card: one sum over every shop and the debts from before ErpCore, and the button that takes money
 * against it. The office's table of old debts stands under it.
 */
export function CustomerDebtSum({ customerId }: { customerId: string }) {
  const intl = useIntl()
  const { user } = useAuth()
  const reason = useReason('journal.forbidden')
  const label = (key: MessageKey) => intl.formatMessage(message(key))
  const reads = can(user, 'payments.read')
  const [version, setVersion] = useState(0)
  const [keys] = useState(() => new ActionKeys())
  const [paying, setPaying] = useState(false)
  const [paid, setPaid] = useState<CustomerPayment | null>(null)
  const read = useRead(reads ? `customerDebt:${customerId}:${version}` : null, (signal) => readCustomerDebt(customerId, signal))
  // The line stays while the sum is read again.
  const [debt, setDebt] = useState(read.data)
  if (read.data && read.data !== debt) setDebt(read.data)

  const reread = () => setVersion((current) => current + 1)
  const closed = () => {
    setPaying(false)
    reread()
  }

  return (
    <>
      {paid && <DebtPaid paid={paid} customer={debt?.customerName} onClose={() => setPaid(null)} />}
      {read.failure !== null && (
        <LoadError
          text={intl.formatMessage(message('journal.error'), { reason: reason(read.failure) })}
          cause={read.failure}
          onRetry={read.retry}
        />
      )}
      {/* An answer that names no sum shows no block: a figure that is not there must not take the whole card down. */}
      {read.failure === null && typeof debt?.total === 'string' && !debt.retailBuyer && (
        <section className="party-panel customer-debt" aria-label={label('debt.card.sum')}>
          {isNotPositive(debt.total) ? (
            <span>{label('debt.card.none')}</span>
          ) : (
            <>
              <span>{label('debt.card.sum')}</span>
              <strong className="customer-debt-total">
                <MoneyText amount={debt.total} currency={debt.currency} />
              </strong>
              <span className="muted">{label('debt.card.covers')}</span>
              {isNotPositive(debt.here) ? (
                <span className="muted customer-debt-end">{label('debt.pay.elsewhere')}</span>
              ) : (
                can(user, 'payments.write') && (
                  <button
                    type="button"
                    className="journal-button primary customer-debt-end"
                    onClick={() => {
                      setPaid(null)
                      setPaying(true)
                    }}
                  >
                    {label('debt.pay.title')}
                  </button>
                )
              )}
            </>
          )}
        </section>
      )}
      <CustomerDebts customerId={customerId} refresh={version} onChanged={reread} />
      {paying && (
        <DebtPaymentDialog
          customerId={customerId}
          keys={keys}
          // A lost or refused answer can leave the sum old: read it again.
          onClose={closed}
          onPaid={(taken) => {
            closed()
            setPaid(taken)
          }}
        />
      )}
    </>
  )
}
