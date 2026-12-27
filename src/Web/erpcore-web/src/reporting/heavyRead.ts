import { ProblemError } from '../metadata/api'
import type { MessageKey } from '../i18n/locale'

/** The key of a report or export the server cannot give now (ERPCO-738): a whole sentence that says what to do. */
export function heavyReadKey(code: string | undefined): MessageKey | null {
  return code === 'app.report_busy' || code === 'app.report_too_large' ? (`refusal.${code}` as MessageKey) : null
}

/** The same for a failed read. */
export function heavyReadRefusal(cause: unknown): MessageKey | null {
  return cause instanceof ProblemError ? heavyReadKey(cause.code) : null
}
