import { useEffect, useRef, useState, type RefObject } from 'react'

/**
 * Puts the cursor in a row's field once the form is free to take it. The row carries `data-line`, the field `data-field`.
 * An object is kept, so that the same field is gone to again.
 */
export function useGoToField(form: RefObject<HTMLElement | null>, busy: boolean) {
  const [goTo, setGoTo] = useState<{ line: number | string; field: string } | null>(null)
  // Each request is acted on once: the form's next save must not pull the cursor back.
  const done = useRef<object>(null)
  useEffect(() => {
    if (busy || !goTo || done.current === goTo) return
    done.current = goTo
    const field = form.current?.querySelector<HTMLElement>(`[data-line="${goTo.line}"] [data-field="${goTo.field}"]`)
    const box = field?.querySelector<HTMLElement>('input, button')
    box?.focus()
    box?.scrollIntoView?.({ block: 'center', inline: 'nearest' })
  }, [goTo, busy, form])
  return (line: number | string, field: string) => setGoTo({ line, field })
}
