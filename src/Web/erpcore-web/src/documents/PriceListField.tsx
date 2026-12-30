import { useId, type ReactNode } from 'react'
import { useIntl } from 'react-intl'
import { ProblemText } from '../components/ProblemText'
import { message } from '../i18n/locale'
import type { PriceListState } from './usePriceList'

/** The header's "Price list" field: the choice, the update button and what the last change did to the lines. */
export function PriceListField({ prices, invalid, children }: { prices: PriceListState; invalid?: boolean; children?: ReactNode }) {
  const intl = useIntl()
  const id = useId()
  if (!prices.shown) return null
  const label = intl.formatMessage(message('form.field.priceList'))
  // A list the answer does not hold (not read yet, or gone) stays the choice, so a save keeps it.
  const unlisted = prices.listId && !prices.lists.some((list) => list.id === prices.listId)

  return (
    <div className="price-list-field" data-field="priceList">
      <label htmlFor={id}>{label}</label>
      {prices.selectable ? (
        <select
          id={id}
          value={prices.listId}
          aria-invalid={invalid || undefined}
          onChange={(event) => prices.choose(event.target.value)}
        >
          <option value="">{intl.formatMessage(message('priceList.none'))}</option>
          {unlisted && <option value={prices.listId}>{prices.name}</option>}
          {prices.lists.map((list) => (
            <option key={list.id} value={list.id}>
              {list.name}
            </option>
          ))}
        </select>
      ) : (
        <input id={id} type="text" readOnly value={prices.name} />
      )}
      {children}
      {prices.canUpdate && (
        <button type="button" className="journal-button" disabled={prices.updating} onClick={() => void prices.update()}>
          {intl.formatMessage(message('priceList.update'))}
        </button>
      )}
      {prices.changed && (
        <p role="status" className="muted">
          {intl.formatMessage(message('priceList.changed'))}
        </p>
      )}
      {prices.missed !== null && (
        <p role="status" className="muted">
          {prices.missed === 0
            ? intl.formatMessage(message('priceList.updated'))
            : intl.formatMessage(message('priceList.missed'), { count: prices.missed, name: prices.name })}
        </p>
      )}
      {prices.failure && (
        <p role="status" className="muted">
          <ProblemText said={prices.failure} />
        </p>
      )}
    </div>
  )
}
