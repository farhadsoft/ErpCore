import { describe, expect, it } from 'vitest'
import { amountWire } from './amountMark'

describe('the amount a money box sends (decision 217)', () => {
  it.each(['1.250', '1,250', ' 12.500 ', '+999,000', '-1.250', '1,005'])('is empty for %s: a thousand or a fraction', (typed) => {
    expect(amountWire(typed)).toBe('')
  })

  it.each([
    ['1250', '1250'],
    ['1250,40', '1250.40'],
    ['1,25', '1.25'],
    ['0,250', '0.250'],
    ['1250.000', '1250.000'],
    ['1.2500', '1.2500'],
    ['', ''],
  ])('reads %s as %s', (typed, wire) => {
    expect(amountWire(typed)).toBe(wire)
  })
})
