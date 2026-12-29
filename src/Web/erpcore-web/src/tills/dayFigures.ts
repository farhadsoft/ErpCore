import type { MessageKey } from '../i18n/locale'

/** What the till did today, in the order it is added up; those marked `out` went out, and the last two have a sign of their own. */
export const LINES: readonly { figure: 'start' | 'sales' | 'advancesIn' | 'returned' | 'advancesBack' | 'expenses' | 'supplierPayments' | 'transfers' | 'ownerMoney'; label: MessageKey; out?: true }[] = [
  { figure: 'start', label: 'till.day.start' },
  { figure: 'sales', label: 'till.day.sales' },
  { figure: 'advancesIn', label: 'till.day.advancesIn' },
  { figure: 'returned', label: 'till.day.returned', out: true },
  { figure: 'advancesBack', label: 'till.day.advancesBack', out: true },
  { figure: 'expenses', label: 'till.day.expenses', out: true },
  { figure: 'supplierPayments', label: 'till.day.supplierPayments', out: true },
  { figure: 'transfers', label: 'till.day.transfers' },
  { figure: 'ownerMoney', label: 'till.day.ownerMoney' },
]
