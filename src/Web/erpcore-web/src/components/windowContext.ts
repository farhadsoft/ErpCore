import { createContext, useContext } from 'react'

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
