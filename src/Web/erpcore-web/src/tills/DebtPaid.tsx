import { PaidNotice } from '../documents/PaidNotice'
import { firstPayment, type CustomerPayment } from './customerDebt'

/** What a take of a customer's debt says: one receipt for all the money, however many documents it paid. */
export function DebtPaid({
  paid,
  customer,
  focusClose,
  onClose,
}: {
  paid: CustomerPayment
  customer?: string
  /** The cursor goes to "close", so Enter clears the notice, as after a sale. */
  focusClose?: boolean
  onClose: () => void
}) {
  const payment = firstPayment(paid)
  return <PaidNotice key={payment.id} of={{ payment, customer }} focusClose={focusClose} onClose={onClose} />
}
