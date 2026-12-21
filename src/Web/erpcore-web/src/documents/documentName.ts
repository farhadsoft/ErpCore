import type { IntlShape } from 'react-intl'
import { message } from '../i18n/locale'

/** What a sales document is called in a title or a question: its number once posted, "draft" before. */
export function documentName(intl: IntlShape, kind: string, number: string | null | undefined): string {
  const credit = kind === 'credit_note'
  return number
    ? intl.formatMessage(message(credit ? 'form.title.credit_note' : 'form.title.invoice'), { number })
    : intl.formatMessage(message(credit ? 'form.title.creditDraft' : 'form.title.draft'))
}
