import { useLayoutEffect, useRef } from 'react'
import { useWindowState } from './windowContext'

/** Ctrl+S or ⌘S. `code` too: on a Cyrillic layout the key that says S types another letter. */
export function isSaveKey(event: KeyboardEvent): boolean {
  const letter = event.key.toLowerCase() === 's' || (event.code === 'KeyS' && !/^[a-z]$/i.test(event.key))
  return letter && (event.ctrlKey || event.metaKey) && !event.altKey && !event.shiftKey
}

/**
 * A shortcut of the shell, heard on the whole window. It stays quiet while a dialog is open, so a key never moves the screen
 * underneath a question. It is also quiet in a window that is not on screen (GH #477): a shortcut must never post a form nobody
 * sees. The handler answers true when it took the key; only then is the browser's own action cancelled.
 */
export function useShellKey(handle: (event: KeyboardEvent) => boolean): void {
  const { shown } = useWindowState()
  const latest = useRef({ handle, shown })
  // A layout effect: the window is hidden on screen and deaf in the same commit.
  useLayoutEffect(() => {
    latest.current = { handle, shown }
  })
  // Also a layout effect: a passive one runs after the screen is shown, and a key pressed in between was lost.
  useLayoutEffect(() => {
    function listen(event: KeyboardEvent) {
      if (!latest.current.shown || event.defaultPrevented) return
      const dialogs = document.querySelectorAll('[role="dialog"], [role="alertdialog"], dialog[open]')
      if (Array.from(dialogs).some((dialog) => !dialog.closest('.window-pane[hidden]'))) return
      // A key the dialog closed itself on has left the page with it, and still is not the screen's.
      if (event.target instanceof Element && event.target.closest('[role="dialog"], [role="alertdialog"]')) return
      if (latest.current.handle(event)) event.preventDefault()
    }

    window.addEventListener('keydown', listen)
    return () => window.removeEventListener('keydown', listen)
  }, [])
}
