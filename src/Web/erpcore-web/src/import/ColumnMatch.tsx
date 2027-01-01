import { useRef, useState, type ReactNode } from 'react'
import { useIntl } from 'react-intl'
import { useDisplayFormat } from '../i18n/displayFormat'
import { formatQuantity } from '../i18n/format'
import { message, type MessageKey } from '../i18n/locale'
import { HeaderRow } from './HeaderRow'
import {
  columnsParam,
  isBound,
  isOffered,
  matchProblems,
  newMatch,
  NOT_LOADED,
  wordKey,
  type FileChoice,
  type ImportLook,
  type LookColumn,
  type Match,
  type MatchProblem,
} from './match'

const ELSEWHERE: Record<string, MessageKey> = {
  prices: 'columnMatch.elsewhere.prices',
  openingStock: 'columnMatch.elsewhere.openingStock',
  debts: 'columnMatch.elsewhere.debts',
}

export function useColumnMatchText() {
  const intl = useIntl()
  const format = useDisplayFormat()
  const text = (key: MessageKey, values?: Record<string, string | number>) => intl.formatMessage(message(key), values)

  /** A header written twice does not say which column is meant, so its place goes with it. */
  function columnName(column: LookColumn, columns: readonly LookColumn[]): string {
    const place = text('import.columnNumber', { number: column.column })
    if (!column.header) return place
    return columns.filter((each) => each.header === column.header).length > 1 ? `${column.header} (${place})` : column.header
  }

  function problemText(problem: MatchProblem, columns: readonly LookColumn[]): string {
    if (problem.kind === 'reading') return text('columnMatch.header.reading')
    if (problem.kind === 'noRows') return text('columnMatch.header.noRows', { row: problem.row })
    if (problem.kind === 'unchosen')
      return text('columnMatch.problem.unchosen', { column: columnName(problem.column, columns) })
    if (problem.kind === 'needed')
      // A company without a default VAT rate has a second way out.
      return text(problem.field.name === 'vatRate' ? 'columnMatch.problem.neededVat' : 'columnMatch.problem.needed', {
        field: problem.field.label,
      })
    return text('columnMatch.problem.twice', {
      field: problem.field.label,
      columns: problem.columns.map((column) => `«${columnName(column, columns)}»`).join(', '),
    })
  }

  return {
    text,
    columnName,
    number: (value: number) => formatQuantity(String(value), format),
    /** Every reason the file cannot be checked yet. */
    problems: (match: Match, supplied?: readonly string[]) =>
      matchProblems(match, supplied).map((problem) => problemText(problem, match.look.columns)),
  }
}

