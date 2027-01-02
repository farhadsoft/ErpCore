import { useIntl } from 'react-intl'
import { MoneyText, useDisplayFormat } from '../i18n/displayFormat'
import { formatDate } from '../i18n/format'
import { message } from '../i18n/locale'
import { addDecimals } from '../journal/decimal'
import { useRead } from '../ledger/useRead'
import { readOpeningAdvances, type OpeningAdvanceUse } from '../tills/api'
import { isNotPositive } from './money'

/**
 * A posted invoice and its customer's advances from the old program (decision 227): what is left of them, with the button that pays
 * from them while the invoice owes, and each use on this invoice, with the button that takes it back. Nothing is said when there is
 * neither. A failed read says nothing either: the invoice's own paid line is right without it.
 */
export function OldAdvanceMoney({
  customerId,
  invoiceId,
  owes,
  version,
  onUse,
  onTakeBack,
}: {
  customerId: string
  invoiceId: string
  owes: boolean
  /** A new one asks again: money of the invoice changed. */
  version: number
  /** Both left out for a member who may not. */
  onUse?: () => void
  onTakeBack?: (use: OpeningAdvanceUse, currency: string) => void
}) {
  const intl = useIntl()
  const format = useDisplayFormat()
  const { data } = useRead(`oldAdvances:${customerId}:${version}`, (signal) => readOpeningAdvances(signal, customerId))
  const rows = data?.rows ?? []
  const usable = rows.filter((row) => row.books === 'posted' && !isNotPositive(row.left))
  const left = addDecimals(usable.map((row) => row.left))
  const uses = rows.flatMap((advance) => advance.uses.filter((use) => use.invoiceId === invoiceId).map((use) => ({ advance, use })))

  return (
    <>
      {uses.map(({ advance, use }) => (
        <div key={use.id} className="state-banner refund-band">
          <span>
            {intl.formatMessage(message('oldAdvance.used'), {
              number: advance.number,
              amount: (
                <strong key="amount">
                  <MoneyText amount={use.amount} currency={advance.currency} />
                </strong>
              ),
              date: formatDate(use.date, format),
            })}
          </span>
          {onTakeBack && (
            <button type="button" className="journal-button" onClick={() => onTakeBack(use, advance.currency)}>
              {intl.formatMessage(message('order.money.takeBack'))}
            </button>
          )}
        </div>
      ))}
      {owes && usable.length > 0 && left !== null && (
        <div className="state-banner refund-band">
          <span>
            {intl.formatMessage(message('oldAdvance.left'), {
              left: (
                <strong key="left">
                  <MoneyText amount={left} currency={usable[0].currency} />
                </strong>
              ),
            })}
          </span>
          {onUse && (
            <button type="button" className="journal-button" onClick={onUse}>
              {intl.formatMessage(message('oldAdvance.use'))}
            </button>
          )}
        </div>
      )}
    </>
  )
}
