import { useState } from 'react'
import { useIntl } from 'react-intl'
import { useDisplayFormat } from '../i18n/displayFormat'
import { JournalView } from '../journal/JournalView'
import { useJournal } from '../journal/useJournal'
import { ActionKeys } from '../sales/actionKeys'
import { listShopExpenses, type Expense, type ExpenseList } from './api'
import { ExpenseDialog } from './ExpenseDialog'
import { expenseColumns } from './expenseColumns'
import { ExpenseTotals } from './ExpenseTotals'

/** What the member's own shop spent today (decision 133): it can be added to, and a wrong one is taken back by an administrator or an accountant. */
export function ShopExpenses() {
  const intl = useIntl()
  const format = useDisplayFormat()
  const [answer, setAnswer] = useState<ExpenseList | null>(null)
  const [creating, setCreating] = useState(false)
  const [keys] = useState(() => new ActionKeys())
  const journal = useJournal<Expense>(
    'shop',
    async (_cursor, signal) => {
      const list = await listShopExpenses(signal)
      if (!signal.aborted) setAnswer(list)
      return { rows: list.rows, next: null }
    },
    'journal.forbidden',
  )

  return (
    <>
      <JournalView
        title="nav.item.expenses"
        count="journal.count.records"
        seen={String(journal.rows.length)}
        actions={{ create: { kind: 'live', label: 'expense.create', onClick: () => setCreating(true) } }}
        why="expense.atShop.why"
        notice={answer && !journal.loading && journal.rows.length > 0 && <ExpenseTotals list={answer} />}
        columns={expenseColumns(intl, format)}
        rows={journal.rows}
        rowKey={(expense) => expense.id}
        loading={journal.loading}
        error={journal.error}
        cause={journal.cause}
        onRetry={journal.reload}
        empty={{ none: 'expense.atShop.empty', filtered: 'expense.atShop.empty' }}
      />
      {creating && (
        <ExpenseDialog
          atShop
          currency={answer?.currency}
          keys={keys}
          onChanged={journal.reload}
          onClose={() => setCreating(false)}
        />
      )}
    </>
  )
}
