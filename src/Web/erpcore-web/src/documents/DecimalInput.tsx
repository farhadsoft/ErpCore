import { useState } from 'react'
import { normalizeDecimal } from '../metadata/fields'

/**
 * A decimal field that reads in the company's number format while it is not being edited: the typed text stays the value, and
 * `show` only formats what is on screen (on a read-only form, always).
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
  return (
    <input
      type="text"
      inputMode="decimal"
      aria-label={label}
      aria-invalid={invalid || undefined}
      aria-describedby={describedBy}
      value={(focused && !disabled) || wire === '' ? value : show(wire)}
      disabled={disabled}
      onFocus={() => setFocused(true)}
      onBlur={() => setFocused(false)}
      onChange={(event) => onChange(event.target.value)}
    />
  )
}
