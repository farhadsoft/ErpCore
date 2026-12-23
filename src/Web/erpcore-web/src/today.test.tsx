import { cleanup, renderHook, waitFor, act } from '@testing-library/react'
import type { ReactNode } from 'react'
import { afterEach, describe, expect, it, vi } from 'vitest'
import { WindowContext } from './components/windowContext'
import { useCompanyDate } from './today'

/** The calendar answers in turn: a date, or a failure for `null`. */
function stubCalendar(...answers: (string | null)[]) {
  vi.stubGlobal(
    'fetch',
    vi.fn(async () => {
      const today = answers.shift()
      return today ? new Response(JSON.stringify({ today }), { status: 200 }) : new Response('{}', { status: 500 })
    }),
  )
}

/** The hook in a window that can be shown again. */
function inWindow(onAnswer?: (today: string) => void) {
  let visit = 0
  const wrapper = ({ children }: { children: ReactNode }) => (
    <WindowContext.Provider value={{ key: 'w', shown: true, visit }}>{children}</WindowContext.Provider>
  )
  const hook = renderHook(() => useCompanyDate(onAnswer), { wrapper })
  const showAgain = () => {
    visit += 1
    hook.rerender()
  }
  return { ...hook, showAgain }
}

describe('the company date', () => {
  afterEach(() => {
    cleanup()
    vi.unstubAllGlobals()
  })

  it('is read again when its window is shown, and a failed re-read keeps the last answer', async () => {
    stubCalendar('2026-01-31', '2026-02-01', null)
    const answered = vi.fn()
    const { result, showAgain } = inWindow(answered)
    await waitFor(() => expect(result.current.today).toBe('2026-01-31'))
    showAgain()
    await waitFor(() => expect(result.current.today).toBe('2026-02-01'))
    showAgain()
    await waitFor(() => expect(fetch).toHaveBeenCalledTimes(3))
    await act(async () => {})
    expect(result.current).toMatchObject({ today: '2026-02-01', error: null })
    expect(answered.mock.calls).toEqual([['2026-01-31'], ['2026-02-01']])
  })

  it('tells a failed first read from a waiting one, and reads again on retry', async () => {
    stubCalendar(null, '2026-02-01')
    const { result } = inWindow()
    expect(result.current.error).toBeNull()
    await waitFor(() => expect(result.current.error).toBeTruthy())
    act(() => result.current.retry())
    await waitFor(() => expect(result.current).toMatchObject({ today: '2026-02-01', error: null }))
  })
})
