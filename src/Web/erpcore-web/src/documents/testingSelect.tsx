/** Stands in for `ReferenceSelect` in document tests: the reference search has its own tests; here a choice is one click. */
export function ReferenceSelect({
  entity,
  ariaLabel,
  value,
  label,
  disabled,
  onChange,
  inputProps,
  opener,
}: {
  entity: string
  ariaLabel: string
  value: string
  label: string
  disabled?: boolean
  onChange: (id: string, label: string) => void
  inputProps?: { 'aria-invalid'?: boolean }
  opener?: { text: string }
}) {
  return (
    <button
      type="button"
      aria-label={opener?.text ?? ariaLabel}
      aria-invalid={inputProps?.['aria-invalid']}
      disabled={disabled}
      onClick={() => (entity === 'customer' ? onChange('c-1', 'Demo Müştəri MMC') : onChange('p-1', 'Süd 1 L'))}
    >
      {value ? label : '…'}
    </button>
  )
}
