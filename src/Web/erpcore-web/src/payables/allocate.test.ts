import { describe, expect, it } from 'vitest'
import { allocate } from './allocate'
import { account } from './testing'

const taken = (amount: string) => allocate(account().debts, amount).map(({ take, left }) => [take, left])

describe('which debts a payment closes', () => {
  it('closes them oldest first and takes a part of the next one', () => {
    expect(taken('800')).toEqual([
      ['500.00', '0.00'],
      ['300.00', '40.00'],
      [null, '300.00'],
    ])
  })

  it('closes all of them for the whole debt', () => {
    expect(taken('1140.00').map(([, left]) => left)).toEqual(['0.00', '0.00', '0.00'])
  })

  it('takes nothing for no sum and for a sum above the whole debt, which the server refuses', () => {
    for (const amount of ['0', '1140.01']) {
      expect(taken(amount).map(([take]) => take)).toEqual([null, null, null])
    }
  })
})
