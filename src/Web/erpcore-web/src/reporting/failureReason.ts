import { useIntl } from 'react-intl'
import { message } from '../i18n/locale'
import { useReason } from '../i18n/useProblemTitle'
import { ProblemError } from '../metadata/api'

/** Why a report read failed. A 5xx with no code, or no answer at all, says so in words; the status stays in the details (ERPCO-752). */
export function useFailureReason(): (cause: unknown) => string {
  const intl = useIntl()
  const reason = useReason('reports.forbidden')
  return (cause) =>
    cause instanceof ProblemError && cause.status >= 500 && cause.code === undefined
      ? intl.formatMessage(message('problem.noAnswer'))
      : reason(cause)
}
