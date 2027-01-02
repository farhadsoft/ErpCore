import { readFileSync } from 'node:fs'
import { cleanup, renderHook } from '@testing-library/react'
import { afterEach, describe, expect, it, vi } from 'vitest'
import { placeList, useListPlacement } from './listPlacement'

const view = { top: 0, bottom: 720 }

describe('where the list of a reference field opens', () => {
  it('opens downward when it fits under the field', () => {
    expect(placeList({ top: 100, bottom: 130 }, view, 300)).toEqual({ up: false, room: 582 })
  })

  it('opens upward when it does not fit under the field and there is more room over it', () => {
    expect(placeList({ top: 570, bottom: 602 }, view, 308)).toEqual({ up: true, room: 562 })
  })

  it('stays below, cut to the room, when there is even less over the field', () => {
    expect(placeList({ top: 200, bottom: 232 }, view, 600)).toEqual({ up: false, room: 480 })
  })

  it('never gives a negative room to a field scrolled out of view', () => {
    expect(placeList({ top: 740, bottom: 772 }, { top: 0, bottom: 720 }, 100).room).toBeGreaterThanOrEqual(0)
  })
})

describe('a list inside a pop-up window that scrolls (GH #1405)', () => {
  afterEach(() => {
    cleanup()
    vi.restoreAllMocks()
    document.body.replaceChildren()
  })

  /** An open list in a field of a scrolling window; the page's window is 768 high. */
  function open(windowEdges: { top: number; bottom: number }, fieldEdges: { top: number; bottom: number }) {
    const dialog = document.createElement('div')
    dialog.style.overflow = 'auto'
    const field = dialog.appendChild(document.createElement('div'))
    const list = field.appendChild(document.createElement('ul'))
    document.body.append(dialog)
    vi.spyOn(dialog, 'getBoundingClientRect').mockReturnValue(windowEdges as DOMRect)
    vi.spyOn(field, 'getBoundingClientRect').mockReturnValue(fieldEdges as DOMRect)
    vi.spyOn(list, 'offsetHeight', 'get').mockReturnValue(256)
    renderHook(() => useListPlacement({ current: list }, true))
    return { up: list.hasAttribute('data-up'), room: list.style.getPropertyValue('--list-room') }
  }

  it('opens upward only as far as the window it is in can show', () => {
    expect(open({ top: 400, bottom: 660 }, { top: 600, bottom: 630 })).toEqual({ up: true, room: '192px' })
  })

  it('does not open upward past the top of a short window, and keeps rows enough below, where it can scroll', () => {
    expect(open({ top: 580, bottom: 700 }, { top: 600, bottom: 630 })).toEqual({ up: false, room: '130px' })
  })
})

describe('a list on a phone, where the page’s foot is covered (ERPCO-1133)', () => {
  afterEach(() => {
    cleanup()
    vi.restoreAllMocks()
    vi.unstubAllGlobals()
    document.body.replaceChildren()
  })

  /** An open list in a field of the page, beside a document's pinned bar; the window is 768 high. */
  function open(fieldEdges: { top: number; bottom: number }, inDialog = false) {
    const bar = document.body.appendChild(document.createElement('span'))
    bar.className = 'document-primary'
    bar.style.position = 'fixed'
    const holder = document.body.appendChild(document.createElement('div'))
    if (inDialog) holder.setAttribute('role', 'dialog')
    const field = holder.appendChild(document.createElement('div'))
    const list = field.appendChild(document.createElement('ul'))
    vi.spyOn(bar, 'getBoundingClientRect').mockReturnValue({ top: 600, bottom: 648, height: 48 } as DOMRect)
    vi.spyOn(field, 'getBoundingClientRect').mockReturnValue(fieldEdges as DOMRect)
    vi.spyOn(list, 'offsetHeight', 'get').mockReturnValue(256)
    renderHook(() => useListPlacement({ current: list }, true))
    return { up: list.hasAttribute('data-up'), room: list.style.getPropertyValue('--list-room') }
  }

  const keyboard = (height: number, scale = 1) =>
    vi.stubGlobal('visualViewport', { height, scale, offsetTop: 0, addEventListener: vi.fn(), removeEventListener: vi.fn() })

  it('does not cover the pinned Save bar: it opens upward', () => {
    expect(open({ top: 400, bottom: 430 })).toEqual({ up: true, room: '392px' })
  })

  it('takes no notice of a bar that lies under the field’s own window', () => {
    expect(open({ top: 400, bottom: 430 }, true)).toEqual({ up: false, room: '330px' })
  })

  it('stays over the keyboard', () => {
    keyboard(400)
    expect(open({ top: 250, bottom: 280 }, true)).toEqual({ up: true, room: '242px' })
  })

  it('does not open above what the keyboard has moved out of sight', () => {
    const add = vi.fn()
    vi.stubGlobal('visualViewport', { height: 400, scale: 1, offsetTop: 200, addEventListener: add, removeEventListener: vi.fn() })
    expect(open({ top: 450, bottom: 480 }, true)).toEqual({ up: true, room: '242px' })
    // The keyboard moving what is seen places the list again.
    expect(add).toHaveBeenCalledWith('scroll', expect.any(Function))
  })

  it('takes a pinch zoom for no keyboard', () => {
    keyboard(400, 2)
    expect(open({ top: 250, bottom: 280 }, true)).toEqual({ up: false, room: '480px' })
  })
})

/* jsdom lays nothing out, so the rule that keeps the room and the drawn list the same size is read from the sheet (GH #1574). */
describe('the box of an open list', () => {
  const sheet = readFileSync(`${process.cwd()}/src/styles/components.css`, 'utf8')
  const rule = (selector: string) => sheet.split(`\n${selector} {`)[1].split('\n}')[0]

  it.each([".picker > [role='listbox']", '.picker-pop'])('counts its border and padding in the room: %s', (selector) => {
    expect(rule(selector)).toContain('var(--list-room')
    expect(rule(selector)).toContain('box-sizing: border-box;')
  })
})
