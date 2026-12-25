import { useIntl } from 'react-intl'
import { message, type MessageKey } from '../i18n/locale'
import type { Said } from '../i18n/useProblemTitle'
import { answerLost } from '../sales/actionKeys'
import { useFailureText } from './useFailureText'

/**
 * What a money window says when no answer came: that it is not known whether the money was recorded, then what to look at before
 * it is entered again. Null when the server did answer: then the window can say that nothing was recorded.
 */
export function useLostAnswer(): (cause: unknown, next: MessageKey) => Said | null {
  const intl = useIntl()
  const reason = useFailureText()
  return (cause, next) =>
    answerLost(cause)
      ? {
          text: intl.formatMessage(message('lost.unknown')),
          next: intl.formatMessage(message(next)),
          reference: reason(cause).reference,
        }
      : null
}
