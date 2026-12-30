import { act, cleanup, fireEvent, render, screen, waitFor } from '@testing-library/react'
import { IntlProvider } from 'react-intl'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { WarehouseForm } from '../inventory/WarehouseForm'
import en from '../locales/en.json'
import { resetUnsavedChanges } from '../unsaved'
import { apiFetch } from './apiFetch'
import { AuthProvider } from './AuthProvider'
import { resetSessionHold } from './sessionHold'
import { SessionNotice } from './SessionNotice'

/*
 * Every tab shares the session cookie. A company switch or another sign-in in one tab must not move the form that is open
 * in another one: that page sends no write, keeps what was typed and says so.
 */

const ana = { userId: 'u-1', email: 'ana@example.az', tenantId: 't-a' }
const otherCompany = { ...ana, tenantId: 't-b' }
const otherUser = { userId: 'u-2', email: 'bob@example.az', tenantId: 't-a' }
const WAREHOUSES = '/api/inventory/warehouses'

const json = (status: number, body: unknown) =>
  new Response(JSON.stringify(body), { status, headers: { 'Content-Type': 'application/json' } })

/** Who the shared cookie signs in now; a test changes it as another tab would. */
let cookie: typeof ana
/** Every write, with the company it would have landed in. */
let written: { path: string; company: string }[]
let switchAnswer: number
let reload: ReturnType<typeof vi.fn>
let assign: ReturnType<typeof vi.fn>

const text = (key: keyof typeof en) => en[key].replaceAll('{email}', ana.email)
const dialog = () => screen.queryByRole('alertdialog')
const press = (name: string) => fireEvent.click(screen.getByRole('button', { name }))
const settle = () => act(() => new Promise<void>((resolve) => setTimeout(resolve, 30)))
const code = () => screen.getByRole<HTMLInputElement>('textbox', { name: en['journal.column.code'] })

/** The warehouse form of company A, half filled. */
async function openForm() {
  render(
    <IntlProvider locale="en" messages={en} defaultLocale="en">
      <AuthProvider>
        <WarehouseForm initial={null} onClose={() => {}} />
        <SessionNotice />
      </AuthProvider>
    </IntlProvider>,
  )
  fireEvent.change(await screen.findByRole('textbox', { name: en['journal.column.code'] }), { target: { value: 'W-9' } })
  fireEvent.change(screen.getByRole('textbox', { name: `${en['journal.column.name']} *` }), { target: { value: 'Anbar 9' } })
}

async function save() {
  press(en['record.save'])
  await settle()
}

beforeEach(() => {
  cookie = ana
  written = []
  switchAnswer = 204
  reload = vi.fn()
  assign = vi.fn()
  vi.stubGlobal('location', { ...window.location, assign, reload, pathname: '/', search: '' })
  vi.stubGlobal(
    'fetch',
    vi.fn(async (input: string, init?: RequestInit) => {
      if (input === '/bff/user') return json(200, cookie)
      if (input === '/bff/tenant') {
        if (switchAnswer !== 204) return json(switchAnswer, { title: 'No' })
        cookie = { ...cookie, tenantId: (JSON.parse(String(init?.body)) as { tenantId: string }).tenantId }
        return new Response(null, { status: 204 })
      }

      if (input === WAREHOUSES && (init?.method ?? 'GET') === 'GET') return json(200, [])
      if ((init?.method ?? 'GET') !== 'GET') written.push({ path: input, company: cookie.tenantId })
      return json(201, { id: 'w-9', code: 'W-9', name: 'Anbar 9', isActive: true })
    }),
  )
})

afterEach(() => {
  cleanup()
  resetUnsavedChanges()
  resetSessionHold()
  vi.unstubAllGlobals()
})

describe('a session that another tab moved (GH #434)', () => {
  it('saves as usual while the session is the one the page was loaded for', async () => {
    await openForm()

    await save()

    expect(written).toEqual([{ path: WAREHOUSES, company: 't-a' }])
    expect(dialog()).toBeNull()
  })

  it('writes nothing into the company another tab switched to, and keeps what was typed', async () => {
    await openForm()
    cookie = otherCompany

    await save()

    expect(written).toEqual([])
    expect(dialog()?.textContent).toContain(en['session.switched.text'])
    press(en['form.leave.no'])
    expect(code().value).toBe('W-9')
    expect(reload).not.toHaveBeenCalled()
    expect(assign).not.toHaveBeenCalled()

    // Asked again on the next try.
    await save()
    expect(written).toEqual([])
    expect(dialog()).not.toBeNull()
  })

  it('writes nothing as another user who signed in, and names who the page belongs to', async () => {
    await openForm()
    cookie = otherUser

    await save()

    expect(written).toEqual([])
    expect(dialog()?.textContent).toContain(text('session.user.text'))
    expect(screen.queryByRole('button', { name: en['session.switchBack'] })).toBeNull()
  })

  it('refuses a write from a page where nothing was typed too, without navigating', async () => {
    await openForm()
    resetUnsavedChanges()
    cookie = otherCompany

    await act(() => apiFetch('/api/x', { method: 'DELETE' }).then(undefined, () => undefined))

    expect(written).toEqual([])
    expect(assign).not.toHaveBeenCalled()
    expect(dialog()).not.toBeNull()
  })

  it('switches back to the page’s company and then saves there', async () => {
    await openForm()
    cookie = otherCompany
    await save()

    press(en['session.switchBack'])
    await waitFor(() => expect(dialog()).toBeNull())
    expect(cookie.tenantId).toBe('t-a')
    expect(code().value).toBe('W-9')
    await save()

    expect(written).toEqual([{ path: WAREHOUSES, company: 't-a' }])
  })

  it('keeps the question when switching back is refused', async () => {
    await openForm()
    cookie = otherCompany
    await save()
    switchAnswer = 502

    press(en['session.switchBack'])
    await settle()

    expect(dialog()?.textContent).toContain(en['shell.company.switchBackFailed'])
  })

  it('reloads only when the user asks', async () => {
    await openForm()
    cookie = otherCompany
    await save()
    expect(reload).not.toHaveBeenCalled()

    press(en['session.reload'])

    expect(reload).toHaveBeenCalledTimes(1)
  })

  const signals: [string, () => void][] = [
    ['the window gets the focus', () => void window.dispatchEvent(new Event('focus'))],
    ['the tab is shown again', () => void document.dispatchEvent(new Event('visibilitychange'))],
    [
      'another tab announces a change',
      () => {
        const otherTab = new BroadcastChannel('erpcore.session')
        otherTab.postMessage('changed')
        otherTab.close()
      },
    ],
  ]

  it.each(signals)('says so before any write when %s, and stops saying it once switched back', async (_, signal) => {
    await openForm()
    cookie = otherCompany

    act(signal)
    await waitFor(() => expect(dialog()?.textContent).toContain(en['session.switched.text']))

    cookie = ana
    act(signal)
    await waitFor(() => expect(dialog()).toBeNull())
    expect(written).toEqual([])
  })

  it('tells the other tabs when a page has loaded', async () => {
    const otherTab = new BroadcastChannel('erpcore.session')
    const heard = vi.fn()
    otherTab.onmessage = heard

    await openForm()

    await waitFor(() => expect(heard).toHaveBeenCalled())
    otherTab.close()
  })
})
