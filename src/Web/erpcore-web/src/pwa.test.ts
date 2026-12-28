import { renderHook } from '@testing-library/react'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import {
  currentNotice,
  isStale,
  notifyNavigation,
  reloadOnce,
  reportApiFailure,
  resetUpdateState,
  startUpdateWatcher,
} from './pwa'
import { resetUnsavedChanges, useUnsavedChanges } from './unsaved'

describe('isStale', () => {
  it('is false when either side does not name a build', () => {
    expect(isStale(undefined, 'abc')).toBe(false)
    expect(isStale('abc', undefined)).toBe(false)
    expect(isStale('', 'abc')).toBe(false)
    expect(isStale('abc', '')).toBe(false)
  })

  it('treats a dev build as unknown, so a development page never reloads in a loop', () => {
    expect(isStale('dev', '1.0.0+abc')).toBe(false)
    expect(isStale('1.0.0+abc', 'dev')).toBe(false)
    expect(isStale('dev', 'dev')).toBe(false)
  })

  it('is true only when both name a build and they differ', () => {
    expect(isStale('abc', 'abc')).toBe(false)
    expect(isStale('abc', 'def')).toBe(true)
  })
})

describe('reloadOnce', () => {
  it('reloads the first time a new server build is seen', () => {
    const seen = new Set<string>()
    const reload = vi.fn()
    expect(reloadOnce(seen, 'b2', reload)).toBe(true)
    expect(reload).toHaveBeenCalledTimes(1)
  })

  it('never reloads twice for the same build, so a stale server cannot start a reload loop', () => {
    const seen = new Set<string>()
    const reload = vi.fn()
    reloadOnce(seen, 'b2', reload)
    expect(reloadOnce(seen, 'b2', reload)).toBe(false)
    expect(reload).toHaveBeenCalledTimes(1)
  })

  it('ignores an unknown server build', () => {
    const reload = vi.fn()
    expect(reloadOnce(new Set<string>(), '', reload)).toBe(false)
    expect(reload).not.toHaveBeenCalled()
  })
})

