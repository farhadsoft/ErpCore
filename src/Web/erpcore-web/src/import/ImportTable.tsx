import type { ReactNode } from 'react'
import { useIntl } from 'react-intl'
import { offeredRateCodes, useVatRates } from '../catalog/vatRateField'
import { CheckIcon, PlusIcon, SkipIcon, WarningIcon } from '../components/icons'
import { useDisplayFormat } from '../i18n/displayFormat'
import { formatQuantity } from '../i18n/format'
import { message, type MessageKey } from '../i18n/locale'
import type { EntityDefinition } from '../metadata/types'
import { useCompanyToday } from '../today'
import type { ImportEntity, ImportOutcome, ImportReport } from './api'
import { useImportText } from './text'

/* The counts read the same way every time; the rows start with the bad ones, which something has to be done about. */
const COUNTED: ImportOutcome[] = ['invalid', 'new', 'role', 'existing']
const LISTED: ImportOutcome[] = ['invalid', 'role', 'new', 'existing']
const COUNTED_AFTER: ImportOutcome[] = ['created', 'roleAdded', 'skipped', 'failed']
const LISTED_AFTER: ImportOutcome[] = ['failed', 'roleAdded', 'created', 'skipped']

/* Most files have no such row, so its count is there only when there is one. */
const RARE: ImportOutcome[] = ['role', 'roleAdded']

/* Each outcome has its own mark and word, so colour is not the only sign. */
const MARKS: Record<ImportOutcome, () => React.JSX.Element> = {
  invalid: WarningIcon,
  failed: WarningIcon,
  new: PlusIcon,
  role: PlusIcon,
  created: CheckIcon,
  roleAdded: CheckIcon,
  existing: SkipIcon,
  skipped: SkipIcon,
}

/** What a check or a load says: the counts, and every row with its reasons. */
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
  // The rates are read only for a file that has a refused one, and a row then names those the company offers today.
  const refusedRate = entity === 'product' && report.rows.some((row) => row.errors.some((error) => error.code.startsWith('catalog.vat_rate_')))
  const vatRates = useVatRates(refusedRate)
  const today = useCompanyToday(undefined, refusedRate)
  const { columnName, optionName, reasons } = useImportText(entity, definition, Array.isArray(vatRates) ? offeredRateCodes(vatRates, today) : [])
  const text = (key: MessageKey) => intl.formatMessage(message(key))
  const order = loaded ? LISTED_AFTER : LISTED
  // Within one outcome the rows with a warning come first: they are what is there to look at.
  const warned = (row: ImportReport['rows'][number]) => (row.warnings?.length ? 0 : 1)
  const rows = [...report.rows].sort(
    (a, b) => order.indexOf(a.outcome) - order.indexOf(b.outcome) || warned(a) - warned(b) || a.number - b.number,
  )
  const key = { field: entity === 'product' ? 'code' : 'taxId', of: 'key' as const, className: 'import-key' }
  const name = { field: 'name', of: 'name' as const, className: 'import-name' }
  const kind = { field: 'kind', of: 'kind' as const, className: 'import-key' }
  // A product is found by its code, a customer or a supplier by the name. Their kind is shown because a file without it gets one all the same.
  const columns = entity === 'product' ? [key, name] : [name, kind, key]
  const groups = report.newGroups ?? []

  return (
    <>
      <ul className="import-counts" aria-label={text('import.counts')}>
        {(loaded ? COUNTED_AFTER : COUNTED).map((outcome) => {
          const Mark = MARKS[outcome]
          const count = report.counts[outcome] ?? 0
          if (count === 0 && RARE.includes(outcome)) return null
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
                        {(column.of === 'kind' && row.kind ? optionName('kind', row.kind) : row[column.of]) || '—'}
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
