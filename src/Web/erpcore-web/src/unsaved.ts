import { useLayoutEffect, useMemo, useState, useSyncExternalStore } from 'react'
import { useWindowState } from './components/windowContext'

/**
 * The editing surfaces that hold work a page reload would discard.
 *
 * Many surfaces can be mounted at once: every open window stays mounted (GH #477). A surface registers itself, with the window
 * it sits in, while `changed` is true and drops out on unmount, so nothing has to remember to reset it.
 */
const dirty = new Map<symbol, string | null>()
const listeners = new Set<() => void>()
const changedSet = () => listeners.forEach((listener) => listener())

/**
 * Without a window: unsaved work anywhere, hidden windows included, which is what leaving the app or the company asks about.
 * With one: only what that window holds.
 */
export function hasUnsavedChanges(window?: string | null): boolean {
  if (window === undefined || window === null) return dirty.size > 0
  return [...dirty.values()].includes(window)
}

/** For a view that must follow `hasUnsavedChanges`, such as a question about work that may since have been saved. */
export function subscribeUnsavedChanges(listener: () => void): () => void {
  listeners.add(listener)
  return () => void listeners.delete(listener)
}

/** The windows that hold unsaved work, for what marks them; the same set until that changes. */
export function useDirtyWindows(): ReadonlySet<string> {
  // A store's snapshot must be equal from one read to the next, so it is read as text. A window key has no line break.
  const keys = useSyncExternalStore(subscribeUnsavedChanges, () => [...new Set(dirty.values())].sort().join('\n'))
  return useMemo(() => new Set(keys.split('\n')), [keys])
}

/**
 * Tells the update watcher that this surface holds unsaved work. Pass the surface's own dirty flag; it stays registered while the
 * flag is true and for as long as the component stays mounted with it set.
 *
 * Layout effects, so the set changes in the same commit as the screen: a passive effect runs later, and until then a view that
 * already says "saved" still counted as unsaved work.
 */
export function useUnsavedChanges(changed: boolean): void {
  const [token] = useState(() => Symbol('unsaved'))
  const { key } = useWindowState()

  useLayoutEffect(() => {
    if (changed) dirty.set(token, key)
    else dirty.delete(token)
    changedSet()
  }, [changed, token, key])

  useLayoutEffect(
    () => () => {
      dirty.delete(token)
      changedSet()
    },
    [token],
  )
}

/** "Does the window I am in hold unsaved work?", for the questions a screen asks before it replaces its own form. */
export function useWindowUnsaved(): () => boolean {
  const { key } = useWindowState()
  return () => hasUnsavedChanges(key)
}

/** Tests only: the set outlives a test file in the module registry. */
export function resetUnsavedChanges(): void {
  dirty.clear()
}
