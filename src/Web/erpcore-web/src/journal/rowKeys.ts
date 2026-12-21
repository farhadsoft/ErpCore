import type { KeyboardEvent } from 'react'

/**
 * The keys of a focused journal row: Enter opens, Space selects, the up and down arrows move to the neighbouring row (whose focus
 * selects it). Keys pressed on a control inside the row stay that control's.
 */
export function onRowKey(event: KeyboardEvent<HTMLTableRowElement>, open: () => void, select: () => void) {
  if (event.target !== event.currentTarget || event.ctrlKey || event.metaKey || event.altKey) return
  if (event.key === 'Enter') open()
  else if (event.key === ' ') {
    event.preventDefault()
    select()
  } else if (event.key === 'ArrowUp' || event.key === 'ArrowDown') {
    event.preventDefault()
    const row = event.currentTarget
    const neighbour = event.key === 'ArrowUp' ? row.previousElementSibling : row.nextElementSibling
    if (neighbour instanceof HTMLElement) neighbour.focus()
  }
}
