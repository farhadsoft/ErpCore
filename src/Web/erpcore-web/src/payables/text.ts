import type { IntlShape } from 'react-intl'
import { message } from '../i18n/locale'
import type { OpenDebt } from './api'

/** A debt as a list names it: the goods receipt's number, or that it was owed before the company started here. */
export const debtName = (intl: IntlShape, debt: OpenDebt): string =>
  debt.kind === 'opening' ? intl.formatMessage(message('payables.debt.opening')) : (debt.number ?? '')
