import { useIntl } from 'react-intl'
import { ForbiddenError } from '../auth/apiFetch'
import { message } from '../i18n/locale'
import { plainReason } from '../i18n/plainReason'
import { useProblemDetail, type Said } from '../i18n/useProblemTitle'
import { ProblemError } from '../metadata/api'

/** What a failed request says to the user: the app's sentence for its code, else the server's title, field messages and code; or that the right is missing. */
export function useFailureText(): (cause: unknown, unit?: string | null, currency?: string) => Said {
  const intl = useIntl()
  const detail = useProblemDetail()
  return (cause, unit, currency) => {
    if (cause instanceof ForbiddenError) return { text: intl.formatMessage(message('sales.forbidden')) }
    if (cause instanceof ProblemError) return detail(cause, unit, currency)
    return { text: plainReason(intl, cause) }
  }
}