/** The table that says which column is which, the words of a choice, and what is still missing. */
export function ColumnMatch({
  match,
  onChange,
  relook,
  problems,
  noteOf,
  disabled,
  children,
}: {
  match: Match
  /** Given as a change to the latest match, since the words arrive later than the choice that asked for them. */
  onChange: (change: (match: Match) => Match) => void
  /** Reads the file again: with these columns, for the words of one that now takes a choice, or from another header row. */
  relook: (choice: FileChoice) => Promise<ImportLook>
  problems: string[]
  /** What one kind of file says about a column, before the words every file has. `chosen` is empty while nothing is chosen. */
  noteOf?: (column: LookColumn, chosen: string) => string | null
  disabled?: boolean
  /** What else has to be said about the file, under the table. */
  children?: ReactNode
}) {
  const { text, columnName, number } = useColumnMatchText()
  const { look, matching } = match
  const asked = useRef(0)
  const [failed, setFailed] = useState(false)

  function choose(column: number, field: string) {
    const next = { look, matching: { ...matching, columns: { ...matching.columns, [column]: field } } }
    onChange((latest) => ({ ...latest, matching: { ...latest.matching, columns: next.matching.columns } }))
    if (!look.fields.some((each) => each.options?.length)) return
    const turn = ++asked.current
    relook({ columns: columnsParam(next), headerRow: look.headerRow }).then(
      (read) => {
        if (turn === asked.current)
          onChange((latest) => ({ ...latest, look: { ...latest.look, words: read.words, wordCount: read.wordCount } }))
      },
      // The words stay as they were; the check names every row whose word it does not know.
      () => {},
    )
  }

  /** Another row has other names, so what was chosen for the columns of the last one is not kept. */
  function pickRow(row: number) {
    const turn = ++asked.current
    setFailed(false)
    onChange((latest) => ({ ...latest, reading: row }))
    relook({ headerRow: row }).then(
      (read) => {
        if (turn === asked.current) onChange(() => newMatch(read))
      },
      () => {
        if (turn !== asked.current) return
        setFailed(true)
        onChange((latest) => ({ ...latest, reading: undefined }))
      },
    )
  }

  const say = (field: string, word: string, value: string) =>
    onChange((latest) => ({
      ...latest,
      matching: { ...latest.matching, words: { ...latest.matching.words, [wordKey(field, word)]: value } },
    }))

  /** Why a column is left as it is, or what has to be decided about it. */
  function note(column: LookColumn): string | null {
    const chosen = matching.columns[column.column]
    const own = noteOf?.(column, chosen)
    if (own) return own
    if (!chosen) return text('columnMatch.unsure')
    if (column.problem === 'suggested' && chosen === column.field) return text('columnMatch.suggested')
    if (chosen !== NOT_LOADED) return null
    if (column.problem === 'unsupported' || (column.field && !isOffered(look, column)))
      return text('columnMatch.unsupported')
    const elsewhere = column.elsewhere.filter((each) => Object.hasOwn(ELSEWHERE, each))
    return elsewhere.length > 0 ? elsewhere.map((each) => text(ELSEWHERE[each])).join(' ') : null
  }

  const { totals } = look
  const words = look.words.filter((word) => isBound(match, word.field))

  return (
    <>
      <HeaderRow match={match} onPick={pickRow} failed={failed} disabled={disabled} />
      <p>{text('columnMatch.intro')}</p>
      {look.remembered && <p className="muted">{text('columnMatch.remembered')}</p>}
      <div className="import-rows column-match">
        <table aria-label={text('columnMatch.columns')}>
          <thead>
            <tr>
              <th>{text('columnMatch.inFile')}</th>
              <th>{text('columnMatch.samples')}</th>
              <th>{text('columnMatch.inErp')}</th>
            </tr>
          </thead>
          <tbody>
            {look.columns.map((column) => {
              const chosen = matching.columns[column.column]
              const said = note(column)
              return (
                <tr key={column.column} className="column-row">
                  <th scope="row">{columnName(column, look.columns)}</th>
                  <td className="muted column-samples">
                    {column.samples.join(', ')}
                  </td>
                  <td>
                    <select
                      aria-label={columnName(column, look.columns)}
                      aria-invalid={!chosen || undefined}
                      disabled={disabled || match.reading !== undefined}
                      value={chosen}
                      onChange={(event) => choose(column.column, event.target.value)}
                    >
                      {!chosen && <option value="">{text('columnMatch.choose')}</option>}
                      {look.fields.map((field) => (
                        <option key={field.name} value={field.name}>
                          {field.label}
                        </option>
                      ))}
                      <option value={NOT_LOADED}>{text('columnMatch.notLoaded')}</option>
                    </select>
                    {said && <small className={chosen ? 'column-note muted' : 'column-note column-unsure'}>{said}</small>}
                  </td>
                </tr>
              )
            })}
          </tbody>
        </table>
      </div>

      {totals.length > 0 && (
        <label className="check total-rows">
          <input
            type="checkbox"
            checked={!matching.keepTotals}
            disabled={disabled}
            onChange={(event) => {
              const keepTotals = !event.target.checked
              onChange((latest) => ({ ...latest, matching: { ...latest.matching, keepTotals } }))
            }}
          />
          {totals.length === 1
            ? text('columnMatch.total', { row: totals[0].row, word: totals[0].word })
            : text('columnMatch.totals', { rows: totals.map((total) => total.row).join(', ') })}
        </label>
      )}

      {words.length > 0 && (
        <>
          <h3>{text('columnMatch.words')}</h3>
          <div className="column-words">
            {words.map((word) => {
              const field = look.fields.find((each) => each.name === word.field)
              const value = matching.words[wordKey(word.field, word.word)] ?? word.value ?? ''
              const name = text('columnMatch.word', { word: word.word, field: field?.label ?? word.field, rows: word.rows })
              return (
                <label key={wordKey(word.field, word.word)}>
                  <span>{name}</span>
                  <select
                    aria-label={name}
                    aria-invalid={!value || undefined}
                    disabled={disabled}
                    value={value}
                    onChange={(event) => say(word.field, word.word, event.target.value)}
                  >
                    {!value && <option value="">{text('columnMatch.choose')}</option>}
                    {field?.options?.map((option) => (
                      <option key={option.value} value={option.value}>
                        {option.label}
                      </option>
                    ))}
                  </select>
                </label>
              )
            })}
          </div>
          {look.wordCount > look.words.length && (
            <p className="muted">
              {text('columnMatch.wordsMore', { shown: number(look.words.length), total: number(look.wordCount) })}
            </p>
          )}
        </>
      )}

      {children}

      {problems.length > 0 && (
        <ul role="status" className="column-problems">
          {problems.map((problem) => (
            <li key={problem}>{problem}</li>
          ))}
        </ul>
      )}
    </>
  )
}
