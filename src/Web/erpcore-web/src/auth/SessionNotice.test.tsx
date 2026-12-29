import { act, cleanup, fireEvent, render, renderHook, screen, waitFor } from '@testing-library/react'
import { useEffect } from 'react'
import { IntlProvider } from 'react-intl'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import en from '../locales/en.json'
import { resetUnsavedChanges, useUnsavedChanges } from '../unsaved'
import { apiFetch } from './apiFetch'
import { AuthProvider } from './AuthProvider'
import { resetSessionHold } from './sessionHold'
import { SessionNotice } from './SessionNotice'

const user = { userId: 'u-1', email: 'ana@example.az', tenantId: 't-a' }

const json = (status: number, body: unknown) =>
  new Response(JSON.stringify(body), { status, headers: { 'Content-Type': 'application/json' } })

let assign: ReturnType<typeof vi.fn>
let sent: string[]
/** What /bff/user and the API answer; a test changes them as the user signs in again. */
let session: () => Response
let api: () => Response

const save = () => act(() => apiFetch('/api/x', { method: 'POST' }).then(
  () => 'sent',
  () => 'refused',
))
const press = (name: string) => fireEvent.click(screen.getByRole('button', { name }))
const dialog = () => screen.queryByRole('alertdialog')

let signedIn = false

/** Its effect runs once the signed-in user is read, together with those of everything beside it. */
function SignedIn() {
  useEffect(() => {
    signedIn = true
  }, [])
  return null
}

/** Signed in as `user` through the real provider, which is who the page then belongs to; signed out right after. */
async function start(dirty: boolean) {
  session = () => json(200, user)
  if (dirty) renderHook(() => useUnsavedChanges(true))
  signedIn = false
  render(
    <IntlProvider locale="en" messages={en} defaultLocale="en">
      <AuthProvider>
        <SessionNotice />
        <SignedIn />
      </AuthProvider>
    </IntlProvider>,
  )
  // Nothing under the provider is rendered until the signed-in user is read.
  await waitFor(() => expect(signedIn).toBe(true))
  session = () => json(401, {})
}

beforeEach(() => {
  assign = vi.fn()
  sent = []
  api = () => json(401, {})
  vi.stubGlobal('location', { ...window.location, assign, pathname: '/', search: '' })
  vi.stubGlobal(
    'fetch',
    vi.fn(async (input: string) => {
      if (input === '/bff/user') return session()
      sent.push(input)
      return api()
    }),
  )
})

afterEach(() => {
  cleanup()
  resetUnsavedChanges()
  resetSessionHold()
  vi.unstubAllGlobals()
})

describe('a session that ends over unsaved work (GH #419)', () => {
  it('goes to the login at once when nothing was typed', async () => {
    await start(false)

    await save()

    expect(assign).toHaveBeenCalledTimes(1)
    expect(dialog()).toBeNull()
  })

  it('does not navigate until the user agrees', async () => {
    await start(true)

    await save()

    expect(assign).not.toHaveBeenCalled()
    expect(dialog()?.textContent).toContain(en['session.ended.text'])
    expect(screen.getByRole('link', { name: en['session.newTab'] }).getAttribute('target')).toBe('_blank')
    press(en['form.leave.no'])
    expect(dialog()).toBeNull()
    expect(assign).not.toHaveBeenCalled()

    await save()
    press(en['session.discard'])
    expect(assign).toHaveBeenCalledTimes(1)
  })

  it('sends again only for the same user in the same company', async () => {
    await start(true)
    await save()
    press(en['form.leave.no'])
    api = () => new Response(null, { status: 204 })

    // Still signed out: nothing is sent.
    expect(await save()).toBe('refused')
    expect(dialog()?.textContent).toContain(en['session.ended.text'])
    press(en['form.leave.no'])

    // Signed in again, into another company (a fresh sign-in picks the oldest one).
    session = () => json(200, { ...user, tenantId: 't-b' })
    expect(await save()).toBe('refused')
    expect(dialog()?.textContent).toContain(en['session.switched.text'])
    press(en['form.leave.no'])

    // Somebody else in the same company.
    session = () => json(200, { ...user, userId: 'u-2' })
    expect(await save()).toBe('refused')
    press(en['form.leave.no'])
    expect(sent).toHaveLength(0)

    session = () => json(200, user)
    expect(await save()).toBe('sent')
    expect(sent).toHaveLength(1)
    expect(dialog()).toBeNull()
    expect(assign).not.toHaveBeenCalled()
  })

  // The host checks the antiforgery token before authorization, so a save on an expired session is answered 400, not 401.
  it('treats a refused antiforgery token on save as a session to check', async () => {
    api = () => {
      session = () => json(401, {})
      return json(400, { code: 'bff.antiforgery' })
    }
    await start(true)
    session = () => json(200, user)

    expect(await save()).toBe('refused')

    expect(assign).not.toHaveBeenCalled()
    expect(dialog()?.textContent).toContain(en['session.ended.text'])
  })

  it('leaves a stale antiforgery token to the caller when the session is still this one', async () => {
    api = () => json(400, { code: 'bff.antiforgery' })
    await start(true)
    session = () => json(200, user)

    expect(await save()).toBe('sent')

    expect(dialog()).toBeNull()
  })

  it('keeps the page when the company membership is gone, without offering to save', async () => {
    api = () => json(403, { code: 'tenancy.membership_inactive', title: 'Company access denied' })
    await start(true)
    session = () => json(200, user)

    await save()

    expect(assign).not.toHaveBeenCalled()
    expect(dialog()?.textContent).toContain(en['session.company.text'])
    expect(screen.queryByRole('link')).toBeNull()
  })
})
