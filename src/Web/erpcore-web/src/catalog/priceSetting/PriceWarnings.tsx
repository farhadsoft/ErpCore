import { useIntl } from 'react-intl'
import { useDisplayFormat } from '../../i18n/displayFormat'
import { message, type MessageKey } from '../../i18n/locale'
import { priceMoney } from '../priceText'
import type { PriceCheck, PriceWarning, WarnedPrice } from './api'

/**
 * What looks odd in the prices about to be posted (decision 171), inside the question. It refuses nothing. A line leads to the box
 * it is about: the document's own price, never the one in force.
 */
export function PriceWarnings({
  check,
  currency,
  onGo,
  onRetry,
}: {
  /** `null` when the check did not answer. */
  check: PriceCheck | null
  /** The price lists' currency, which the costs are in too. */
  currency: string
  onGo: (row: number, listId: string) => void
  onRetry: () => void
}) {
  const intl = useIntl()
  const format = useDisplayFormat()
  const t = (key: MessageKey, values?: Record<string, string | number>) => intl.formatMessage(message(key), values)

  if (!check) {
    return (
      <div role="status" className="availability-warning">
        <p>{t('priceWarn.failed')}</p>
        <button type="button" className="journal-button" onClick={onRetry}>
          {t('priceWarn.retry')}
        </button>
      </div>
    )
  }

  const figure = (side: WarnedPrice) => (
    <span className="warned-price">
      {side.priceListName}: <strong>{priceMoney(side.price, currency, format)}</strong>
      {side.inForce && <small> ({t('priceWarn.inForce')})</small>}
    </span>
  )
  const group = (title: MessageKey, found: PriceWarning[]) =>
    found.length > 0 && (
      <div className="warning-group">
        <p className="warning-title">{t(title)}</p>
        <ul>
          {found.map((one) => (
            <li key={`${one.row}:${one.price.priceListId}`}>
              <button
                type="button"
                className="link-button"
                onClick={() => onGo(one.row, (one.price.inForce ? one.other : one.price).priceListId)}
              >
                {t('priceWarn.where', { n: one.row, product: one.productName, code: one.productCode })}
              </button>
              <br />
              {figure(one.price)} {figure(one.other)}
            </li>
          ))}
        </ul>
      </div>
    )

  const belowCost = check.belowCost ?? []
  if (belowCost.length === 0 && check.wholesaleAboveSale.length === 0) return null
  return (
    <>
      <div className="availability-warning price-warnings">
        {group('priceWarn.belowCost', belowCost)}
        {group('priceWarn.aboveSale', check.wholesaleAboveSale)}
      </div>
      <p>{t('priceWarn.hint')}</p>
    </>
  )
}
