import type { IntlShape } from 'react-intl'
import { unitName } from '../catalog/unitName'
import { formatTrimmedQuantity, type DisplayFormat } from '../i18n/format'

/** A quantity with its unit and no idle zeros; a dash where the server has none to give, because the units differ. */
export function quantityText(intl: IntlShape, format: DisplayFormat, quantity: string | null, unit: string | null): string {
  if (quantity === null) return '—'
  const figure = formatTrimmedQuantity(quantity, format)
  return unit ? `${figure} ${unitName(intl, unit)}` : figure
}
