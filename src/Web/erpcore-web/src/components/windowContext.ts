import { createContext, useContext, useEffect, useRef } from 'react'

/**
 * The open window a component sits in (GH #477). Every open window stays mounted and only one is shown, so a screen has to know
 * whether it is that one. `key` is null outside the windows (the shell itself), and there everything counts as shown.
 */
export type WindowState = {
  key: string | null
  shown: boolean
  /** How many times the window was shown again; a list adds it to what it loads for, so it reads current rows. */
  visit: number
}

export const WindowContext = createContext<WindowState>({ key: null, shown: true, visit: 0 })

export const useWindowState = () => useContext(WindowContext)

/** Calls `again` each time the window is shown again, not when it first appears. */
export function useShownAgain(again: () => void): void {
  const { visit } = useWindowState()
  const seen = useRef(visit)
  const latest = useRef(again)
  useEffect(() => {
    latest.current = again
  })
  useEffect(() => {
    if (seen.current === visit) return
    seen.current = visit
    latest.current()
  }, [visit])
}
