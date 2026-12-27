import { useEffect, useState } from 'react'
import { useIntl } from 'react-intl'
import { MoneyText } from '../i18n/displayFormat'
import { message, type MessageKey } from '../i18n/locale'
import { addDecimals } from '../journal/decimal'
import { previewInvoice, type InvoiceInput } from '../sales/api'
import { above } from './useOrderMoney'

const DELAY = 300

/** `POST /invoices/preview` prices lines only; the body needs a customer id it does not look up. */
export const NOBODY = '00000000-0000-0000-0000-000000000000'

/**
 * What the money held on the order leaves to pay of the invoice about to be made. The invoice's amount is the server's preview of
 * these lines; what comes from the held money is the smaller of the two. It is the screen's estimate: the draft's own `toPay` is
 * the figure that counts. Nothing is shown while the preview has not answered, or when it refuses.
 */
export function SellSums({ body, held, currency }: { body: InvoiceInput; held: string; currency: string }) {
  const intl = useIntl()
  // The object is new on every render, so the effect follows it as text.
  const asked = JSON.stringify(body)
  const [answer, setAnswer] = useState<{ asked: string; gross: string } | null>(null)

  useEffect(() => {
    const abort = new AbortController()
    const timer = setTimeout(() => {
      previewInvoice(JSON.parse(asked) as InvoiceInput, abort.signal).then(
        (preview) => !abort.signal.aborted && setAnswer({ asked, gross: preview.gross }),
        () => !abort.signal.aborted && setAnswer(null),
      )
    }, DELAY)
    return () => {
      clearTimeout(timer)
      abort.abort()
    }
  }, [asked])

  // An amount of other lines is never shown beside these.
  const gross = answer?.asked === asked ? answer.gross : null
  if (gross === null) return null
  const short = addDecimals([held, `-${gross}`])?.startsWith('-')
  const used = short ? held : gross
  const rows: [MessageKey, string | null][] = [
    ['order.sell.invoiceSum', gross],
    // An amount of zero takes no minus.
    ['order.money.fromHeld', above(used) ? `-${used}` : used],
    ['order.money.stays', addDecimals([held, `-${used}`])],
    ['order.money.toPay', addDecimals([gross, `-${used}`])],
  ]

  return (
    <dl className="sell-sums">
      {rows.map(([label, amount]) => (
        <div key={label}>
          <dt>{intl.formatMessage(message(label))}</dt>
          <dd>{amount === null ? intl.formatMessage(message('sales.missing')) : <MoneyText amount={amount} currency={currency} />}</dd>
        </div>
      ))}
    </dl>
  )
}
