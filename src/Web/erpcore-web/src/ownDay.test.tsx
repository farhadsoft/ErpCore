import { cleanup, renderHook } from '@testing-library/react'
import { afterEach, describe, expect, it, vi } from 'vitest'
import { useOwnDayOnly } from './today'

const session = vi.hoisted(() => ({ limited: false }))
vi.mock('./auth/AuthProvider', () => ({ useAuth: () => ({ user: { restrictLocations: session.limited } }) }))

afterEach(cleanup)

describe('the date box of a member limited to shops', () => {
  const bounds = (today: string) => renderHook(() => useOwnDayOnly(today)).result.current

  it('holds it to the company’s today', () => {
    session.limited = true
    expect(bounds('2026-12-25')).toEqual({ min: '2026-12-25', max: '2026-12-25' })
  })

  it('leaves the office’s box open, and everyone’s until the company’s date is known', () => {
    session.limited = false
    expect(bounds('2026-12-25')).toEqual({})
    session.limited = true
    expect(bounds('')).toEqual({})
  })
})
