import { describe, expect, it } from 'vitest'
import { addDecimals, multiplyAndRound, totalsByCurrency, totalsByUnit } from './decimal'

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

describe('a receipt line is rounded as the server rounds it (GH #968)', () => {
  it.each([
    ['0.5', '0.01', '0.01'], // half: away from zero, where half-to-even gives 0.00
    ['2.5', '0.01', '0.03'],
    ['120', '3.2', '384.00'],
    ['0.3333', '3', '1.00'],
    ['0.0001', '0.0001', '0.00'],
    ['99999999999999.9999', '2', '200000000000000.00'],
    ['-0.5', '0.01', '-0.01'],
    ['-0.0001', '0.0001', '0.00'],
  ])('%s x %s = %s', (quantity, unitCost, amount) => {
    expect(multiplyAndRound(quantity, unitCost, 2)).toBe(amount)
  })

  it('gives no amount rather than a wrong one', () => {
    expect(multiplyAndRound('1,5', '2', 2)).toBeNull()
    expect(multiplyAndRound('2', '', 2)).toBeNull()
  })

  it('keeps the units apart, in the order they appear', () => {
    expect(
      totalsByUnit([
        { quantity: '1.5', unit: 'LTR' },
        { quantity: '2', unit: 'C62' },
        { quantity: '0.25', unit: 'LTR' },
      ]),
    ).toEqual([
      { unit: 'LTR', total: '1.75' },
      { unit: 'C62', total: '2' },
    ])
  })
})
