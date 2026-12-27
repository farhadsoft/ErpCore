import { addDecimals } from '../journal/decimal'
import { opposite } from '../tills/TillAfter'

/** Whether one amount is above another, both wire decimals. */
export const isAbove = (amount: string, limit: string) => {
  const over = addDecimals([amount, opposite(limit)])
  return over !== null && !over.startsWith('-') && /[1-9]/.test(over)
}

/** Nothing, or less than nothing. */
export const isNotPositive = (amount: string) => /^(-.*|0*(\.0*)?)$/.test(amount)
