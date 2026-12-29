import type { ReactNode } from 'react'
import { useIntl } from 'react-intl'
import { CheckIcon, PlusIcon, SkipIcon, WarningIcon } from '../components/icons'
import { useDisplayFormat } from '../i18n/displayFormat'
import { formatQuantity } from '../i18n/format'
import { message, type MessageKey } from '../i18n/locale'
import type { EntityDefinition } from '../metadata/types'
import type { ImportEntity, ImportOutcome, ImportReport } from './api'
import { useImportText } from './text'

/* The counts read the same way every time; the rows start with the bad ones, which something has to be done about. */
const CHECKED: ImportOutcome[] = ['invalid', 'new', 'existing']
const COUNTED_AFTER: ImportOutcome[] = ['created', 'skipped', 'failed']
const LISTED_AFTER: ImportOutcome[] = ['failed', 'created', 'skipped']

/* Each outcome has its own mark and word, so colour is not the only sign. */
const MARKS: Record<ImportOutcome, () => React.JSX.Element> = {
  invalid: WarningIcon,
  failed: WarningIcon,
  new: PlusIcon,
  created: CheckIcon,
  existing: SkipIcon,
  skipped: SkipIcon,
}

/** What a check or a load says: the three counts, and every row with its reasons. */
export function ImportTable({
  entity,
  definition,
  report,
  loaded,
  children,
}: {
  entity: ImportEntity
  definition: EntityDefinition
  report: ImportReport
  loaded: boolean
  /** Said between the counts and the rows. */
  children?: ReactNode
}) {
  const intl = useIntl()
  const format = useDisplayFormat()
  const { columnName, reasons } = useImportText(entity, definition)
  const text = (key: MessageKey) => intl.formatMessage(message(key))
  const order = loaded ? LISTED_AFTER : CHECKED
  // Within one outcome the rows with a warning come first: they are what is there to look at.
  const warned = (row: ImportReport['rows'][number]) => (row.warnings?.length ? 0 : 1)
  const rows = [...report.rows].sort(
    (a, b) => order.indexOf(a.outcome) - order.indexOf(b.outcome) || warned(a) - warned(b) || a.number - b.number,
  )
  const key = { field: entity === 'product' ? 'code' : 'taxId', of: 'key' as const, className: 'import-key' }
  const name = { field: 'name', of: 'name' as const, className: 'import-name' }
  // A product is found by its code, a customer by the name.
  const columns = entity === 'product' ? [key, name] : [name, key]
  const groups = report.newGroups ?? []

  return (
    <>
      <ul className="import-counts" aria-label={text('import.counts')}>
        {(loaded ? COUNTED_AFTER : CHECKED).map((outcome) => {
          const Mark = MARKS[outcome]
          const count = report.counts[outcome] ?? 0
          return (
            <li key={outcome} className={count === 0 ? `import-${outcome} none` : `import-${outcome}`}>
              <Mark />
              <span>{text(`import.outcome.${outcome}`)}</span>
              <strong>{formatQuantity(String(count), format)}</strong>
            </li>
          )
        })}
      </ul>
      {children}
      {groups.length > 0 && (
        <div className="import-groups">
          <p>{text(loaded ? 'import.groups.made' : 'import.groups.new')}</p>
          <ul aria-label={text(loaded ? 'import.groups.made' : 'import.groups.new')} tabIndex={0}>
            {groups.map((group) => (
              <li key={group}>{group}</li>
            ))}
          </ul>
        </div>
      )}
      {rows.length > 0 && (
        <div className="import-rows">
          <table aria-label={text('import.rows')}>
            <thead>
              <tr>
                <th>{text('import.column.row')}</th>
                <th>{text('import.column.outcome')}</th>
                {columns.map((column) => (
                  <th key={column.field}>{columnName(column.field)}</th>
                ))}
                <th>{text('import.column.reason')}</th>
              </tr>
            </thead>
            <tbody>
              {rows.map((row) => {
                const Mark = MARKS[row.outcome]
                return (
                  <tr key={row.number} className={`import-${row.outcome}`}>
                    <td className="import-number" data-label={text('import.column.row')}>
                      {row.number}
                    </td>
                    <td className="import-outcome">
                      <Mark />
                      {text(`import.outcome.${row.outcome}`)}
                    </td>
                    {columns.map((column) => (
                      <td key={column.field} className={row[column.of] ? column.className : `${column.className} none`}>
                        {row[column.of] || '—'}
                      </td>
                    ))}
                    <td className="import-reasons">
                      {reasons(row).map((reason, index) => (
                        <div key={index} className={reason.warning ? 'import-warning' : undefined}>
                          {reason.warning && <WarningIcon />}
                          {reason.column && <b>{reason.column}: </b>}
                          {reason.text}
                        </div>
                      ))}
                    </td>
                  </tr>
                )
              })}
            </tbody>
          </table>
        </div>
      )}
    </>
  )
}
