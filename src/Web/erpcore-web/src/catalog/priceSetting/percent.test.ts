import { describe, expect, it } from 'vitest'
import { changeByPercent, percentUnits, priceUnits, type Method, type Step } from './percent'

const changed = (price: string, percent: string, step: Step, method: Method) => changeByPercent(price, percent, step, method)
const price = (value: string) => ({ kind: 'price', value })

describe('change by % of a price (GH #775)', () => {
  it.each<[string, string, Step, string, string, string]>([
    // price, %, step, arithmetic, up, down
    ['2.50', '1', '0.01', '2.53', '2.53', '2.52'],
    ['2.50', '1', '0.05', '2.55', '2.55', '2.50'],
    ['9.20', '-10', '0.10', '8.30', '8.30', '8.20'],
    ['10', '5', '1', '11.00', '11.00', '10.00'],
    ['1.2345', '0', '0.01', '1.23', '1.24', '1.23'],
    ['10', '10', '0.01', '11.00', '11.00', '11.00'],
  ])('%s by %s%% in steps of %s', (base, percent, step, arithmetic, up, down) => {
    expect(changed(base, percent, step, 'arithmetic')).toEqual(price(arithmetic))
    expect(changed(base, percent, step, 'up')).toEqual(price(up))
    expect(changed(base, percent, step, 'down')).toEqual(price(down))
  })

  it('takes a comma and the typographic minus', () => {
    expect(changed('9,20', '2,5', '0.01', 'arithmetic')).toEqual(price('9.43'))
    expect(changed('10', '−50', '0.01', 'arithmetic')).toEqual(price('5.00'))
    expect(percentUnits('+2,5')).toBe(25_000n)
  })

  it('keeps every digit of a large price: none goes through a float', () => {
    expect(changed('99999999999999.99', '0', '0.01', 'arithmetic')).toEqual(price('99999999999999.99'))
  })

  it('refuses a result below zero and one too large to store, and allows zero', () => {
    expect(changed('10', '-101', '0.01', 'arithmetic')).toEqual({ kind: 'negative', value: '-0.10' })
    expect(changed('10', '-100', '0.01', 'arithmetic')).toEqual(price('0.00'))
    expect(changed('99999999999999.9999', '1', '0.01', 'arithmetic')).toEqual({ kind: 'tooLarge' })
  })

  it('answers nothing for what is not a price or a percent, a fifth decimal included', () => {
    expect(priceUnits('1.23456')).toBeNull()
    expect(priceUnits('-1')).toBeNull()
    expect(priceUnits('100000000000000')).toBeNull()
    expect(changed('', '5', '0.01', 'arithmetic')).toBeNull()
    expect(changed('5', 'x', '0.01', 'arithmetic')).toBeNull()
  })
})
