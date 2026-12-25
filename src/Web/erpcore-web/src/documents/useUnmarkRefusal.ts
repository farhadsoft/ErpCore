import { useIntl } from 'react-intl'
import { useDisplayFormat } from '../i18n/displayFormat'
import { message } from '../i18n/locale'
import { ProblemError } from '../metadata/api'
import { showTyped } from './draft'

/**
 * Why taking the mark off an invoice of an order is refused for a price, or null for any other failure. The invoice takes its
 * quantity from the order again, and what the order no longer has open at that price is checked against the member's limit
 * today (decision 145): the plain sentence names the lowest price only, which does not say why a mark stays.
 */
export function useUnmarkRefusal(): (cause: unknown) => string | null {
  const intl = useIntl()
  const format = useDisplayFormat()
  return (cause) =>
    cause instanceof ProblemError && cause.price?.code === 'sales.price_below_minimum'
      ? intl.formatMessage(message('refusalFacts.sales.price_below_minimum.unmark'), {
          productName: cause.price.productName,
          lowestPrice: showTyped(cause.price.lowestPrice, format),
        })
      : null
}
