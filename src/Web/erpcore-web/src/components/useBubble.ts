import { useEffect, useState, type CSSProperties, type RefObject } from 'react'

/** Where the bubble goes: under the control, or above one that sits at the foot of the screen. */
function placeBy(control: HTMLElement): CSSProperties {
  const box = control.getBoundingClientRect()
  const left = Math.max(8, Math.min(box.left, window.innerWidth - 248))
  return box.bottom + 64 > window.innerHeight
    ? { left, bottom: window.innerHeight - box.top + 6 }
    : { left, top: box.bottom + 6 }
}

/** A short text beside a control that was pressed, until Esc, a press outside or leaving the control. */
export function useBubble(control: RefObject<HTMLElement | null>) {
  const [bubble, setBubble] = useState<CSSProperties | null>(null)

  useEffect(() => {
    if (!bubble) return
    const close = () => setBubble(null)
    const press = (event: Event) => {
      if (!(event.target instanceof Node && control.current?.contains(event.target))) close()
    }
    // Before the form hears it: the first Esc closes the bubble, not the form.
    const escape = (event: KeyboardEvent) => {
      if (event.key !== 'Escape') return
      event.preventDefault()
      close()
    }
    document.addEventListener('pointerdown', press, true)
    // A shortcut key clicks another off button without a press: still one bubble at a time.
    document.addEventListener('click', press, true)
    window.addEventListener('keydown', escape, true)
    window.addEventListener('scroll', close, true)
    return () => {
      document.removeEventListener('pointerdown', press, true)
      document.removeEventListener('click', press, true)
      window.removeEventListener('keydown', escape, true)
      window.removeEventListener('scroll', close, true)
    }
  }, [bubble, control])

  return {
    bubble,
    show: () => control.current && setBubble(placeBy(control.current)),
    hide: () => setBubble(null),
  }
}
