import { useEffect } from 'react'

const FIT = 1
const DOUBLE_TAP = 2.5
const MOST = 4
/** Two taps this close in time (ms) and place (px) are a double tap. */
const TAP_TIME = 300
const TAP_PLACE = 30

/**
 * Double tap and pinch on a scrolling box. The browser's own zoom would enlarge the title and the buttons too, so the box only
 * scales what it holds: `--pdf-zoom` says how wide the pages are, and the scroll keeps the touched spot under the finger.
 */
export function useZoom(element: HTMLElement | null) {
  useEffect(() => {
    if (!element) return
    let zoom = FIT
    let tapped = { time: -Infinity, x: 0, y: 0 }
    let pinch: { apart: number; zoom: number } | null = null

    const zoomTo = (next: number, x: number, y: number) => {
      const to = Math.min(MOST, Math.max(FIT, next))
      const { left, top } = element.getBoundingClientRect()
      const [across, down] = [x - left, y - top]
      const [scrollLeft, scrollTop] = [element.scrollLeft, element.scrollTop]
      element.style.setProperty('--pdf-zoom', String(to))
      element.scrollLeft = ((scrollLeft + across) * to) / zoom - across
      element.scrollTop = ((scrollTop + down) * to) / zoom - down
      zoom = to
    }

    const tap = (event: PointerEvent) => {
      // The second finger of a pinch is not a tap.
      if (event.isPrimary === false) return
      const { timeStamp: time, clientX: x, clientY: y } = event
      if (time - tapped.time < TAP_TIME && Math.hypot(x - tapped.x, y - tapped.y) < TAP_PLACE) {
        tapped = { time: -Infinity, x: 0, y: 0 }
        zoomTo(zoom > FIT ? FIT : DOUBLE_TAP, x, y)
      } else {
        tapped = { time, x, y }
      }
    }

    const apart = ({ touches: [a, b] }: TouchEvent) => Math.hypot(a.clientX - b.clientX, a.clientY - b.clientY)
    const start = (event: TouchEvent) => {
      if (event.touches.length !== 2) return
      tapped = { time: -Infinity, x: 0, y: 0 }
      pinch = { apart: apart(event), zoom }
    }
    const move = (event: TouchEvent) => {
      if (!pinch || event.touches.length !== 2) return
      event.preventDefault()
      const [a, b] = event.touches
      zoomTo((pinch.zoom * apart(event)) / pinch.apart, (a.clientX + b.clientX) / 2, (a.clientY + b.clientY) / 2)
    }
    const end = (event: TouchEvent) => {
      if (event.touches.length < 2) pinch = null
    }

    element.addEventListener('pointerup', tap)
    element.addEventListener('touchstart', start)
    element.addEventListener('touchmove', move, { passive: false })
    element.addEventListener('touchend', end)
    element.addEventListener('touchcancel', end)
    return () => {
      element.removeEventListener('pointerup', tap)
      element.removeEventListener('touchstart', start)
      element.removeEventListener('touchmove', move)
      element.removeEventListener('touchend', end)
      element.removeEventListener('touchcancel', end)
    }
  }, [element])
}
