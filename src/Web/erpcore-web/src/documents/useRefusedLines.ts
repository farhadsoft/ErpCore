import type { Said } from '../i18n/useProblemTitle'
import { ProblemError } from '../metadata/api'
import { useFailureText } from './useFailureText'

/** A line a refusal names: its place from 0 among the lines sent, the field, and what to say there. */
export type RefusedLine = { index: number; field: string; said: Said }

/**
 * The lines a refused save names (decision 174): each with its own sentence when the server found several faults, else the one its
 * `errors` point at, with `said`, the sentence of the whole refusal.
 */
export function useRefusedLines(): (cause: unknown, said: Said) => RefusedLine[] {
  const failure = useFailureText()
  return (cause, said) => {
    if (!(cause instanceof ProblemError)) return []
    if (cause.lineFaults) {
      return cause.lineFaults.map(({ index, field, code, price }) => {
        const alone = new ProblemError(cause.status, cause.message, code, {}, undefined, {}, undefined, undefined, price)
        return { index, field, said: failure(alone) }
      })
    }
    const at = Object.keys(cause.errors)
      .map((path) => /^\/?lines\/(\d+)\/(\w+)$/.exec(path))
      .find((match) => match !== null)
    return at ? [{ index: Number(at[1]), field: at[2], said }] : []
  }
}
