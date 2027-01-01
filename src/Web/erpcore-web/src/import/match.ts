import { apiFetch } from '../auth/apiFetch'
import { readProblem } from '../metadata/api'

/*
 * Which column of a file is which field (ERPCO-960). The server reads the file and says what it would take each column for;
 * the person corrects that, and it goes with the check and the load as query words. The file itself is never changed.
 */

export type LookColumn = {
  /** The column's place in the file, counted from 1. */
  column: number
  header?: string | null
  samples: string[]
  field?: string | null
  /**
   * `unknown`, `ambiguous`, `unsupported`, `repeated` or `unnamed`; nothing when the column is read as it is. `suggested`: the
   * field is likely by the name, and is read only once the person sends it. In a file of debts also `balance`, a word that may
   * mean a debt either way, and `not_kept`, a document a supplier's debt has no place for.
   */
  problem?: string | null
  /** The other loads that take such a column: `prices`, `openingStock` or `debts`. */
  elsewhere: string[]
}

export type LookField = { name: string; label: string; needed: boolean; options?: { value: string; label: string }[] | null }

/** A word of a column that takes a choice, and what it means; nothing when nothing says so. */
export type LookWord = { field: string; word: string; value?: string | null; rows: number }

/** One of the first rows of the file; an empty cell is null, and one the reader may not see is "…". */
export type LookRow = { row: number; cells: (string | null)[] }

/** A row that only adds up the others, and the word that says so. */
export type TotalRow = { row: number; word: string }

export type ImportLook = {
  /** The rows to load: under the column names, without the total rows. */
  rows: number
  /** The row the column names were read from. */
  headerRow: number
  firstRows: LookRow[]
  totals: TotalRow[]
  columns: LookColumn[]
  fields: LookField[]
  words: LookWord[]
  wordCount: number
  /** A column or a word is as it was chosen for an earlier file. */
  remembered?: boolean
}

export const NOT_LOADED = '-'

/** The most words one request may explain, as the server has it. */
const MAX_WORDS = 50

/** `columns`: a field, `-` for not loaded, or empty while the person has to choose. `words`: only what the person said. */
export type Matching = { columns: Record<number, string>; words: Record<string, string>; keepTotals?: boolean }

/** `reading` is the row the person picked for the column names, until the file is read again from it. */
export type Match = { look: ImportLook; matching: Matching; reading?: number }

/** What goes with a check or a load. */
export type FileChoice = {
  columns?: string
  words?: string[]
  warehouseId?: string
  headerRow?: number
  keepTotals?: boolean
}

export const wordKey = (field: string, word: string) => `${field}\n${word}`

/** Whether the column's field is one this load offers: the server also names fields this company does not have. */
export const isOffered = (look: ImportLook, column: LookColumn) => look.fields.some((field) => field.name === column.field)

/** Where two fields or two columns claim one, or a balance may be owed either way, nothing is chosen for the person. */
const UNDECIDED = ['ambiguous', 'repeated', 'balance']

/** The server's suggestions, already chosen. */
export function startMatching(look: ImportLook): Matching {
  return {
    columns: Object.fromEntries(
      look.columns.map((column) => [
        column.column,
        column.problem && UNDECIDED.includes(column.problem)
          ? ''
          : column.field && (!column.problem || column.problem === 'suggested') && isOffered(look, column)
            ? column.field
            : NOT_LOADED,
      ]),
    ),
    words: {},
  }
}

export const newMatch = (look: ImportLook): Match => ({ look, matching: startMatching(look) })

/** How many rows a check would read. */
export const rowsOf = ({ look, matching }: Match) => look.rows + (matching.keepTotals ? look.totals.length : 0)

export const knowsNoName = (look: ImportLook) => look.columns.every((column) => !column.field)

export const isBound = (match: Match, field: string) => Object.values(match.matching.columns).includes(field)

export const columnsParam = ({ look, matching }: Match) =>
  look.columns.map((column) => `${column.column}:${matching.columns[column.column] || NOT_LOADED}`).join(',')

export function choiceOf(match: Match): FileChoice {
  const words = Object.entries(match.matching.words).flatMap(([key, value]) => {
    const split = key.indexOf('\n')
    const field = key.slice(0, split)
    return value && isBound(match, field) ? [`${field}:${value}:${key.slice(split + 1)}`] : []
  })
  return {
    columns: columnsParam(match),
    words: words.slice(0, MAX_WORDS),
    // The columns were read from this row, so it goes with them whether it was found or picked.
    headerRow: match.look.headerRow,
    ...(match.matching.keepTotals && { keepTotals: true }),
  }
}

export function choiceQuery(choice: FileChoice | undefined, query = new URLSearchParams()): URLSearchParams {
  if (choice?.columns) query.set('columns', choice.columns)
  for (const word of choice?.words ?? []) query.append('word', word)
  if (choice?.headerRow) query.set('headerRow', String(choice.headerRow))
  if (choice?.keepTotals) query.set('keepTotals', 'true')
  if (choice?.warehouseId) query.set('warehouseId', choice.warehouseId)
  return query
}

/** What the file's columns and words would be. It saves nothing. */
export async function lookAtFile(
  path: string,
  upload: { bytes: ArrayBuffer; type: string },
  query: URLSearchParams,
  signal?: AbortSignal,
): Promise<ImportLook> {
  const response = await apiFetch(`${path}?${query}`, {
    method: 'POST',
    headers: { 'Content-Type': upload.type },
    body: upload.bytes,
    signal,
  })
  if (!response.ok) throw await readProblem(response)
  return (await response.json()) as ImportLook
}

export type MatchProblem =
  | { kind: 'reading' }
  | { kind: 'noRows'; row: number }
  | { kind: 'unchosen'; column: LookColumn }
  | { kind: 'twice'; field: LookField; columns: LookColumn[] }
  | { kind: 'needed'; field: LookField }

/** Everything that stops the check, all at once. `supplied` names the needed fields that come from elsewhere. */
export function matchProblems(match: Match, supplied: readonly string[] = []): MatchProblem[] {
  const { look, matching } = match
  // The columns on screen are not the ones of the picked row yet.
  if (match.reading) return [{ kind: 'reading' }]
  if (rowsOf(match) === 0) return [{ kind: 'noRows', row: look.headerRow }]
  const unchosen: MatchProblem[] = look.columns
    .filter((column) => !matching.columns[column.column])
    .map((column) => ({ kind: 'unchosen', column }))
  const fields = look.fields.flatMap((field): MatchProblem[] => {
    const columns = look.columns.filter((column) => matching.columns[column.column] === field.name)
    if (columns.length > 1) return [{ kind: 'twice', field, columns }]
    return columns.length === 0 && field.needed && !supplied.includes(field.name) ? [{ kind: 'needed', field }] : []
  })
  return [...unchosen, ...fields]
}
