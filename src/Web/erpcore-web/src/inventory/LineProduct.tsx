import { useId, type ReactNode } from 'react'
import { useIntl } from 'react-intl'
import { unitName } from '../catalog/unitName'

/* What a line being entered says about its product (GH #967): its code under the picker, its unit beside the quantity. */

export function LineCode({ code }: { code: string | null | undefined }) {
  return code ? <span className="product-code line-code">{code}</span> : null
}

/** The quantity box and the unit beside it; the unit's place is kept while there is none, so the boxes stay in one column. */
export function QuantityEntry({
  unit,
  children,
}: {
  unit: string | null | undefined
  /** The box; it is given the unit's id, so a screen reader says the unit with it. */
  children: (unitId: string) => ReactNode
}) {
  const intl = useIntl()
  const unitId = useId()
  return (
    <span className="quantity-entry">
      {children(unitId)}
      <span className="quantity-unit" id={unitId}>
        {unit ? unitName(intl, unit) : ''}
      </span>
    </span>
  )
}
