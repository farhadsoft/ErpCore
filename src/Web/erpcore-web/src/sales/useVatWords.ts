import type { MessageKey } from '../i18n/locale'
import { useVatPayerToday } from './useVatPayerToday'

/** What a VAT payer is told, and what a company that pays no VAT is told instead: "without VAT" is a payer's word (decision 195). */
const NO_VAT: Partial<Record<MessageKey, MessageKey>> = {
  'posting.unitCost': 'posting.unitCost.noVat',
  'posting.unitCost.hint': 'posting.unitCost.hint.noVat',
  'posting.aboveSalePrice': 'posting.aboveSalePrice.noVat',
  'openingFile.intro': 'openingFile.intro.noVat',
  'openingFile.intro.series': 'openingFile.intro.series.noVat',
  'openingFile.column.unitCost': 'openingFile.column.unitCost.noVat',
  'openingFile.costHint': 'openingFile.costHint.noVat',
  'openingFile.filled.hint': 'openingFile.filled.hint.noVat',
  'openingFile.filled.hint.noCost': 'openingFile.filled.hint.noCost.noVat',
  'openingFile.error.cost': 'openingFile.error.cost.noVat',
  'stockRefusal.unitCost': 'stockRefusal.unitCost.noVat',
  'stockRefusal.noUnitCost': 'stockRefusal.noUnitCost.noVat',
  'stockRefusal.openingCost': 'stockRefusal.openingCost.noVat',
  'confirm.post.cost': 'confirm.post.cost.noVat',
  'dashboard.day.sales': 'dashboard.day.sales.noVat',
  'dashboard.day.note.sales': 'dashboard.day.note.sales.noVat',
  'dashboard.trend.note': 'dashboard.trend.note.noVat',
  'dashboard.trend.thousands': 'dashboard.trend.thousands.noVat',
  // A company that pays no VAT has one amount: no "net" beside it.
  'reports.column.net': 'reports.column.amount',
  'journal.column.amountNet': 'journal.column.amount',
}

/** Which key says it for this company; `on` false asks nothing, for a screen that shows none of them. */
export function useVatWords(on = true): (key: MessageKey) => MessageKey {
  const payer = useVatPayerToday(on)
  return (key) => (payer === false ? (NO_VAT[key] ?? key) : key)
}
