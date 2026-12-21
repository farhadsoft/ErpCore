import { cleanup, fireEvent, render, screen, within } from '@testing-library/react'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import App from './App'
import { json } from './documents/testing'
import { LocaleProvider } from './i18n/LocaleProvider'
import az from './locales/az.json'
import en from './locales/en.json'
import { membersApi } from './members/testing'
import { resetUnsavedChanges } from './unsaved'

// This file renders the whole shell, which takes 0.3 to 1.7 s a test alone and several times that on a machine busy with other work;
// the default 5 s limit then cut off tests that were only slow, not stuck. Only the files that do this say so.
vi.setConfig({ testTimeout: 15_000 })

/*
 * From the menu to resend, revoke and the pending-invitation refusal. The shell and the screen are the real ones; only the
 * API is stubbed.
 */

vi.mock('./auth/AuthProvider', () => ({
  AuthProvider: ({ children }: { children: React.ReactNode }) => <>{children}</>,
  useAuth: () => ({ user: { userId: 'u-1', email: 'admin@demo.example.com', tenantId: 't-a', permissions: ['*'] } }),
}))
vi.mock('./auth/TenantSwitcher', () => ({ TenantSwitcher: () => null }))
vi.mock('./documents/SalesDocuments', () => ({ SalesDocuments: () => <p>page:documents</p> }))
vi.mock('./pages/StudioPage', () => ({ StudioPage: () => <p>page:studio</p> }))

describe('Users and roles through the shell (GH #139)', () => {
  beforeEach(() => {
    resetUnsavedChanges()
    vi.stubGlobal('matchMedia', () => ({
      matches: false,
      addEventListener: vi.fn(),
      removeEventListener: vi.fn(),
      addListener: vi.fn(),
      removeListener: vi.fn(),
    }))
  })
  afterEach(() => {
    cleanup()
    vi.unstubAllGlobals()
  })

  it('opens from Tənzimləmələr and runs resend, the pending refusal and revoke', async () => {
    const api = membersApi({ invite: () => json(409, { title: 'x', code: 'identity.invitation_pending' }) })
    render(
      <LocaleProvider initialLocale="az" initialMessages={{ ...en, ...az }}>
        <App />
      </LocaleProvider>,
    )
    fireEvent.click(screen.getByRole('button', { name: 'Tənzimləmələr' }))
    fireEvent.click(screen.getByRole('button', { name: 'İstifadəçilər və rollar' }))

    fireEvent.click(await screen.findByRole('button', { name: 'pending@example.az üçün dəvəti yenidən göndər' }))
    expect(await screen.findByText('pending@example.az üçün dəvət yenidən göndərildi.')).toBeTruthy()

    fireEvent.change(screen.getByLabelText('E-poçt ünvanı'), { target: { value: 'expired@example.az' } })
    fireEvent.click(screen.getByRole('button', { name: 'Dəvət et' }))
    const alert = await screen.findByRole('alert')
    expect(within(alert).getByRole('button', { name: 'expired@example.az üçün dəvəti yenidən göndər' })).toBeTruthy()

    // Another screen opens without a question, and the half-filled invitation is there on the way back (GH #477).
    fireEvent.click(screen.getByRole('button', { name: 'Audit jurnalı' }))
    expect(screen.queryByRole('alertdialog')).toBeNull()
    fireEvent.click(screen.getByRole('button', { name: 'İstifadəçilər və rollar' }))
    expect((screen.getByLabelText('E-poçt ünvanı') as HTMLInputElement).value).toBe('expired@example.az')

    fireEvent.click(screen.getByRole('button', { name: 'pending@example.az üçün dəvəti ləğv et' }))
    fireEvent.click(within(await screen.findByRole('alertdialog')).getByRole('button', { name: 'Ləğv et' }))
    expect(await screen.findByText('pending@example.az üçün dəvət ləğv edildi.')).toBeTruthy()

    expect(api.posts().map((call) => call.path)).toEqual([
      '/api/identity/members/m-pending/invitation/resend',
      '/api/identity/members/invitations',
      '/api/identity/members/m-pending/invitation/revoke',
    ])
  })
})
