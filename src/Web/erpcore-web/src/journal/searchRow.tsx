import { createContext, useContext, type ReactNode } from 'react'
import { createPortal } from 'react-dom'

/**
 * Set around a journal's filters when they are on the phone's filter screen (ERPCO-927): the search box does not go there
 * with the others but stands above the list, in `slot`.
 */
export const FilterScreen = createContext<{ slot: HTMLElement | null } | null>(null)

/** A search box of a journal's filters: where it is written, or on a phone in the row above the list. */
export function InSearchRow({ children }: { children: ReactNode }) {
  const screen = useContext(FilterScreen)
  if (!screen) return children
  // Nothing until the row is there, so the box is mounted once.
  return screen.slot && createPortal(children, screen.slot)
}
