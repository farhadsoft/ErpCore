/*
 * The bar pinned at the foot of a document on a phone (ERPCO-810). Its real height is published as `--pinned-bar`, which the
 * stylesheet uses for the page's bottom scroll padding and room under the last line; it grows with large text. A field in
 * work is kept above the bar, and above the keyboard where that is higher.
 */

/** Between the bar and what stands above it; the bar itself stands as far from the foot of the screen. */
const GAP = 12

/** Every bar that is drawn. A window that is not on screen measures nothing, so only the one shown counts. */
const heights = new Map<HTMLElement, number>()

function publish() {
  const tallest = Math.max(0, ...heights.values())
  const root = document.documentElement.style
  if (tallest > 0) root.setProperty('--pinned-bar', `${tallest + 2 * GAP}px`)
  else root.removeProperty('--pinned-bar')
}

/** Scrolls the page until the field stands above the bar. Its label is over it, so it comes along. */
function keepAbove(field: Element, bar: HTMLElement) {
  // Not pinned here: a wide screen, or a document that cannot be posted.
  if (bar.offsetHeight === 0) return
  const view = window.visualViewport
  const foot = view ? view.offsetTop + view.height : window.innerHeight
  const over = field.getBoundingClientRect().bottom - (Math.min(bar.getBoundingClientRect().top, foot) - GAP)
  if (over > 0) window.scrollBy(0, over)
}

/** The ref of a form's `.document-primary`. */
export function pinnedBar(bar: HTMLElement | null) {
  if (!bar) return
  const form = bar.closest<HTMLElement>('.records')
  const measure = () => {
    heights.set(bar, bar.offsetHeight)
    publish()
  }
  const sizes = typeof ResizeObserver === 'function' ? new ResizeObserver(measure) : null
  sizes?.observe(bar)
  const inWork = () => {
    const field = document.activeElement
    if (field?.matches('input, select, textarea') && form?.contains(field) && !bar.contains(field)) keepAbove(field, bar)
  }
  // After the browser's own scroll to the field, and again when the keyboard has opened.
  const later = () => void requestAnimationFrame(inWork)
  // A pinch zoom resizes the visual viewport too, and must not move the page under the fingers.
  const resized = () => {
    if ((window.visualViewport?.scale ?? 1) <= 1.01) later()
  }
  form?.addEventListener('focusin', later)
  window.visualViewport?.addEventListener('resize', resized)
  return () => {
    sizes?.disconnect()
    heights.delete(bar)
    publish()
    form?.removeEventListener('focusin', later)
    window.visualViewport?.removeEventListener('resize', resized)
  }
}
