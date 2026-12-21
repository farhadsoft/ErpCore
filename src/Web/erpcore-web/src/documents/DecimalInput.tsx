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
  show,
  onChange,
}: {
  label: string
  value: string
  disabled?: boolean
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
      value={(focused && !disabled) || wire === '' ? value : show(wire)}
      disabled={disabled}
      onFocus={() => setFocused(true)}
      onBlur={() => setFocused(false)}
      onChange={(event) => onChange(event.target.value)}
    />
  )
}
