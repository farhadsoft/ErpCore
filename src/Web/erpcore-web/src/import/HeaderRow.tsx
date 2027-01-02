import { useId, useState } from 'react'
import { useIntl } from 'react-intl'
import { message, type MessageKey } from '../i18n/locale'
import { knowsNoName, rowsOf, type Match } from './match'

/** Which row the column names are in, and the first rows of the file to pick another one (ERPCO-995). */
export function HeaderRow({
  match,
  onPick,
  failed,
  disabled,
}: {
  match: Match
  onPick: (row: number) => void
  /** The row that was picked last could not be read. */
  failed: boolean
  disabled?: boolean
}) {
  const intl = useIntl()
  const { look } = match
  // Where nothing is known or nothing is left to load, the row is the first thing to look at.
  const [open, setOpen] = useState(() => knowsNoName(look) || rowsOf(match) === 0)
  const group = useId()
  const text = (key: MessageKey, values?: Record<string, string | number>) => intl.formatMessage(message(key), values)
  const above = look.headerRow - 1
  const chosen = match.reading ?? look.headerRow
  const width = Math.max(0, ...look.firstRows.map((row) => row.cells.length))

  return (
    <>
      <p className="header-row">
        <span>
          {intl.formatMessage(message('columnMatch.header.row'), { row: <strong key="row">{look.headerRow}</strong> })}
        </span>
        {above > 0 && <span>{text('columnMatch.header.above', { count: above })}</span>}
        <button type="button" className="link-button" aria-expanded={open} onClick={() => setOpen(!open)}>
          {text(open ? 'columnMatch.header.hide' : 'columnMatch.header.other')}
        </button>
      </p>
      {open && (
        <>
          {/* Outside the box that scrolls sideways: on a phone a swipe must not take the sentence away. */}
          <p className="muted header-pick-hint">{text('columnMatch.header.hint')}</p>
          <div className="header-pick">
            <table aria-label={text('columnMatch.header.pick')}>
              <tbody>
                {look.firstRows.map(({ row, cells }) => (
                  <tr key={row} className={row === chosen ? 'chosen' : row < chosen ? 'above' : undefined}>
                    <td>
                      <label>
                        <input
                          type="radio"
                          name={group}
                          aria-label={[text('columnMatch.header.number', { row }), ...cells.filter(Boolean)].join(' ')}
                          checked={row === chosen}
                          // An empty row names no column.
                          disabled={disabled || !cells.some(Boolean)}
                          onChange={() => onPick(row)}
                        />
                        {row}
                      </label>
                    </td>
                    {Array.from({ length: width }, (_, index) => (
                      <td key={index} title={cells[index] ?? undefined}>
                        {cells[index]}
                      </td>
                    ))}
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        </>
      )}
      {failed && (
        <p role="alert" className="error">
          {text('columnMatch.header.failed')}
        </p>
      )}
    </>
  )
}
