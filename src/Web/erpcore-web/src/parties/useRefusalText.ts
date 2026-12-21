import { useIntl } from 'react-intl'
import { ForbiddenError } from '../auth/apiFetch'
import { message } from '../i18n/locale'
import { useRecordRefusal } from '../metadata/useRecordRefusal'

/** A refusal in the app language. The party routes answer a missing permission with a bare 403, which has no code to word it by. */
export function useRefusalText(): (cause: unknown) => string {
  const intl = useIntl()
  const refusal = useRecordRefusal()
  return (cause) =>
    cause instanceof ForbiddenError && cause.code === undefined
      ? intl.formatMessage(message('record.refusal.metadata.forbidden'))
      : refusal.text(cause)
}
