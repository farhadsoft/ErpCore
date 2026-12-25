import { useIntl } from 'react-intl'
import { message, type MessageKey } from '../i18n/locale'
import { StateIcon, type RowState } from '../journal/StatusMark'
import type { Expense } from './api'

const BOOKS: Record<Expense['books'], { icon: RowState; label: MessageKey }> = {
  posted: { icon: 'posted', label: 'sales.status.posted' },
  pending: { icon: 'draft', label: 'expense.books.pending' },
  failed: { icon: 'marked', label: 'expense.books.failed' },
}

/** What became of the row, and whether the books have it: an undo can itself still wait for its entry. */
export function ExpenseState({ expense }: { expense: Expense }) {
  const intl = useIntl()
  const books = BOOKS[expense.books]
  const kind: MessageKey | null = expense.reversesId
    ? 'journal.entry.reversal'
    : expense.reversedById
      ? 'journal.entry.reversed'
      : null
  const icon = kind === 'journal.entry.reversed' && expense.books === 'posted' ? 'cancelled' : books.icon
  const said = [kind, (!kind || expense.books !== 'posted') && books.label].filter((key): key is MessageKey => Boolean(key))
  return (
    <span className="state" data-state={icon}>
      <StateIcon state={icon} />
      <span>{said.map((key) => intl.formatMessage(message(key))).join(' · ')}</span>
    </span>
  )
}
