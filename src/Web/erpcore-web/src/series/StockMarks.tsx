/* The marks a split puts beside a stock figure: the states under it, and "Nothing to sell" beside the product. */
import { useIntl } from 'react-intl'
import { message } from '../i18n/locale'
import type { StateQuantity } from './parts'

/** "New 28 · Damaged 2", one a line on a phone; nothing while all of it is New. */
export function StateLine({ states, figure }: { states: readonly StateQuantity[]; figure: (quantity: string) => string }) {
  const intl = useIntl()
  if (states.length === 0) return null
  return (
    <span className="stock-states">
      {states.map((state) => (
        <span key={state.stateId ?? ''}>
          {/* The built-in state is translated; a company's own states keep their names. */}
          {state.stateId === null ? intl.formatMessage(message('settings.inventory.states.new')) : state.state}{' '}
          {figure(state.quantity)}{' '}
        </span>
      ))}
    </span>
  )
}

export function NothingToSell() {
  const intl = useIntl()
  return <span className="tag nothing-to-sell">{intl.formatMessage(message('stock.nothingToSell'))}</span>
}
