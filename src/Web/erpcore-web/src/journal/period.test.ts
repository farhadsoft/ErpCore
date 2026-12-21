import { describe, expect, it } from 'vitest'
import { periodRange } from './period'

const today = new Date(2026, 11, 12) // 12 December 2026

describe('periodRange', () => {
  it('has no bounds for "all"', () => {
    expect(periodRange({ kind: 'all' }, today)).toEqual({ from: null, to: null })
  })

  it.each([
    ['thisMonth', '2026-12-01', '2026-12-31'],
    ['lastMonth', '2026-11-01', '2026-11-30'],
    ['thisQuarter', '2026-10-01', '2026-12-31'],
    ['thisYear', '2026-01-01', '2026-12-31'],
  ] as const)('%s runs from %s to %s', (preset, from, to) => {
    expect(periodRange({ kind: 'preset', preset }, today)).toEqual({ from, to })
  })

  it('counts last month across a year boundary and in a leap February', () => {
    expect(periodRange({ kind: 'preset', preset: 'lastMonth' }, new Date(2027, 0, 5))).toEqual({
      from: '2026-12-01',
      to: '2026-12-31',
    })
    expect(periodRange({ kind: 'preset', preset: 'lastMonth' }, new Date(2028, 2, 1))).toEqual({
      from: '2028-02-01',
      to: '2028-02-29',
    })
  })

  it('takes a typed interval as it is and leaves an empty side open', () => {
    expect(periodRange({ kind: 'range', from: '2026-12-01', to: '' }, today)).toEqual({ from: '2026-12-01', to: null })
  })
})
