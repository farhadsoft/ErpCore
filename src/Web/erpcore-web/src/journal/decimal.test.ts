import { describe, expect, it } from 'vitest'
import { addDecimals, totalsByCurrency } from './decimal'

describe('page totals are added as decimal strings (ERPCO-301)', () => {
  it.each([
    [['0.10', '0.20'], '0.30'],
    [['1', '2.5', '0.005'], '3.505'],
    [['-6.50', '6.50'], '0.00'],
    [['-0.05', '0.02'], '-0.03'],
    [['9007199254740993.01', '0.02'], '9007199254740993.03'],
    [[], '0'],
  ])('adds %j to %s', (values, total) => {
    expect(addDecimals(values)).toBe(total)
  })

  it('gives no total rather than a wrong one', () => {
    expect(addDecimals(['1.00', 'abc'])).toBeNull()
    expect(addDecimals(['1,5'])).toBeNull()
  })

  it('keeps the currencies apart, in the order they appear', () => {
    expect(
      totalsByCurrency([
        { amount: '0.10', currency: 'USD' },
        { amount: '5.00', currency: 'AZN' },
        { amount: '0.20', currency: 'USD' },
      ]),
    ).toEqual([
      { currency: 'USD', total: '0.30' },
      { currency: 'AZN', total: '5.00' },
    ])
  })
})
