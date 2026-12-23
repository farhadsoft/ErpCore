import { useEffect, useId, useRef, useState, type CSSProperties, type ReactNode } from 'react'

type SoonButtonProps = {
  className?: string
  children: ReactNode
  /** Why the control is not operable right now. */
  reason: string
  /** The key that will run it once it is operable (`aria-keyshortcuts`). */
  shortcut?: string
  /** A key that asks a form why, while the button names no key of its own (Ctrl+Enter, Ctrl+S). */
  offKey?: string
  /** The accessible name of a button that shows an icon only. */
  label?: string
}

/** Where the bubble goes: under the button, or above one that sits at the foot of the screen. */
function placeBy(button: HTMLElement): CSSProperties {
  const box = button.getBoundingClientRect()
  const left = Math.max(8, Math.min(box.left, window.innerWidth - 248))
  return box.bottom + 64 > window.innerHeight
    ? { left, bottom: window.innerHeight - box.top + 6 }
    : { left, top: box.bottom + 6 }
}

/**
 * A control that is off because of the state of what is on screen (nothing selected, not saved yet): `aria-disabled`, described
 * by its reason and still reachable with the keyboard. Pressing it only shows the reason in a bubble beside it (GH #820), until
 * Esc, a press outside or leaving the button. A control with no screen or action behind it is not drawn at all (GH #883).
 */
export function SoonButton({ className, children, reason, shortcut, offKey, label }: SoonButtonProps) {
  const hintId = useId()
  const button = useRef<HTMLButtonElement>(null)
  const [bubble, setBubble] = useState<CSSProperties | null>(null)

  useEffect(() => {
    if (!bubble) return
    const close = () => setBubble(null)
    const press = (event: Event) => {
      if (!(event.target instanceof Node && button.current?.contains(event.target))) close()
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
  }, [bubble])

  return (
    <>
      <button
        ref={button}
        type="button"
        className={className}
        aria-disabled="true"
        aria-label={label}
        aria-describedby={hintId}
        aria-keyshortcuts={shortcut}
        data-off-reason={reason}
        data-off-key={offKey}
        title={reason}
        onClick={(event) => {
          event.preventDefault()
          setBubble(placeBy(event.currentTarget))
        }}
        onBlur={() => setBubble(null)}
        // A finger "leaves" as soon as it is lifted, so only a mouse does.
        onPointerLeave={(event) => event.pointerType === 'mouse' && setBubble(null)}
      >
        {children}
      </button>
      <span id={hintId} hidden>
        {reason}
      </span>
      {bubble && (
        <span role="status" className="off-bubble" style={bubble}>
          {reason}
        </span>
      )}
    </>
  )
}
