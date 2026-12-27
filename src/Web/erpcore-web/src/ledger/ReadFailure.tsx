import { useIntl } from 'react-intl'
import { ForbiddenError } from '../auth/apiFetch'
import { LoadError, NoPermission } from '../components/states'
import { message, type MessageKey } from '../i18n/locale'
import { heavyReadRefusal } from '../reporting/heavyRead'

/** Why a ledger read failed: no permission is said as such; anything else carries its reason and can be tried again. */
export function ReadFailure({ failure, failedKey, onRetry }: { failure: unknown; failedKey: MessageKey; onRetry: () => void }) {
  const intl = useIntl()
  if (failure === null) return null

  if (failure instanceof ForbiddenError) return <NoPermission text={intl.formatMessage(message('trialBalance.forbidden'))} />

  const heavy = heavyReadRefusal(failure)
  return (
    <LoadError
      text={
        heavy
          ? intl.formatMessage(message(heavy))
          : intl.formatMessage(message(failedKey), { reason: failure instanceof Error ? failure.message : String(failure) })
      }
      cause={failure}
      onRetry={onRetry}
    />
  )
}
