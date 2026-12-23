import { vi } from 'vitest'

/** jsdom scrolls nothing: this records which elements are asked to come into view, until `restore`. */
export function watchScrolling() {
  const scrolled = vi.fn<(element: Element) => void>()
  Element.prototype.scrollIntoView = function (this: Element) {
    scrolled(this)
  }
  return {
    scrolled,
    restore: () => {
      delete (Element.prototype as Partial<Element>).scrollIntoView
    },
  }
}
