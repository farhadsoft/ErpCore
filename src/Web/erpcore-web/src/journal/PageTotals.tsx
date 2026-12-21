import { useIntl } from 'react-intl'
import { MoneyText } from '../i18n/displayFormat'
import { message } from '../i18n/locale'
import { totalsByCurrency } from './decimal'

/** The amounts of the rows on screen, one line for each currency. */
export function PageTotals({ items }: { items: ReadonlyArray<{ amount: string; currency: string }> }) {
  const intl = useIntl()
  return totalsByCurrency(items).map(({ currency, total }) => (
    <span key={currency} className="journal-total">
      {total === null ? intl.formatMessage(message('sales.missing')) : <MoneyText amount={total} currency={currency} />}
    </span>
  ))
}
