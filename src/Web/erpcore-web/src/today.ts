import { useEffect, useRef, useState } from 'react'
import { useAuth } from './auth/AuthProvider'
import { isLimited } from './auth/session'
import { useWindowState } from './components/windowContext'
import { getJson } from './journal/api'
import { periodRange, type PeriodChoice, type PeriodRange } from './journal/period'

/**
 * The company's date today, as the server answers it (GH #53); never the device's or UTC's. It is read when the screen opens and
 * again each time its window is shown, so a window left open over midnight or a change of time zone catches up. `today` is `''`
 * until the first answer. A later read that fails keeps the last answer; only a screen that never had one gets an `error`.
 * `onAnswer` gets every answer, and `''` for a failed first read: it must not replace what the member typed.
 */
export function useCompanyDate(onAnswer?: (today: string) => void, enabled = true) {
  const [today, setToday] = useState('')
  const [error, setError] = useState<unknown>(null)
  const [attempt, setAttempt] = useState(0)
  const answered = useRef(false)
  const { visit } = useWindowState()

  useEffect(() => {
    if (!enabled) return
    const abort = new AbortController()
    const failed = (cause: unknown) => {
      if (abort.signal.aborted || answered.current) return
      setError(cause)
      onAnswer?.('')
    }
    getJson<{ today: string }>('/api/identity/company/calendar', abort.signal).then((calendar) => {
      // An answer with no date in it is no answer.
      if (typeof calendar.today !== 'string' || !calendar.today) return failed(new Error('The calendar answer has no date.'))
      if (abort.signal.aborted) return
      answered.current = true
      setError(null)
      setToday(calendar.today)
      onAnswer?.(calendar.today)
    }, failed)
    return () => abort.abort()
    // `onAnswer` is rebuilt on every render.
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [enabled, visit, attempt])

  const retry = () => {
    setError(null)
    setAttempt((previous) => previous + 1)
  }
  return { today, error, retry }
}

/** `useCompanyDate` for a screen that only needs the date. */
export function useCompanyToday(onAnswer?: (today: string) => void, enabled = true): string {
  return useCompanyDate(onAnswer, enabled).today
}

/**
 * A member limited to some warehouses writes on the company's today only (decisions 94 and 149): the bounds for a document's date
 * box. Empty for the office. The server refuses another date whatever the box allows.
 */
export function useOwnDayOnly(today: string): { min?: string; max?: string } {
  return isLimited(useAuth().user) && today ? { min: today, max: today } : {}
}

/** The bounds of a journal's period, its presets counted from the company's today. */
export function usePeriodRange(choice: PeriodChoice): PeriodRange {
  return periodRange(choice, useCompanyToday())
}
