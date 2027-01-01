import { useEffect, useState } from 'react'
import { useIntl } from 'react-intl'
import { useAuth } from '../auth/AuthProvider'
import { can } from '../auth/session'
import { useDisplayFormat } from '../i18n/displayFormat'
import { message, type MessageKey } from '../i18n/locale'
import { quantityText } from '../reporting/quantityText'
import { listShortages, type AvailabilityLine } from '../sales/api'
import { shortStockAdvice } from './postRefusal'

/**
 * Warns that a stored draft invoice asks for more than is free in its warehouse. It only warns: nothing is blocked,
 * and a user who may not read stock sees nothing. It asks once per mount: the form unmounts it while there are unsaved changes.
 *
 * Two cases (GH #814): the warehouse holds less than the document asks, or it holds enough but other documents reserved part
 * of it. `unitOf` is the form's: the server's lines carry no unit. Once posting was `refused` for stock, the warning no longer says
 * that it will be.
 */
export function AvailabilityWarning({
  invoiceId,
  unitOf,
  refused = false,
  underLines = false,
}: {
  invoiceId: string
  unitOf: (productId: string) => string | null
  refused?: boolean
  /** The short lines already say it under themselves (ERPCO-993): only what is reserved elsewhere is left to say. */
  underLines?: boolean
}) {
  const intl = useIntl()
  const format = useDisplayFormat()
  const { user } = useAuth()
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
  const text = (key: MessageKey) => intl.formatMessage(message(key))
  const lacking = lines.filter((line) => Number(line.onHand) < Number(line.requested))
  const reserved = lines.filter((line) => !lacking.includes(line))
  const short = underLines ? [] : lacking
  if (short.length === 0 && reserved.length === 0) return null
  const items = (key: MessageKey, found: AvailabilityLine[]) => (
    <ul>
      {found.map((line) => {
        const figure = (quantity: string) => quantityText(intl, format, quantity, unitOf(line.productId))
        const product = line.characteristic
          ? intl.formatMessage(message('series.ofProduct'), { product: line.productName, series: line.characteristic })
          : line.productName
        return (
          <li key={`${line.productId}:${line.characteristicId ?? ''}`}>
            {intl.formatMessage(message(key), {
              product,
              onHand: figure(line.onHand),
              requested: figure(line.requested),
              reserved: figure(line.reservedByOthers),
            })}
          </li>
        )
      })}
    </ul>
  )
  return (
    <div role="status" className="availability-warning">
      {short.length > 0 && (
        <div className="warning-group">
          <p className="warning-title">{text('form.availability.short.title')}</p>
          {items('form.availability.short.line', short)}
          <p>
            {!refused && (
              <>
                {text('form.availability.short.outcome')}{' '}
              </>
            )}
            {text(
              short.every((line) => line.characteristicId)
                ? 'series.shortAdvice'
                : short.every((line) => Number(line.onHand) <= 0)
                  ? 'form.availability.next.none'
                  : shortStockAdvice(can(user, 'inventory.write')),
            )}
          </p>
        </div>
      )}
      {reserved.length > 0 && (
        <div className="warning-group">
          <p className="warning-title">{text('form.availability.reserved.title')}</p>
          {items('form.availability.reserved.line', reserved)}
          <p>{text('form.availability.reserved.outcome')}</p>
        </div>
      )}
    </div>
  )
}
