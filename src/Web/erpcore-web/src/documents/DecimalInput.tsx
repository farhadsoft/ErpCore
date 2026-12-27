import { useLayoutEffect, useRef, useState } from 'react'
import { normalizeDecimal } from '../metadata/fields'

/**
 * A decimal field that reads in the company's number format while it is not being edited: the typed text stays the value, and
 * `show` only formats what is on screen (on a read-only form, always). Coming into the box selects all of it, so typing
 * replaces the old number; a second press puts the cursor inside it.
 */
export function DecimalInput({
  label,
  value,
  disabled,
  invalid,
  describedBy,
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
  show: (wire: string) => string
  onChange: (value: string) => void
}) {
  const [focused, setFocused] = useState(false)
  const wire = normalizeDecimal(value.trim())
  const input = useRef<HTMLInputElement>(null)
  // True from a press that enters the box until the finger or the button lifts.
  const entering = useRef(false)

  // The shown "10,00" has just become "10". That swap drops what Tab selected and leaves the cursor at the end, where 25
  // typed over 10 reads 1025.
  useLayoutEffect(() => {
    if (focused && input.current) selectAll(input.current)
  }, [focused])

  return (
    <input
      ref={input}
      type="text"
      inputMode="decimal"
      aria-label={label}
      aria-invalid={invalid || undefined}
      aria-describedby={describedBy}
      value={(focused && !disabled) || wire === '' ? value : show(wire)}
      disabled={disabled}
      onFocus={() => setFocused(true)}
      onBlur={() => setFocused(false)}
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
      onChange={(event) => onChange(event.target.value)}
    />
  )
}

// Not select(): Safari on a phone does not always obey it.
function selectAll(box: HTMLInputElement) {
  box.setSelectionRange(0, box.value.length)
}
