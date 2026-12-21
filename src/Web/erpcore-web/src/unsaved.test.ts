import { render, renderHook } from '@testing-library/react'
import { createElement, useState } from 'react'
import { afterEach, describe, expect, it, vi } from 'vitest'
import { hasUnsavedChanges, resetUnsavedChanges, useUnsavedChanges } from './unsaved'

describe('unsaved changes', () => {
  afterEach(() => {
    resetUnsavedChanges()
    vi.unstubAllGlobals()
  })

  it('is clear as soon as the screen shows the work as saved (GH #487)', async () => {
    function Surface() {
      const [changed, setChanged] = useState(true)
      useUnsavedChanges(changed)
      return createElement('button', { onClick: () => setTimeout(() => setChanged(false)) }, changed ? 'draft' : 'saved')
    }
    const button = render(createElement(Surface)).getByRole('button')
    // Read in a microtask right after the DOM changes, which is where a `findByText` can resume.
    const seen = new Promise<boolean>((resolve) => {
      const observer = new MutationObserver(() => {
        observer.disconnect()
        resolve(hasUnsavedChanges())
      })
      observer.observe(button, { characterData: true, childList: true, subtree: true })
    })

    // As in the app: the update comes outside `act`, which would flush the effects before anyone could look.
    vi.stubGlobal('IS_REACT_ACT_ENVIRONMENT', false)
    button.click()

    expect(await seen).toBe(false)
    expect(button.textContent).toBe('saved')
  })

  it('reports work in progress exactly while a surface is changed', () => {
    const { rerender } = renderHook(({ changed }) => useUnsavedChanges(changed), {
      initialProps: { changed: false },
    })
    expect(hasUnsavedChanges()).toBe(false)

    rerender({ changed: true })
    expect(hasUnsavedChanges()).toBe(true)

    rerender({ changed: false })
    expect(hasUnsavedChanges()).toBe(false)
  })

  it('keeps one surface registered while another goes clean', () => {
    const first = renderHook(({ changed }) => useUnsavedChanges(changed), { initialProps: { changed: true } })
    const second = renderHook(({ changed }) => useUnsavedChanges(changed), { initialProps: { changed: true } })
    expect(hasUnsavedChanges()).toBe(true)

    second.rerender({ changed: false })
    expect(hasUnsavedChanges()).toBe(true)

    first.unmount()
    expect(hasUnsavedChanges()).toBe(false)
  })

  it('forgets a surface that unmounts, which is what a successful save does', () => {
    const { unmount } = renderHook(() => useUnsavedChanges(true))
    expect(hasUnsavedChanges()).toBe(true)

    unmount()
    expect(hasUnsavedChanges()).toBe(false)
  })
})
