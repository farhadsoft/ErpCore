import { useEffect, useId, useLayoutEffect, useRef, useState } from 'react'
import { useAmountMark } from '../components/amountMark'
import { useBubble } from '../components/useBubble'
import { normalizeDecimal } from '../metadata/fields'

/**
 * A decimal field that reads in the company's number format while it is not being edited: the typed text stays the value, and
 * `show` only formats what is on screen (on a read-only form, always). Coming into the box selects all of it, so typing
 * replaces the old number; a second press puts the cursor inside it. A value that arrives while the box is empty and in use, a price
 * list's for one, is selected the same way.
 *
 * A box of money (`money`) takes no "1.250" (see amountMark): the text stays as typed, never shown as 1,25. `true` says so
 * under the box and holds the window's form back; `aside` only says so, for a figure that is not saved; `listed` leaves the
 * words to a form that lists all its faults itself.
 */
export function DecimalInput({
  label,
  value,
  disabled,
  locked,
  invalid,
  describedBy,
  autoFocus,
  money,
  enterCloses,
  show,
  onChange,
}: {
  label: string
  value: string
  disabled?: boolean
  /** Why this member may only read the value; a press on the box says it. The box still takes the focus. */
  locked?: string
  /** The server refused this value. */
  invalid?: boolean
  /** The id of the text that says more about the field, its unit for one. */
  describedBy?: string
  /** A window opens in this box, its figure selected. */
  autoFocus?: boolean
  money?: true | 'aside' | 'listed'
  /** Nothing follows on a phone: its keyboard says "done", and Enter closes it (ERPCO-993). */
  enterCloses?: boolean
  show: (wire: string) => string
  onChange: (value: string) => void
}) {
  const [focused, setFocused] = useState(false)
  const wire = normalizeDecimal(value.trim())
  const input = useRef<HTMLInputElement>(null)
  const { bubble, show: say, hide } = useBubble(input)
  const amountMark = useAmountMark()
  const mark = money ? amountMark(value) : null
  const said = money === 'listed' ? null : mark
  const holds = money === true && mark !== null
  const markId = useId()
  // True from a press that enters the box until the finger or the button lifts.
  const entering = useRef(false)
  // What the box held at the last draw, and what the last key left in it.
  const before = useRef(value)
  const typed = useRef('')

  // The shown "10,00" has just become "10". That swap drops what Tab selected and leaves the cursor at the end, where 25
  // typed over 10 reads 1025.
  useLayoutEffect(() => {
    if (focused && !locked && input.current) selectAll(input.current)
  }, [focused, locked])

  useLayoutEffect(() => {
    const arrived = before.current === '' && typed.current === '' && value !== ''
    before.current = value
    if (arrived && input.current && document.activeElement === input.current) selectAll(input.current)
  }, [value])

  useEffect(() => {
    const form = input.current?.form
    if (!holds || !form) return
    // Before the form's own handler, which React runs from further up.
    const refuse = (event: Event) => {
      event.preventDefault()
      event.stopPropagation()
      form.querySelector<HTMLInputElement>('[data-amount-mark]')?.focus()
    }
    form.addEventListener('submit', refuse)
    return () => form.removeEventListener('submit', refuse)
  }, [holds])

  return (
    <>
      <input
        ref={input}
        autoFocus={autoFocus}
        type="text"
        inputMode="decimal"
        enterKeyHint={enterCloses ? 'done' : undefined}
        onKeyDown={
          enterCloses
            ? (event) => {
                if (event.key !== 'Enter' || event.ctrlKey || event.metaKey || event.altKey) return
                event.preventDefault()
                event.currentTarget.blur()
              }
            : undefined
        }
        aria-label={label}
        aria-invalid={invalid || said !== null || undefined}
        aria-describedby={[describedBy, said !== null && markId].filter(Boolean).join(' ') || undefined}
        data-amount-mark={holds || undefined}
        value={(focused && !disabled && !locked) || wire === '' || mark !== null ? value : show(wire)}
        disabled={disabled}
        readOnly={locked !== undefined}
        onClick={locked === undefined ? undefined : say}
        onFocus={() => {
          if (!focused) typed.current = ''
          setFocused(true)
        }}
        onBlur={(event) => {
          // Another window took the focus and the box keeps it: on coming back the typing goes on where it stopped.
          if (document.activeElement !== event.currentTarget) setFocused(false)
          hide()
        }}
        onMouseDown={(event) => {
          entering.current = !locked && document.activeElement !== event.currentTarget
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
      {said !== null && (
        <small id={markId} className="error" role="alert">
          {said}
        </small>
      )}
      {locked !== undefined && bubble && (
        <span role="status" className="off-bubble" style={bubble}>
          {locked}
        </span>
      )}
    </>
  )
}

// Not select(): Safari on a phone does not always obey it.
function selectAll(box: HTMLInputElement) {
  box.setSelectionRange(0, box.value.length)
}
