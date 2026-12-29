import { useIntl } from 'react-intl'
import { ForbiddenError } from '../auth/apiFetch'
import { LoadError, NoPermission } from '../components/states'
import { message, type MessageKey } from '../i18n/locale'
import { useProblemDetail } from '../i18n/useProblemTitle'
import { ProblemError } from '../metadata/api'
import { heavyReadRefusal } from '../reporting/heavyRead'

/** Why a ledger read failed: no permission is said as such; anything else carries its reason and can be tried again. */
export function ReadFailure({ failure, failedKey, onRetry }: { failure: unknown; failedKey: MessageKey; onRetry: () => void }) {
  const intl = useIntl()
  const detail = useProblemDetail()
  if (failure === null) return null

  if (failure instanceof ForbiddenError) return <NoPermission text={intl.formatMessage(message('trialBalance.forbidden'))} />

  const heavy = heavyReadRefusal(failure)
  // The number support asks for stands in the details under the sentence.
  const reason = failure instanceof ProblemError ? detail(failure).text : failure instanceof Error ? failure.message : String(failure)
  return (
    <LoadError
      text={
        heavy
          ? intl.formatMessage(message(heavy))
          : intl.formatMessage(message(failedKey), { reason })
      }
      cause={failure}
      onRetry={onRetry}
    />
  )
}
