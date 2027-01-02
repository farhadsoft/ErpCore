import { useCallback, useEffect, useRef, useState } from 'react'

/**
 * While a screen covers the app, the phone's Back button closes it instead of leaving the page (GH #895): the screen takes a history
 * entry of its own. Returns how the screen's own buttons close it, which takes the same road, so no entry is left behind.
 */
export function useBackCloses(onClose: () => void): () => void {
  const [token] = useState(() => `${Date.now()}-${Math.random()}`)
  const close = useRef(onClose)
  const leaving = useRef(false)

  useEffect(() => {
    close.current = onClose
  })

  useEffect(() => {
    // Once per screen: React runs an effect twice in development.
    if (window.history.state?.screen !== token) window.history.pushState({ screen: token }, '')
    // Back from a screen above this one lands on this screen's own entry: this one stays (ERPCO-1044).
    const popped = () => {
      if (window.history.state?.screen === token) return
      // The entry is gone: a save that answers after this must not step back once more.
      leaving.current = true
      close.current()
    }
    window.addEventListener('popstate', popped)
    return () => window.removeEventListener('popstate', popped)
  }, [token])

  return useCallback(() => {
    if (leaving.current) return
    leaving.current = true
    window.history.back()
  }, [])
}
