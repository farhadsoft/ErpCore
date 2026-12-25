import type { IntlShape } from 'react-intl'
import { MoneyText } from '../i18n/displayFormat'
import { formatDate, type DisplayFormat } from '../i18n/format'
import { message, type MessageKey } from '../i18n/locale'
import type { JournalColumn } from '../journal/JournalView'
import type { Expense } from './api'
import { ExpenseState } from './ExpenseState'
import { articleName, PAID_FROM } from './expenseText'

type Recorders = { userId?: string; members: ReadonlyMap<string, string> }

/** In a shop every row is today's and cash, and a seller may not read who the other members are. */
const SAME_AT_SHOP: readonly MessageKey[] = ['journal.column.date', 'expense.from', 'journal.column.recordedBy']

/** The columns of the expense list; without `recorders`, those of a shop's own list. */
export function expenseColumns(intl: IntlShape, format: DisplayFormat, recorders?: Recorders): JournalColumn<Expense>[] {
  const missing = intl.formatMessage(message('sales.missing'))
  const recordedBy = (id: string | null) =>
    id && id === recorders?.userId
      ? intl.formatMessage(message('journal.recordedByYou'))
      : (recorders?.members.get(id ?? '') ?? missing)
  const columns: JournalColumn<Expense>[] = [
    // `own`: no button that would promise to open the row.
    { label: 'journal.column.date', own: true, cell: (expense) => formatDate(expense.date, format) },
    { label: 'expense.column.number', own: true, cell: (expense) => expense.number },
    { label: 'expense.column.category', cell: (expense) => articleName(intl, expense.category, expense.categoryName) },
    { label: 'expense.shop', cell: (expense) => expense.warehouseName ?? missing },
    { label: 'expense.from', cell: (expense) => intl.formatMessage(message(PAID_FROM[expense.method])) },
    {
      label: 'journal.column.amount',
      numeric: true,
      cell: (expense) => <MoneyText amount={expense.amount} currency={expense.currency} />,
    },
    // An undo says why it was made.
    { label: 'expense.column.comment', cell: (expense) => expense.reason ?? expense.comment ?? missing },
    { label: 'journal.column.recordedBy', cell: (expense) => recordedBy(expense.createdBy) },
    { label: 'journal.column.status', cell: (expense) => <ExpenseState expense={expense} /> },
  ]
  return recorders ? columns : columns.filter((column) => !SAME_AT_SHOP.includes(column.label))
}
