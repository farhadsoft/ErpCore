import { addDecimals } from '../journal/decimal'
import { opposite } from '../tills/TillAfter'
import type { OpenDebt } from './api'

/** What a payment takes from one debt, and what is left of the debt after it. */
export type Part = { debt: OpenDebt; take: string | null; left: string }

const isZero = (amount: string) => /^-?0+(\.0+)?$/.test(amount)

/**
 * The server's order shown before the money is sent: a payment names no receipt and closes the debts as they are listed, the
 * oldest first. A sum above the whole debt takes nothing, since it is refused.
 */
export function allocate(debts: readonly OpenDebt[], amount: string): Part[] {
  const whole = addDecimals(['0.00', ...debts.map((debt) => debt.owed)])
  const over = addDecimals([whole ?? '0', opposite(amount)])
  let rest = over === null || over.startsWith('-') ? '0' : amount
  return debts.map((debt) => {
    if (isZero(rest)) return { debt, take: null, left: debt.owed }
    const after = addDecimals([rest, opposite(debt.owed)])!
    if (!after.startsWith('-')) {
      rest = after
      return { debt, take: debt.owed, left: '0.00' }
    }
    const take = addDecimals(['0.00', rest])!
    rest = '0'
    return { debt, take, left: addDecimals([debt.owed, opposite(take)])! }
  })
}
