import { afterEach, describe, expect, it } from 'vitest'
import { missingMoney } from './missingMoney'

afterEach(() => document.body.replaceChildren())

/** The two boxes of a money window, in the order of the windows that ask for the date first. */
function boxes() {
  document.body.innerHTML = '<div><input type="date"><input inputmode="decimal"><input inputmode="decimal"></div>'
  const fields = document.body.firstElementChild!
  const [date, amount] = fields.querySelectorAll('input')
  return { fields, date, amount }
}

describe('what a money window lacks (decision 174)', () => {
  it.each([
    ['the amount', true, false, 'payment.incomplete.amount', 'amount'],
    ['the date', false, true, 'payment.incomplete.date', 'date'],
    ['both', true, true, 'payment.incomplete', 'amount'],
  ] as const)('names %s and puts the cursor there', (_, noAmount, noDate, key, box) => {
    const all = boxes()

    expect(missingMoney(all.fields, noAmount, noDate)).toBe(key)
    expect(document.activeElement).toBe(all[box])
  })
})
