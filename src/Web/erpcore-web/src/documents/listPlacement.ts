import { useLayoutEffect, type RefObject } from 'react'

/** Between the field and its list, and between the list and the edge of the window. */
const GAP = 8

/**
 * Which side of its field a list opens to and how tall it may be: under the field when it fits there, else on the side with
 * more room.
 */
export function placeList(
  field: { top: number; bottom: number },
  view: { top: number; bottom: number },
  height: number,
): { up: boolean; room: number } {
  const below = view.bottom - field.bottom - GAP
  const above = field.top - view.top - GAP
  const up = height > below && above > below
  return { up, room: Math.max(0, Math.floor(up ? above : below)) }
}

/** The part of the window a list can be seen in: the status bar at its foot covers what lies under it. */
function viewport(): { top: number; bottom: number } {
  const height = window.innerHeight
  const bar = document.querySelector('.status-bar')?.getBoundingClientRect()
  const stuck = bar && bar.height > 0 && bar.bottom >= height - 1
  return { top: 0, bottom: stuck ? bar.top : height }
}

/** Puts the list on its side and gives it the room there, keeping where its rows were scrolled to. */
function fit(list: HTMLElement) {
  const field = list.parentElement
  if (!field) return
  const rows = list.querySelector('[role="listbox"]') ?? list
  const scrolled = rows.scrollTop
  list.style.removeProperty('--list-room')
  const { up, room } = placeList(field.getBoundingClientRect(), viewport(), list.offsetHeight)
  list.toggleAttribute('data-up', up)
  list.style.setProperty('--list-room', `${room}px`)
  rows.scrollTop = scrolled
}

/** Keeps the open list under a field inside the window (ERPCO-739): it sets `data-up` and `--list-room` on the list. */
export function useListPlacement(list: RefObject<HTMLElement | null>, open: boolean) {
  // After every render: the rows, the stock column and an opened stock detail all change the height.
  useLayoutEffect(() => {
    if (!open) return
    const place = () => {
      if (list.current) fit(list.current)
    }
    // The list's own rows scrolling moves nothing.
    const moved = (event: Event) => {
      if (!(event.target instanceof Node && list.current?.contains(event.target))) place()
    }
    place()
    window.addEventListener('resize', place)
    window.addEventListener('scroll', moved, true)
    return () => {
      window.removeEventListener('resize', place)
      window.removeEventListener('scroll', moved, true)
    }
  })
}
