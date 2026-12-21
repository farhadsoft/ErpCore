import { describe, expect, it } from 'vitest'
import { canPrev, current, first, next, prev } from './paging'

describe('keyset paging', () => {
  it('walks forward and back over the cursors it has seen', () => {
    const start = first()
    expect(current(start)).toBeNull()
    expect(canPrev(start)).toBe(false)

    const second = next(start, 'c1')
    expect(current(second)).toBe('c1')

    const third = next(second, 'c2')
    expect(current(third)).toBe('c2')

    expect(current(prev(third))).toBe('c1')
  })

  it('stays where it is when there is nothing more, or when it is the first page', () => {
    const start = first()
    expect(next(start, null)).toBe(start)
    expect(prev(start)).toBe(start)
  })
})
