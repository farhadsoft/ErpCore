import type { IntlShape } from 'react-intl'
import { message, type MessageKey } from '../i18n/locale'
import type { ExpenseMethod } from './api'

/** The five articles every company has. The server sends their codes without a name. */
const BUILT_IN: Record<string, MessageKey> = {
  rent: 'expense.article.rent',
  salary: 'expense.article.salary',
  transport: 'expense.article.transport',
  utilities: 'expense.article.utilities',
  other: 'expense.article.other',
}

/** An article as the screen names it: the company's own under its name, the five in the user's language. */
export function articleName(intl: IntlShape, code: string, name: string | null): string {
  if (name) return name
  return Object.hasOwn(BUILT_IN, code) ? intl.formatMessage(message(BUILT_IN[code])) : code
}

export const PAID_FROM: Record<ExpenseMethod, MessageKey> = {
  cash: 'expense.from.till',
  bank: 'expense.from.bank',
}
