import { useState } from 'react'
import { useIntl } from 'react-intl'
import { useAuth } from '../auth/AuthProvider'
import { can } from '../auth/session'
import { MoneyText } from '../i18n/displayFormat'
import { message } from '../i18n/locale'
import { useRead } from '../ledger/useRead'
import { ActionKeys } from '../sales/actionKeys'
import { readPayable } from './api'
import { PaySupplierDialog } from './PaySupplierDialog'

/** Under a posted goods receipt: what is owed to its supplier now, and paying it. */
export function PayAfterReceipt({ supplierId }: { supplierId: string }) {
  const { user } = useAuth()
  // The debt is a cost figure, and paying it is money going out.
  return can(user, 'payments.out') && can(user, 'inventory.cost.read') ? <Owed supplierId={supplierId} /> : null
}

function Owed({ supplierId }: { supplierId: string }) {
  const intl = useIntl()
  const [version, setVersion] = useState(0)
  const [paying, setPaying] = useState(false)
  const [keys] = useState(() => new ActionKeys())
  // A refusal shows nothing: a VAT payer keeps no debts here, and the receipt itself is posted either way.
  const read = useRead(`owed:${supplierId}:${version}`, (signal) => readPayable(supplierId, signal))
  const account = read.data

  return (
    <>
      {account && account.debts.length > 0 && (
        <div className="payables-total">
          <span>{intl.formatMessage(message('payables.weOwe'), { name: account.supplierName })}</span>
          <strong>
            <MoneyText amount={account.owed} currency={account.currency} />
          </strong>
          <button type="button" className="journal-button primary" onClick={() => setPaying(true)}>
            {intl.formatMessage(message('payables.pay'))}
          </button>
        </div>
      )}
      {paying && (
        <PaySupplierDialog
          supplierId={supplierId}
          keys={keys}
          onChanged={() => setVersion((current) => current + 1)}
          onClose={() => setPaying(false)}
        />
      )}
    </>
  )
}
