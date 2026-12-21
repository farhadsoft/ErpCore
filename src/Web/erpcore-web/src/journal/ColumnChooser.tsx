import { useIntl } from 'react-intl'
import { message, type MessageKey } from '../i18n/locale'
import type { ColumnId } from './columns'
import { Popover } from './Popover'

/** The toolbar's Sütunlar popover: a box for each column that can be hidden. */
export function ColumnChooser({
  columns,
  hidden,
  onToggle,
}: {
  columns: ReadonlyArray<readonly [ColumnId, MessageKey]>
  hidden: ReadonlySet<ColumnId>
  onToggle: (id: ColumnId) => void
}) {
  const intl = useIntl()
  const label = intl.formatMessage(message('journal.columns'))
  return (
    <Popover label={label} dialogLabel={label}>
      {columns.map(([id, key]) => (
        <label key={id} className="journal-toggle">
          <input type="checkbox" checked={!hidden.has(id)} onChange={() => onToggle(id)} />
          {intl.formatMessage(message(key))}
        </label>
      ))}
    </Popover>
  )
}
