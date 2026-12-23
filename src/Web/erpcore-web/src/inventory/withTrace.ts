import { traceIdOfCause } from '../auth/problem'
import type { Said } from '../i18n/useProblemTitle'

/** A posting that failed always says what to quote: the trace id alone where the refusal carries no `code · id` of its own. */
export const withTrace = (said: Said, cause: unknown): Said => ({ ...said, reference: said.reference ?? traceIdOfCause(cause) })
