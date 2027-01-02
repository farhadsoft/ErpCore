import { useEffect, useState } from 'react'
import { createPortal } from 'react-dom'
import { useIntl } from 'react-intl'
import { useAuth } from '../auth/AuthProvider'
import { can } from '../auth/session'
import { LoadError } from '../components/states'
import { isNotPositive } from '../documents/money'
import { MoneyText, useDisplayFormat } from '../i18n/displayFormat'
import { formatDate } from '../i18n/format'
import { message, type MessageKey } from '../i18n/locale'
import { useReason } from '../i18n/useProblemTitle'
import { addDecimals } from '../journal/decimal'
import { useRead } from '../ledger/useRead'
import { ActionKeys } from '../sales/actionKeys'
import { readCustomerDebt, type CustomerPayment } from './customerDebt'
import { CustomerDebts } from './CustomerDebts'
import { DebtPaid } from './DebtPaid'
import { DebtPaymentDialog } from './DebtPaymentDialog'
import { opposite } from './TillAfter'

/**
 * What a customer owes, on the card: one sum over every shop and the debts from before ErpCore, and the button that takes money
 * against it. The office's table of old debts stands under it.
 *
 * With `lead` the card opens on the debt (a phone, ERPCO-942): the documents it is made of stand in the block, the buttons at
 * the foot of the screen, and the table of old debts goes where the card keeps its other lists.
 */
export function CustomerDebtSum({
  customerId,
  lead,
  onOwes,
}: {
  customerId: string
  lead?: {
    /** The record's fields are open, and their save button has the foot of the screen. */
    detailsOpen: boolean
    onClose: () => void
    /** Null until the place for the table is on the page. */
    tableSlot: HTMLElement | null
  }
  /** The customer turned out to owe something. */
  onOwes?: () => void
}) {
  const intl = useIntl()
  const format = useDisplayFormat()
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

  const shown = read.failure === null && typeof debt?.total === 'string' && !debt.retailBuyer ? debt : null
  const owes = shown !== null && !isNotPositive(shown.total)
  useEffect(() => {
    if (owes) onOwes?.()
  }, [owes, onOwes])

  const reread = () => setVersion((current) => current + 1)
  const closed = () => {
    setPaying(false)
    reread()
  }

  const elsewhere = shown ? (addDecimals([shown.total, opposite(shown.here)]) ?? '0') : '0'
  const pay = (place = '') =>
    owes &&
    shown !== null &&
    !isNotPositive(shown.here) &&
    can(user, 'payments.write') && (
      <button
        type="button"
        className={`journal-button primary ${place}`.trim()}
        onClick={() => {
          setPaid(null)
          setPaying(true)
        }}
      >
        {label('debt.pay.title')}
      </button>
    )
  const table = <CustomerDebts customerId={customerId} refresh={version} onChanged={reread} />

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
      {shown && (
        <section className={lead ? 'party-panel customer-debt customer-debt-lead' : 'party-panel customer-debt'} aria-label={label('debt.card.sum')}>
          {!owes ? (
            <span>{label('debt.card.none')}</span>
          ) : (
            <>
              <span>{label('debt.card.sum')}</span>
              <strong className="customer-debt-total">
                <MoneyText amount={shown.total} currency={shown.currency} />
              </strong>
              {lead ? (
                <ul className="customer-debt-rows">
                  {shown.rows.map((row) => (
                    <li key={row.id}>
                      <span>
                        {row.kind === 'opening_debt' ? intl.formatMessage(message('journal.oldDebt'), { number: row.number }) : row.number}
                        <span className="muted">{formatDate(row.date, format)}</span>
                      </span>
                      <strong>
                        <MoneyText amount={row.remaining} currency={shown.currency} />
                      </strong>
                    </li>
                  ))}
                  {/* What is not this member's to take is in the sum and in none of the documents above. */}
                  {!isNotPositive(elsewhere) && !isNotPositive(shown.here) && (
                    <li>
                      <span>{label('debt.pay.elsewhere')}</span>
                      <strong>
                        <MoneyText amount={elsewhere} currency={shown.currency} />
                      </strong>
                    </li>
                  )}
                </ul>
              ) : (
                <span className="muted">{label('debt.card.covers')}</span>
              )}
              {isNotPositive(shown.here) && <span className="muted customer-debt-end">{label('debt.pay.elsewhere')}</span>}
              {(!lead || lead.detailsOpen) && pay('customer-debt-end')}
            </>
          )}
          {shown.oldAdvance && !isNotPositive(shown.oldAdvance) && (
            <span className="customer-debt-advance">
              {label('debt.card.oldAdvance')}: <MoneyText amount={shown.oldAdvance} currency={shown.currency} />
              {owes && <span className="muted"> ({label('debt.card.oldAdvance.note')})</span>}
            </span>
          )}
        </section>
      )}
      {lead && !lead.detailsOpen && (
        <div className="customer-debt-bar">
          {pay()}
          <button type="button" className="journal-button" onClick={lead.onClose}>
            {label('product.close')}
          </button>
        </div>
      )}
      {!lead ? table : lead.tableSlot && createPortal(table, lead.tableSlot)}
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
