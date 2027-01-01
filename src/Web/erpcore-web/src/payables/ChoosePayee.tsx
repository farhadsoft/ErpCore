import { useCallback, useRef } from 'react'
import { useIntl } from 'react-intl'
import { SelectionDialog } from '../components/SelectionDialog'
import { foldSearch } from '../documents/foldSearch'
import { useDisplayFormat } from '../i18n/displayFormat'
import { formatMoney } from '../i18n/format'
import { message, type MessageKey } from '../i18n/locale'
import { listPayables, type Payables } from './api'

/** Who is being paid: the suppliers we owe, with what is owed to each. Only they can be paid. */
export function ChoosePayee({ onChoose, onClose }: { onChoose: (supplierId: string) => void; onClose: () => void }) {
  const intl = useIntl()
  const format = useDisplayFormat()
  const label = (key: MessageKey) => intl.formatMessage(message(key))
  // Read once for the window: typing narrows what was read.
  const read = useRef<Promise<Payables> | null>(null)
  const unnamed = label('payables.unnamed')

  const search = useCallback(
    async (query: string, limit: number) => {
      read.current ??= listPayables(new AbortController().signal).catch((cause: unknown) => {
        read.current = null
        throw cause
      })
      const { rows, currency } = await read.current
      const wanted = foldSearch(query.trim())
      return rows
        .flatMap((row) => {
          // Goods from nobody named cannot be paid.
          if (row.supplierId === null) return []
          const name = row.supplierName ?? unnamed
          if (wanted && !foldSearch(name).includes(wanted)) return []
          return [{ id: row.supplierId, label: name, cells: [name, formatMoney(row.owed, currency, format)] }]
        })
        .slice(0, limit)
    },
    [format, unnamed],
  )

  return (
    <SelectionDialog
      title={intl.formatMessage(message('select.title'), { field: label('form.field.supplier') })}
      columns={[label('form.field.supplier'), label('payables.column.debt')]}
      search={search}
      initialQuery=""
      tableClass="payee-choice"
      emptyText={label('payables.none')}
      onChoose={(row) => onChoose(row.id)}
      onClose={onClose}
    />
  )
}
