import type { IntlShape } from 'react-intl'
import type { DisplayFormat } from '../i18n/format'
import { formatDate } from '../i18n/format'
import { message } from '../i18n/locale'

/** What a sales document is called in a title or a question: its number once posted, "draft" before. */
export function documentName(intl: IntlShape, kind: string, number: string | null | undefined): string {
  const credit = kind === 'credit_note'
  return number
    ? intl.formatMessage(message(credit ? 'form.title.credit_note' : 'form.title.invoice'), { number })
    : intl.formatMessage(message(credit ? 'form.title.creditDraft' : 'form.title.draft'))
}

/** What a customer order is called in a question or beside a link: with its number, where the answer gives one. */
export function orderName(intl: IntlShape, number: string | null | undefined): string {
  return number ? intl.formatMessage(message('order.name'), { number }) : intl.formatMessage(message('journal.column.order'))
}

/** A customer order's title: its number and date. */
export function orderTitle(
  intl: IntlShape,
  order: { number?: string | null; orderDate: string },
  format: DisplayFormat,
): string {
  const date = formatDate(order.orderDate, format)
  return order.number
    ? intl.formatMessage(message('order.title.numbered'), { number: order.number, date })
    : intl.formatMessage(message('order.title'), { date })
}
