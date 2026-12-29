import { useLayoutEffect, useRef, useState } from 'react'
import { normalizeDecimal } from '../metadata/fields'

/**
 * A decimal field that reads in the company's number format while it is not being edited: the typed text stays the value, and
 * `show` only formats what is on screen (on a read-only form, always). Coming into the box selects all of it, so typing
 * replaces the old number; a second press puts the cursor inside it. A value that arrives while the box is empty and in use, a price
 * list's for one, is selected the same way.
 */
export function DecimalInput({
  label,
  value,
  disabled,
  invalid,
  describedBy,
  autoFocus,
  show,
  onChange,
}: {
  label: string
  value: string
  disabled?: boolean
  /** The server refused this value. */
  invalid?: boolean
  /** The id of the text that says more about the field, its unit for one. */
  describedBy?: string
  /** A window opens in this box, its figure selected. */
  autoFocus?: boolean
  show: (wire: string) => string
  onChange: (value: string) => void
}) {
  const [focused, setFocused] = useState(false)
  const wire = normalizeDecimal(value.trim())
  const input = useRef<HTMLInputElement>(null)
  // True from a press that enters the box until the finger or the button lifts.
  const entering = useRef(false)
  // What the box held at the last draw, and what the last key left in it.
  const before = useRef(value)
  const typed = useRef('')

  // The shown "10,00" has just become "10". That swap drops what Tab selected and leaves the cursor at the end, where 25
  // typed over 10 reads 1025.
  useLayoutEffect(() => {
    if (focused && input.current) selectAll(input.current)
  }, [focused])

  useLayoutEffect(() => {
    const arrived = before.current === '' && typed.current === '' && value !== ''
    before.current = value
    if (arrived && input.current && document.activeElement === input.current) selectAll(input.current)
  }, [value])

  return (
    <input
      ref={input}
      autoFocus={autoFocus}
      type="text"
      inputMode="decimal"
      aria-label={label}
      aria-invalid={invalid || undefined}
      aria-describedby={describedBy}
      value={(focused && !disabled) || wire === '' ? value : show(wire)}
      disabled={disabled}
      onFocus={() => {
        if (!focused) typed.current = ''
        setFocused(true)
      }}
      onBlur={(event) => {
        // Another window took the focus and the box keeps it: on coming back the typing goes on where it stopped.
        if (document.activeElement !== event.currentTarget) setFocused(false)
      }}
      onMouseDown={(event) => {
        entering.current = document.activeElement !== event.currentTarget
      }}
      onMouseUp={(event) => {
        if (!entering.current) return
        entering.current = false
        // The press has put the cursor where it landed: undo that.
        event.preventDefault()
        selectAll(event.currentTarget)
      }}
      onChange={(event) => {
        typed.current = event.target.value
        onChange(event.target.value)
      }}
    />
  )
}

// Not select(): Safari on a phone does not always obey it.
function selectAll(box: HTMLInputElement) {
  box.setSelectionRange(0, box.value.length)
}
