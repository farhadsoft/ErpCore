import { cleanup, fireEvent, render, screen, waitFor } from '@testing-library/react'
import { afterEach, describe, expect, it, vi } from 'vitest'
import { pinnedBar } from './pinnedBar'

/* ERPCO-810: jsdom lays nothing out, so the heights and places are given to the elements. */

const published = () => document.documentElement.style.getPropertyValue('--pinned-bar')

/** A form with one field and a bar `height` tall whose top is at `top`. */
function form(height: number, top = 600) {
  vi.spyOn(HTMLElement.prototype, 'offsetHeight', 'get').mockReturnValue(height)
  vi.spyOn(Element.prototype, 'getBoundingClientRect').mockImplementation(function (this: Element) {
    return (this.matches('input') ? { bottom: 640 } : { top }) as unknown as DOMRect
  })
  return render(
    <section className="records">
      <input aria-label="quantity" />
      <span className="document-primary" ref={pinnedBar}>
        <input aria-label="in the bar" />
      </span>
    </section>,
  )
}

afterEach(() => {
  cleanup()
  vi.restoreAllMocks()
  vi.unstubAllGlobals()
})

describe('the bar pinned at the foot of a document', () => {
  it('publishes its height with the gaps around it, and takes it back when it is gone', () => {
    vi.stubGlobal(
      'ResizeObserver',
      class {
        constructor(private readonly changed: () => void) {}
        observe() {
          this.changed()
        }
        disconnect() {}
      },
    )
    const drawn = form(95)
    expect(published()).toBe('119px')

    drawn.unmount()
    expect(published()).toBe('')
  })

  it('scrolls a field that would stand under it until it is above', async () => {
    const scroll = vi.fn()
    vi.stubGlobal('scrollBy', scroll)
    form(95)

    fireEvent.focusIn(screen.getByLabelText('quantity'))
    screen.getByLabelText('quantity').focus()

    // The field ends at 640, the bar begins at 600, and 12px stay between them.
    await waitFor(() => expect(scroll).toHaveBeenCalledWith(0, 52))
  })

  it('scrolls when the keyboard opens, but not when the person pinch-zooms', async () => {
    const scroll = vi.fn()
    vi.stubGlobal('scrollBy', scroll)
    const view = Object.assign(new EventTarget(), { offsetTop: 0, height: 800, scale: 2 })
    vi.stubGlobal('visualViewport', view)
    form(95)
    screen.getByLabelText('quantity').focus()
    await new Promise((resolve) => requestAnimationFrame(resolve))
    scroll.mockClear()

    view.dispatchEvent(new Event('resize'))
    await new Promise((resolve) => requestAnimationFrame(resolve))
    expect(scroll).not.toHaveBeenCalled()

    view.scale = 1
    view.dispatchEvent(new Event('resize'))
    await waitFor(() => expect(scroll).toHaveBeenCalledWith(0, 52))
  })

  it('leaves the page alone for its own fields, and where it is not drawn as a bar', async () => {
    const scroll = vi.fn()
    vi.stubGlobal('scrollBy', scroll)
    form(95)
    screen.getByLabelText('in the bar').focus()
    await new Promise((resolve) => requestAnimationFrame(resolve))
    cleanup()
    form(0)
    screen.getByLabelText('quantity').focus()

    await new Promise((resolve) => requestAnimationFrame(resolve))
    expect(scroll).not.toHaveBeenCalled()
  })
})
