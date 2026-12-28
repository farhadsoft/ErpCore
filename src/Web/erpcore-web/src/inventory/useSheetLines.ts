import { useIntl } from 'react-intl'
import { shortUnitName } from '../catalog/unitName'
import { useDisplayFormat } from '../i18n/displayFormat'
import { formatTrimmedQuantity } from '../i18n/format'
import { message } from '../i18n/locale'
import { totalsByUnit } from '../journal/decimal'
import type { StockDocument, StockDocumentLine } from './api'
import type { Products } from './TransferView'

/** What the lines of a stock document's paper share: a line's unit, and the count of lines with one quantity per unit. */
export function useSheetLines(document: StockDocument, products: Products) {
  const intl = useIntl()
  const format = useDisplayFormat()
  const missing = intl.formatMessage(message('sales.missing'))
  const unitOf = (line: StockDocumentLine) => {
    const unit = products[line.productId]?.unit
    return unit ? shortUnitName(intl, unit) : missing
  }
  // Pieces and kilograms are never added together.
  const quantities = totalsByUnit(document.lines.map((line) => ({ quantity: line.quantity, unit: unitOf(line) }))).map(
    ({ unit, total }) => (total === null ? missing : `${formatTrimmedQuantity(total, format)} ${unit}`),
  )
  const counted = [intl.formatMessage(message('print.lines'), { n: document.lines.length }), ...quantities].join(' · ')
  return { unitOf, counted }
}
