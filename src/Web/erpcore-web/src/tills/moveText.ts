import type { IntlShape } from 'react-intl'
import { message, type MessageKey } from '../i18n/locale'
import type { MoveMethod } from './api'

/** A place money is in: the bank, a shop's till by the shop's name, or the till of a company or of cash without a shop. */
export function placeName(intl: IntlShape, method: MoveMethod, warehouseId: string | null, name: string | null, noShop?: boolean) {
  if (method === 'bank') return intl.formatMessage(message('expense.from.bank'))
  if (warehouseId !== null) return intl.formatMessage(message('move.till'), { name: name ?? '' })
  return intl.formatMessage(message(noShop ? 'move.noShop' : 'expense.from.till'))
}

/** What the owner did, for each way the money went. */
export const OWNER_DID: Record<'in' | 'out', MessageKey> = { in: 'ownerMoney.in', out: 'ownerMoney.out' }
