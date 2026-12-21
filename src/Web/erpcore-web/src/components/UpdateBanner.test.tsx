import { cleanup, render, renderHook, screen, waitFor } from '@testing-library/react'
import { IntlProvider } from 'react-intl'
import { afterEach, describe, expect, it, vi } from 'vitest'
import az from '../locales/az.json'
import en from '../locales/en.json'
import { reportApiFailure, resetUpdateState, startUpdateWatcher } from '../pwa'
import { resetUnsavedChanges, useUnsavedChanges } from '../unsaved'
import { UpdateBanner } from './UpdateBanner'

function renderBanner(locale: 'en' | 'az' = 'en') {
  render(
    <IntlProvider locale={locale} messages={locale === 'az' ? az : en} defaultLocale="en">
      <UpdateBanner />
    </IntlProvider>,
  )
}

describe('UpdateBanner', () => {
  afterEach(() => {
    cleanup()
    resetUpdateState()
    resetUnsavedChanges()
  })

  it('renders nothing while the page matches the server', () => {
    renderBanner()
    expect(screen.queryByRole('status')).toBeNull()
  })

  it('offers the reload when a new build arrives while the user is editing', async () => {
    const dirty = renderHook(() => useUnsavedChanges(true))
    const dispose = startUpdateWatcher({ buildId: 'b1', fetchBuild: async () => 'b2', reload: vi.fn() })

    renderBanner()
    await waitFor(() => expect(screen.getByRole('status').textContent).toContain(en['update.available']))

    expect(screen.getByRole('button', { name: en['update.reload'] })).toBeTruthy()

    dispose()
    dirty.unmount()
  })

  it('says the page is out of date when a request failed against another build', async () => {
    const dirty = renderHook(() => useUnsavedChanges(true))
    const dispose = startUpdateWatcher({ buildId: 'b1', fetchBuild: async () => 'b2', reload: vi.fn() })

    renderBanner()
    reportApiFailure(503)

    await waitFor(() => expect(screen.getByRole('status').textContent).toContain(en['update.incompatible']))

    dispose()
    dirty.unmount()
  })

  it('renders the Azerbaijani catalog under the az locale', async () => {
    const dirty = renderHook(() => useUnsavedChanges(true))
    const dispose = startUpdateWatcher({ buildId: 'b1', fetchBuild: async () => 'b2', reload: vi.fn() })

    renderBanner('az')
    await waitFor(() => expect(screen.getByRole('button', { name: az['update.reload'] })).toBeTruthy())

    dispose()
    dirty.unmount()
  })
})
