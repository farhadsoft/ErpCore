import { useCallback, useMemo, useState } from 'react'
import { useIntl } from 'react-intl'
import { DocumentDialog } from '../documents/DocumentDialog'
import { ReferenceSelect } from '../documents/ReferenceSelect'
import { useRetailBuyers } from '../documents/useRetailBuyers'
import { message, type MessageKey } from '../i18n/locale'
import type { ActionKeys } from '../sales/actionKeys'
import type { CustomerPayment } from './customerDebt'
import { DebtPaymentDialog } from './DebtPaymentDialog'

type Customer = { id: string; name: string }

/** Takes a customer's debt from a screen that has no customer yet: first the choice, then that customer's payment window. */
export function TakeDebtPayment({
  keys,
  onPaid,
  onClose,
}: {
  /** The screen's keys: a take repeated after a lost answer reuses its key, also after the window was closed. */
  keys: ActionKeys
  onPaid: (payment: CustomerPayment, customer: string) => void
  onClose: () => void
}) {
  const [customer, setCustomer] = useState<Customer | null>(null)

  return customer ? (
    <DebtPaymentDialog customerId={customer.id} keys={keys} onPaid={(payment) => onPaid(payment, customer.name)} onClose={onClose} />
  ) : (
    <CustomerChoice onChoose={setCustomer} onClose={onClose} />
  )
}

function CustomerChoice({ onChoose, onClose }: { onChoose: (customer: Customer) => void; onClose: () => void }) {
  const intl = useIntl()
  const label = (key: MessageKey) => intl.formatMessage(message(key))
  const { buyers } = useRetailBuyers()
  // A shop's walk-in buyer pays each invoice from the invoice, so no debt is taken from it here.
  const arrange = useMemo(() => ({ hidden: new Set(buyers.map((buyer) => buyer.id)) }), [buyers])
  // The cursor waits in the field. Stable, so that a later render does not pull it back.
  const focusField = useCallback((box: HTMLDivElement | null) => box?.querySelector('input')?.focus(), [])

  return (
    <DocumentDialog title={label('debt.pay.title')} onClose={onClose} className="take-payment">
      <div className="dialog-fields" ref={focusField}>
        <label>
          {label('form.field.customer')}
          <ReferenceSelect
            entity="customer"
            ariaLabel={label('form.field.customer')}
            value=""
            label=""
            creatable={false}
            arrange={arrange}
            onChange={(id, name) => id && onChoose({ id, name })}
          />
        </label>
      </div>
      <div className="modal-actions">
        <button type="button" className="journal-button" onClick={onClose}>
          {label('journal.confirm.cancel')}
          <kbd aria-hidden="true">Esc</kbd>
        </button>
      </div>
    </DocumentDialog>
  )
}
