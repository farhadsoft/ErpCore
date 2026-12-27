import { describe, expect, it } from 'vitest'
import { placeList } from './listPlacement'

const view = { top: 0, bottom: 720 }

describe('where the list of a reference field opens', () => {
  it('opens downward when it fits under the field', () => {
    expect(placeList({ top: 100, bottom: 130 }, view, 300)).toEqual({ up: false, room: 582 })
  })

  it('opens upward when it does not fit under the field and there is more room over it', () => {
    expect(placeList({ top: 570, bottom: 602 }, view, 308)).toEqual({ up: true, room: 562 })
  })

  it('stays below, cut to the room, when there is even less over the field', () => {
    expect(placeList({ top: 200, bottom: 232 }, view, 600)).toEqual({ up: false, room: 480 })
  })

  it('never gives a negative room to a field scrolled out of view', () => {
    expect(placeList({ top: 740, bottom: 772 }, { top: 0, bottom: 720 }, 100).room).toBeGreaterThanOrEqual(0)
  })
})
