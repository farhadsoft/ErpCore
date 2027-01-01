import { useIntl } from 'react-intl'
import { message, type MessageKey } from '../i18n/locale'
import type { TotalRow } from './match'

/**
 * What a check or a load says of the rows it did not read; an answer without it left nothing out. `remembered`: a column or a
 * word was read as it was chosen for an earlier file.
 */
export type LeftOutRows = { headerRow?: number; totals?: TotalRow[]; remembered?: boolean }

export const leftOutCount = ({ headerRow = 1, totals = [] }: LeftOutRows) => headerRow - 1 + totals.length

/**
 * The rows above the column names and the total rows, by the file's own numbers, and that the columns are read as before;
 * nothing when neither is so.
 */
export function LeftOut({ headerRow = 1, totals = [], remembered }: LeftOutRows) {
  const intl = useIntl()
  const text = (key: MessageKey, values?: Record<string, string | number>) => intl.formatMessage(message(key), values)
  const above = headerRow - 1
  const parts = [
    ...(above > 0 ? [text('columnMatch.leftOut.above', { count: above, rows: above === 1 ? '1' : `1–${above}` })] : []),
    ...(totals.length > 0
      ? [text('columnMatch.leftOut.totals', { count: totals.length, rows: totals.map((total) => total.row).join(', ') })]
      : []),
  ]
  return (
    <>
      {parts.length > 0 && <p className="left-out">{text('columnMatch.leftOut', { rows: parts.join(', ') })}</p>}
      {remembered && <p className="left-out">{text('columnMatch.remembered')}</p>}
    </>
  )
}
