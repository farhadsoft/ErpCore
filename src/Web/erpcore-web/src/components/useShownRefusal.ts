import { useCallback, useLayoutEffect, useRef, useState } from 'react'

/**
 * A refusal drawn at the top of a form is read, not missed: on a phone the screen is down at the lines and the buttons when the
 * answer comes (GH #946). `hold` is the alert's `ref`. A new refusal is brought into view by itself; `show` does it for the list
 * of what is missing, at each press that asks for it, and never while the person is typing.
 */
export function useShownRefusal(refusal: unknown) {
  const alert = useRef<HTMLElement | null>(null)
  const [asked, setAsked] = useState(0)

  useLayoutEffect(() => {
    if (refusal) alert.current?.scrollIntoView?.({ block: 'nearest' })
  }, [refusal])
  useLayoutEffect(() => {
    if (asked > 0) alert.current?.scrollIntoView?.({ block: 'nearest' })
  }, [asked])

  const hold = useCallback((element: HTMLElement | null) => {
    alert.current = element
  }, [])
  const show = useCallback(() => setAsked((times) => times + 1), [])
  return [hold, show] as const
}
