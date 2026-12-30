import { useId, useRef, type ReactNode } from 'react'
import { useBubble } from './useBubble'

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

/**
 * A control that is off because of the state of what is on screen (nothing selected, not saved yet): `aria-disabled`, described
 * by its reason and still reachable with the keyboard. Pressing it only shows the reason in a bubble beside it (GH #820), until
 * Esc, a press outside or leaving the button. A control with no screen or action behind it is not drawn at all (GH #883).
 */
export function SoonButton({ className, children, reason, shortcut, offKey, label }: SoonButtonProps) {
  const hintId = useId()
  const button = useRef<HTMLButtonElement>(null)
  const { bubble, show, hide } = useBubble(button)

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
          show()
        }}
        onBlur={hide}
        // A finger "leaves" as soon as it is lifted, so only a mouse does.
        onPointerLeave={(event) => event.pointerType === 'mouse' && hide()}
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
