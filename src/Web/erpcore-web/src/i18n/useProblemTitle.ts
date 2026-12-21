import { useIntl } from 'react-intl'
import { traceIdOfCause } from '../auth/problem'
import type { ProblemError } from '../metadata/api'
import en from '../locales/en.json'
import { useDisplayFormat } from './displayFormat'
import { formatQuantity } from './format'
import { message, type MessageKey } from './locale'

/** The message ids a refusal's code can have, in the order they are tried: the document screens' own, then the record pages'. */
const CODE_KEYS = ['refusal', 'record.refusal'] as const

/**
 * A refusal in the app language, found by the problem's stable `code`, so the sentence never depends on a server string. The
 * stock shortage prints its own facts in the company's display format, which the server cannot apply. Returns null for a problem
 * with no code or a code this bundle has no message for.
 */
function useTranslatedProblem(): (problem: ProblemError) => string | null {
  const intl = useIntl()
  const format = useDisplayFormat()
  return ({ code, shortage }) => {
    if (shortage) {
      return intl.formatMessage(message('stock.shortage'), {
        code: shortage.productCode,
        name: shortage.productName,
        available: formatQuantity(shortage.available, format),
        requested: formatQuantity(shortage.requested, format),
      })
    }

    if (code === undefined) return null
    const key = CODE_KEYS.map((prefix) => `${prefix}.${code}`).find((id) => Object.hasOwn(en, id))
    return key === undefined ? null : intl.formatMessage(message(key as MessageKey))
  }
}

/**
 * What support needs to find a failure: ` [code · id]` (no code part when the sentence already prints it, or the answer had none),
 * from the problem's validated trace id only. Nothing is added when the answer carried no valid id. Plain text, never a link.
 */
export function referenceOf(cause: unknown, codeShown = false): string {
  const id = traceIdOfCause(cause)
  if (id === undefined) return ''
  const code = (cause as { code?: unknown }).code
  return ` [${typeof code === 'string' && !codeShown ? `${code} · ` : ''}${id}]`
}

/** The server's own words and, when it sent one, its code: what a support ticket needs for a refusal this bundle cannot word. */
function untranslated({ message: title, code }: ProblemError, fields: readonly string[]): string {
  return [title, ...fields, ...(code === undefined ? [] : [`(${code})`])].join(' ')
}

/**
 * A refusal's headline: the app's own sentence where the problem's code (or its facts) has one, else the server's English title
 * and the code.
 */
export function useProblemTitle(): (problem: ProblemError) => string {
  const intl = useIntl()
  const translated = useTranslatedProblem()
  return (problem) => {
    const said = translated(problem)
    if (said !== null) return said + referenceOf(problem)
    // A 5xx without a code is the framework's: its title can be an exception's name.
    if (problem.status >= 500 && problem.code === undefined) return intl.formatMessage(message('problem.generic')) + referenceOf(problem)
    return untranslated(problem, []) + referenceOf(problem, true)
  }
}

/**
 * A refusal in full: the app's own sentence where there is one, which already says what the field messages would, else the
 * server's title, its field messages and the code.
 */
export function useProblemDetail(): (problem: ProblemError) => string {
  const intl = useIntl()
  const translated = useTranslatedProblem()
  return (problem) => {
    const said = translated(problem)
    if (said !== null) return said + referenceOf(problem)
    if (problem.status >= 500 && problem.code === undefined) return intl.formatMessage(message('problem.generic')) + referenceOf(problem)
    const fields = Object.values(problem.errors).flat()
    // With field messages the user fixes the input: no reference number beside them.
    return untranslated(problem, fields) + (fields.length === 0 ? referenceOf(problem, true) : '')
  }
}