describe('startUpdateWatcher', () => {
  beforeEach(() => {
    vi.useFakeTimers()
    sessionStorage.clear()
  })
  afterEach(() => {
    vi.useRealTimers()
    resetUpdateState()
    resetUnsavedChanges()
  })

  it('waits for the next navigation before reloading a clean page', async () => {
    const reload = vi.fn()
    const dispose = startUpdateWatcher({ buildId: 'b1', fetchBuild: async () => 'b2', reload })

    await vi.advanceTimersByTimeAsync(0)
    expect(reload).not.toHaveBeenCalled()
    expect(currentNotice()).toBeNull()

    notifyNavigation()
    expect(reload).toHaveBeenCalledTimes(1)

    // The same build is noticed again by the interval check; the second navigation must not reload it twice.
    await vi.advanceTimersByTimeAsync(0)
    notifyNavigation()
    expect(reload).toHaveBeenCalledTimes(1)
    dispose()
  })

  it('never reloads a page that holds unsaved work, and offers the reload instead', async () => {
    const reload = vi.fn()
    const dirty = renderHook(() => useUnsavedChanges(true))
    const dispose = startUpdateWatcher({ buildId: 'b1', fetchBuild: async () => 'b2', reload })

    await vi.advanceTimersByTimeAsync(0)
    expect(currentNotice()).toBe('available')

    notifyNavigation()
    expect(reload).not.toHaveBeenCalled()

    dispose()
    dirty.unmount()
  })

  it('holds the reload back when work is typed after the new build was noticed', async () => {
    const reload = vi.fn()
    const dispose = startUpdateWatcher({ buildId: 'b1', fetchBuild: async () => 'b2', reload })

    // Clean: the new build is armed and the page would reload at the next navigation.
    await vi.advanceTimersByTimeAsync(0)
    expect(currentNotice()).toBeNull()

    // The user starts typing before that navigation lands.
    const dirty = renderHook(() => useUnsavedChanges(true))
    notifyNavigation()

    expect(reload).not.toHaveBeenCalled()
    expect(currentNotice()).toBe('available')

    dispose()
    dirty.unmount()
  })

  it('reports a server whose build does not match after a failed request, without reloading a dirty page', async () => {
    const reload = vi.fn()
    const dirty = renderHook(() => useUnsavedChanges(true))
    const dispose = startUpdateWatcher({ buildId: 'b1', fetchBuild: async () => 'b2', reload })

    await vi.advanceTimersByTimeAsync(0)
    reportApiFailure(500)
    await vi.advanceTimersByTimeAsync(0)

    expect(currentNotice()).toBe('incompatible')
    notifyNavigation()
    expect(reload).not.toHaveBeenCalled()

    dispose()
    dirty.unmount()
  })

  it('still waits for a navigation when the failed request finds no build mismatch', async () => {
    const reload = vi.fn()
    const dispose = startUpdateWatcher({ buildId: 'b1', fetchBuild: async () => 'b1', reload })

    await vi.advanceTimersByTimeAsync(0)
    reportApiFailure(502)
    await vi.advanceTimersByTimeAsync(0)

    expect(currentNotice()).toBeNull()
    notifyNavigation()
    expect(reload).not.toHaveBeenCalled()
    dispose()
  })

  it('ignores a failed request that is not a server or client error', async () => {
    const compare = vi.fn(async () => 'b2')
    const dispose = startUpdateWatcher({ buildId: 'b1', fetchBuild: compare, reload: vi.fn() })

    await vi.advanceTimersByTimeAsync(0)
    compare.mockClear()
    reportApiFailure(204)
    await vi.advanceTimersByTimeAsync(0)

    expect(compare).not.toHaveBeenCalled()
    dispose()
  })

  it('does not reload when the server build matches the bundle', async () => {
    const reload = vi.fn()
    const dispose = startUpdateWatcher({ buildId: 'b1', fetchBuild: async () => 'b1', reload })

    await vi.advanceTimersByTimeAsync(0)
    notifyNavigation()
    expect(reload).not.toHaveBeenCalled()
    dispose()
  })

  it('checks again when the tab becomes visible and reloads only once for the same build', async () => {
    const reload = vi.fn()
    const builds = ['b1', 'b2', 'b2']
    const dispose = startUpdateWatcher({ buildId: 'b1', fetchBuild: async () => builds.shift(), reload })

    await vi.advanceTimersByTimeAsync(0)
    notifyNavigation()
    expect(reload).not.toHaveBeenCalled()

    document.dispatchEvent(new Event('visibilitychange'))
    await vi.advanceTimersByTimeAsync(0)
    notifyNavigation()
    expect(reload).toHaveBeenCalledTimes(1)

    document.dispatchEvent(new Event('visibilitychange'))
    await vi.advanceTimersByTimeAsync(0)
    notifyNavigation()
    expect(reload).toHaveBeenCalledTimes(1)
    dispose()
  })

  it('checks on the interval while the tab stays open', async () => {
    const reload = vi.fn()
    const builds = ['b1', 'b1', 'b3']
    const dispose = startUpdateWatcher({
      buildId: 'b1',
      fetchBuild: async () => builds.shift(),
      reload,
      checkIntervalMs: 1_000,
    })

    await vi.advanceTimersByTimeAsync(0)
    await vi.advanceTimersByTimeAsync(1_000)
    notifyNavigation()
    expect(reload).not.toHaveBeenCalled()

    await vi.advanceTimersByTimeAsync(1_000)
    notifyNavigation()
    expect(reload).toHaveBeenCalledTimes(1)
    dispose()
  })

  it('does not reload again for the same build when the reload lands on the old shell', async () => {
    const first = vi.fn()
    const dispose = startUpdateWatcher({ buildId: 'b1', fetchBuild: async () => 'b2', reload: first })

    await vi.advanceTimersByTimeAsync(0)
    notifyNavigation()
    expect(first).toHaveBeenCalledTimes(1)
    dispose()

    // The reloaded page is still served the previous bundle: a new page, the same build id, a fresh watcher. A page that only
    // remembered in memory would reload here, and again at every navigation.
    resetUpdateState()
    const second = vi.fn()
    const disposeAgain = startUpdateWatcher({ buildId: 'b1', fetchBuild: async () => 'b2', reload: second })
    await vi.advanceTimersByTimeAsync(0)
    notifyNavigation()

    expect(second).not.toHaveBeenCalled()
    disposeAgain()
  })
})

describe("the service worker's takeover (look through 0.1.12, point 16)", () => {
  /** A browser's worker container, with or without a worker already serving the page. */
  function browser(controller: object | null) {
    const container = Object.assign(new EventTarget(), { controller, register: async () => ({ update: async () => undefined }) })
    Object.defineProperty(navigator, 'serviceWorker', { value: container, configurable: true })
    return () => container.dispatchEvent(new Event('controllerchange'))
  }

  beforeEach(() => {
    vi.useFakeTimers()
    sessionStorage.clear()
    vi.stubEnv('PROD', true)
  })
  afterEach(() => {
    vi.useRealTimers()
    vi.unstubAllEnvs()
    Reflect.deleteProperty(navigator, 'serviceWorker')
    resetUpdateState()
  })

  async function watch(takeOver: () => void) {
    const reload = vi.fn()
    const dispose = startUpdateWatcher({ buildId: 'b1', fetchBuild: async () => 'b1', reload })
    await vi.advanceTimersByTimeAsync(0)
    takeOver()
    notifyNavigation()
    return { reload, dispose }
  }

  it('does not reload a first visit, whose first worker replaces nothing', async () => {
    const takeOver = browser(null)

    const { reload, dispose } = await watch(takeOver)
    expect(reload).not.toHaveBeenCalled()

    // The next worker to take over is an upgrade, in the same tab.
    takeOver()
    notifyNavigation()
    expect(reload).toHaveBeenCalledTimes(1)
    dispose()
  })

  it('reloads at the next navigation when a new worker takes over from an old one', async () => {
    const { reload, dispose } = await watch(browser({}))

    expect(reload).toHaveBeenCalledTimes(1)
    dispose()
  })
})
