import type { KeyboardEvent } from 'react'

/**
 * Arrow-key movement inside a row or column of buttons: the arrows, Home and End move focus between the container's buttons
 * (enabled or `aria-disabled`, so an off button with its reason stays reachable); Tab and Enter keep their native meaning.
 */
export function moveFocus(
  event: KeyboardEvent<HTMLElement>,
  orientation: 'horizontal' | 'vertical',
  // Which buttons take part; one hidden from screen readers is for the mouse only.
  selector = 'button:not([aria-hidden="true"])',
): void {
  const previous = orientation === 'horizontal' ? 'ArrowLeft' : 'ArrowUp'
  const next = orientation === 'horizontal' ? 'ArrowRight' : 'ArrowDown'
  if (event.key !== previous && event.key !== next && event.key !== 'Home' && event.key !== 'End') return

  const buttons = Array.from(event.currentTarget.querySelectorAll<HTMLButtonElement>(selector))
  const index = buttons.indexOf(document.activeElement as HTMLButtonElement)
  if (index < 0) return

  event.preventDefault()
  const last = buttons.length - 1
  const target =
    event.key === 'Home' ? 0 : event.key === 'End' ? last : event.key === next ? (index + 1) % buttons.length : (index - 1 + buttons.length) % buttons.length
  buttons[target]?.focus()
}

/** Up and Down between the rows of a table that are marked `data-row`; the rows between them are passed over. */
export function moveRow(event: KeyboardEvent<HTMLTableRowElement>): boolean {
  if (event.target !== event.currentTarget || (event.key !== 'ArrowUp' && event.key !== 'ArrowDown')) return false
  if (event.altKey || event.ctrlKey || event.metaKey) return false

  event.preventDefault()
  const rows = Array.from(event.currentTarget.parentElement!.querySelectorAll<HTMLTableRowElement>(':scope > tr[data-row]'))
  rows[rows.indexOf(event.currentTarget) + (event.key === 'ArrowDown' ? 1 : -1)]?.focus()
  return true
}
