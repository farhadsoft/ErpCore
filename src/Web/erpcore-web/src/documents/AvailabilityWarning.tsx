import { useEffect, useState } from 'react'
import { useIntl } from 'react-intl'
import { useDisplayFormat } from '../i18n/displayFormat'
import { formatQuantity } from '../i18n/format'
import { message } from '../i18n/locale'
import { listShortages, type AvailabilityLine } from '../sales/api'

/**
 * Warns that a stored draft invoice asks for more than is free in its warehouse. It only warns: nothing is blocked,
 * and a user who may not read stock sees nothing. It asks once per mount: the form unmounts it while there are unsaved changes.
 */
export function AvailabilityWarning({ invoiceId }: { invoiceId: string }) {
  const intl = useIntl()
  const format = useDisplayFormat()
  const [lines, setLines] = useState<AvailabilityLine[]>([])

  useEffect(() => {
    const abort = new AbortController()
    listShortages(invoiceId, abort.signal).then(
      (found) => !abort.signal.aborted && setLines(found),
      () => undefined,
    )
    return () => abort.abort()
  }, [invoiceId])

  if (lines.length === 0) return null
  const count = (quantity: string) => formatQuantity(quantity, format)
  return (
    <div role="status" className="availability-warning">
      <p>{intl.formatMessage(message('form.availability.title'))}</p>
      <ul>
        {lines.map((line) => (
          <li key={line.productId}>
            {intl.formatMessage(message('form.availability.line'), {
              product: line.productName,
              requested: count(line.requested),
              free: count(line.free),
              onHand: count(line.onHand),
              reserved: count(line.reservedByOthers),
            })}
          </li>
        ))}
      </ul>
    </div>
  )
}
