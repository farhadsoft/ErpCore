import { useIntl } from 'react-intl'
import { ForbiddenError } from '../auth/apiFetch'
import { message } from '../i18n/locale'
import { useProblemDetail } from '../i18n/useProblemTitle'
import { ProblemError } from '../metadata/api'

/** What a failed request says to the user: the app's sentence for its code, else the server's title, field messages and code; or that the right is missing. */
export function useFailureText(): (cause: unknown) => string {
  const intl = useIntl()
  const detail = useProblemDetail()
  return (cause) => {
    if (cause instanceof ForbiddenError) return intl.formatMessage(message('sales.forbidden'))
    if (cause instanceof ProblemError) return detail(cause)
    return cause instanceof Error ? cause.message : String(cause)
  }
}
