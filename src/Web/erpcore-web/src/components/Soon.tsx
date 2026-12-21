import { useId, type ReactNode } from 'react'
import { useIntl } from 'react-intl'
import { message } from '../i18n/locale'

type SoonButtonProps = {
  className?: string
  children: ReactNode
  /** Why the control is not operable; defaults to "Tezliklə" (the control is not built yet). */
  reason?: string
  /** The key that will run it once it is operable (`aria-keyshortcuts`). */
  shortcut?: string
}

/**
 * A control the mockup shows that no existing API can serve yet (plan v3, "one rule for every control"): visible in its place,
 * `aria-disabled`, described by a hint, doing nothing on click and still reachable with the keyboard. It is never a dead
 * clickable control, and a control disabled because of the data passes its own `reason` instead of "Tezliklə".
 */
export function SoonButton({ className, children, reason, shortcut }: SoonButtonProps) {
  const intl = useIntl()
  const hintId = useId()
  const hint = reason ?? intl.formatMessage(message('nav.soon'))

  return (
    <>
      <button
        type="button"
        className={className}
        aria-disabled="true"
        aria-describedby={hintId}
        aria-keyshortcuts={shortcut}
        title={hint}
        onClick={(event) => event.preventDefault()}
      >
        {children}
      </button>
      <span id={hintId} hidden>
        {hint}
      </span>
    </>
  )
}
