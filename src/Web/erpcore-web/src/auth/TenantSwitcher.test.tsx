import { act, cleanup, fireEvent, render, renderHook, screen, waitFor } from '@testing-library/react'
import axe from 'axe-core'
import { IntlProvider } from 'react-intl'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import en from '../locales/en.json'
import { PhoneMenu } from '../components/PhoneMenu'
import { resetUnsavedChanges, useUnsavedChanges } from '../unsaved'
import { TenantSwitcher } from './TenantSwitcher'

/*
 * The company switcher is the tenancy boundary of the web app: choosing a company asks the host to re-issue the session for it, then
 * reloads. These tests pin that behaviour (Planner addendum A6) so a restyle can only change how the control is
 * operated, never what it sends or when it reloads.
 */

const user = { userId: 'u-1', email: 'ana@example.az', tenantId: 't-a', permissions: [] }
const twoCompanies = [
  { tenantId: 't-a', name: 'Xəzər Ticarət MMC' },
  { tenantId: 't-b', name: 'Abşeron Servis MMC' },
]

type Answer = Response | Promise<Response> | Error

function json(status: number, body: unknown): Response {
  return new Response(JSON.stringify(body), { status, headers: { 'Content-Type': 'application/json' } })
}

let reload: ReturnType<typeof vi.fn>
let fetchMock: ReturnType<typeof vi.fn>

function answer(tenants: Answer, switchAnswer?: Answer) {
  fetchMock = vi.fn((input: string) => {
    const next = input === '/api/identity/me/tenants' ? tenants : switchAnswer
    if (next === undefined) return Promise.reject(new Error(`unexpected ${input}`))
    return next instanceof Error ? Promise.reject(next) : Promise.resolve(next)
  })
  vi.stubGlobal('fetch', fetchMock)
}

function switchCalls() {
  return fetchMock.mock.calls.filter(([input]) => input === '/bff/tenant')
}

function renderSwitcher() {
  return render(
    <IntlProvider locale="en" messages={en} defaultLocale="en">
      <TenantSwitcher user={user} />
    </IntlProvider>,
  )
}

async function findControl() {
  return (await screen.findByRole('button', { name: /^Company: / })) as HTMLButtonElement
}

async function choose(name: string) {
  fireEvent.click(await findControl())
  fireEvent.click(await screen.findByRole('menuitemradio', { name }))
}

describe('TenantSwitcher', () => {
  beforeEach(() => {
    reload = vi.fn()
    vi.stubGlobal('location', { ...window.location, reload, assign: vi.fn(), pathname: '/', search: '' })
  })

  afterEach(() => {
    cleanup()
    resetUnsavedChanges()
    vi.unstubAllGlobals()
  })

  it('renders nothing for a user with one company', async () => {
    answer(json(200, twoCompanies.slice(0, 1)))
    const { container } = renderSwitcher()

    await waitFor(() => expect(fetchMock).toHaveBeenCalledTimes(1))
    await act(async () => {})
    expect(container.innerHTML).toBe('')
  })

  it('renders nothing for a user with no company', async () => {
    answer(json(200, []))
    const { container } = renderSwitcher()

    await waitFor(() => expect(fetchMock).toHaveBeenCalledTimes(1))
    await act(async () => {})
    expect(container.innerHTML).toBe('')
  })

  it('posts the chosen company as JSON to /bff/tenant and reloads on 204', async () => {
    answer(json(200, twoCompanies), new Response(null, { status: 204 }))
    renderSwitcher()

    await choose('Abşeron Servis MMC')

    await waitFor(() => expect(reload).toHaveBeenCalledTimes(1))
    expect(switchCalls()).toHaveLength(1)
    const [, init] = switchCalls()[0] as [string, RequestInit]
    expect(init.method).toBe('POST')
    expect(new Headers(init.headers).get('Content-Type')).toBe('application/json')
    expect(JSON.parse(init.body as string)).toEqual({ tenantId: 't-b' })
  })

  // The other tabs hold forms of the company this one is leaving.
  it('tells the other tabs once the company has changed', async () => {
    answer(json(200, twoCompanies), new Response(null, { status: 204 }))
    const otherTab = new BroadcastChannel('erpcore.session')
    const heard = vi.fn()
    otherTab.onmessage = heard
    renderSwitcher()

    await choose('Abşeron Servis MMC')

    await waitFor(() => expect(heard).toHaveBeenCalledTimes(1))
    otherTab.close()
  })

  it('does not reload when the host answers anything but 204', async () => {
    answer(json(200, twoCompanies), new Response(null, { status: 200 }))
    renderSwitcher()

    await choose('Abşeron Servis MMC')

    await waitFor(() => expect(switchCalls()).toHaveLength(1))
    await act(async () => {})
    expect(reload).not.toHaveBeenCalled()
  })

  it.each([400, 500])('says the company could not be changed when the host answers %i (GH #198)', async (status) => {
    answer(json(200, twoCompanies), json(status, { title: 'Server words' }))
    renderSwitcher()

    await choose('Abşeron Servis MMC')

    const alert = await screen.findByRole('alert')
    expect(alert.textContent).toBe('The company could not be changed.')
    expect(screen.queryByRole('button')).toBeNull()
    expect(reload).not.toHaveBeenCalled()
  })

  it('says that the company is no longer theirs when the switch is forbidden, in place of the control', async () => {
    answer(json(200, twoCompanies), json(403, { title: 'You are not a member of that company.' }))
    renderSwitcher()

    await choose('Abşeron Servis MMC')

    const alert = await screen.findByRole('alert')
    expect(alert.textContent).toBe(en['shell.company.switchForbidden'])
    expect(screen.queryByRole('button')).toBeNull()
    expect(reload).not.toHaveBeenCalled()
  })

  it('says to reload when the session changed under the switch (409)', async () => {
    answer(json(200, twoCompanies), json(409, { code: 'bff.session_changed' }))
    renderSwitcher()

    await choose('Abşeron Servis MMC')

    const alert = await screen.findByRole('alert')
    expect(alert.textContent).toBe('The session changed while the company was being switched. Reload the page and try again.')
    expect(reload).not.toHaveBeenCalled()
  })

  it('shows a fixed message when the switch fails for any other reason', async () => {
    answer(json(200, twoCompanies), new Error('network down'))
    renderSwitcher()

    await choose('Abşeron Servis MMC')

    const alert = await screen.findByRole('alert')
    expect(alert.textContent).toBe('The company could not be changed.')
    expect(reload).not.toHaveBeenCalled()
  })

  it('shows the error when the company list cannot be loaded', async () => {
    answer(new Error('list unavailable'))
    renderSwitcher()

    const alert = await screen.findByRole('alert')
    expect(alert.textContent).toBe('list unavailable')
  })

  it('disables the control while a switch is pending', async () => {
    let finish: (response: Response) => void = () => {}
    answer(
      json(200, twoCompanies),
      new Promise<Response>((resolve) => {
        finish = resolve
      }),
    )
    renderSwitcher()

    await choose('Abşeron Servis MMC')

    const control = await findControl()
    await waitFor(() => expect(control.disabled).toBe(true))
    await act(async () => finish(new Response(null, { status: 204 })))
    await waitFor(() => expect(reload).toHaveBeenCalledTimes(1))
  })

  it('is a menu button that shows the current company', async () => {
    answer(json(200, twoCompanies))
    renderSwitcher()

    const control = await findControl()
    // react-aria writes "true", which ARIA defines as the same as "menu".
    expect(control.getAttribute('aria-haspopup')).toBe('true')
    expect(control.getAttribute('aria-expanded')).toBe('false')
    expect(control.getAttribute('aria-label')).toBe('Company: Xəzər Ticarət MMC')
    expect(control.textContent).toBe('Xəzər Ticarət MMC')
  })

  it('opens by keyboard, marks the current company, closes on Esc and returns focus to the button', async () => {
    answer(json(200, twoCompanies))
    renderSwitcher()

    const control = await findControl()
    act(() => control.focus())
    fireEvent.keyDown(control, { key: 'ArrowDown' })

    const menu = await screen.findByRole('menu')
    const items = screen.getAllByRole('menuitemradio')
    expect(items.map((item) => item.textContent)).toEqual(['Xəzər Ticarət MMC', 'Abşeron Servis MMC'])
    expect(items.map((item) => item.getAttribute('aria-checked'))).toEqual(['true', 'false'])
    await waitFor(() => expect(menu.contains(document.activeElement)).toBe(true))

    fireEvent.keyDown(document.activeElement as Element, { key: 'Escape' })

    await waitFor(() => expect(screen.queryByRole('menu')).toBeNull())
    await waitFor(() => expect(document.activeElement).toBe(control))
    expect(switchCalls()).toHaveLength(0)
  })

  it('does nothing when the current company is chosen again', async () => {
    answer(json(200, twoCompanies), new Response(null, { status: 204 }))
    renderSwitcher()

    await choose('Xəzər Ticarət MMC')
    await act(async () => {})

    expect(switchCalls()).toHaveLength(0)
    expect(reload).not.toHaveBeenCalled()
  })

  it('reports no accessibility violation with the menu open (axe)', async () => {
    answer(json(200, twoCompanies))
    renderSwitcher()

    fireEvent.click(await findControl())
    await screen.findByRole('menu')

    const result = await axe.run(document.body, { rules: { 'color-contrast': { enabled: false } } })
    expect(result.violations.map((violation) => violation.id)).toEqual([])
  })

  // A half-filled form must not be dropped by the reload, and the session must not move under it.
  it('asks before switching over unsaved work, and Stay sends nothing', async () => {
    answer(json(200, twoCompanies), new Response(null, { status: 204 }))
    renderHook(() => useUnsavedChanges(true))
    renderSwitcher()

    await choose('Abşeron Servis MMC')

    expect(await screen.findByRole('alertdialog', { name: en['form.leave.confirm'] })).toBeTruthy()
    expect(switchCalls()).toHaveLength(0)
    fireEvent.click(screen.getByRole('button', { name: en['form.leave.no'] }))

    await waitFor(() => expect(screen.queryByRole('alertdialog')).toBeNull())
    expect(switchCalls()).toHaveLength(0)
    expect(reload).not.toHaveBeenCalled()
    expect((await findControl()).disabled).toBe(false)
  })

  it('switches and reloads once the user agrees to discard the unsaved work', async () => {
    answer(json(200, twoCompanies), new Response(null, { status: 204 }))
    renderHook(() => useUnsavedChanges(true))
    renderSwitcher()

    await choose('Abşeron Servis MMC')
    fireEvent.click(await screen.findByRole('button', { name: en['form.leave.yes'] }))

    await waitFor(() => expect(reload).toHaveBeenCalledTimes(1))
    expect(switchCalls()).toHaveLength(1)
  })

  async function typeWhileSwitching() {
    let finish: (response: Response) => void = () => {}
    answer(
      json(200, twoCompanies),
      new Promise<Response>((resolve) => {
        finish = resolve
      }),
    )
    const work = renderHook((changed: boolean) => useUnsavedChanges(changed), { initialProps: false })
    renderSwitcher()

    await choose('Abşeron Servis MMC')
    await waitFor(() => expect(switchCalls()).toHaveLength(1))
    work.rerender(true)
    await act(async () => finish(new Response(null, { status: 204 })))

    await screen.findByRole('alertdialog')
    expect(reload).not.toHaveBeenCalled()
  }

  it('asks before reloading over work typed while the switch was pending, and Stay switches back', async () => {
    await typeWhileSwitching()
    fetchMock.mockResolvedValueOnce(new Response(null, { status: 204 }))

    fireEvent.click(screen.getByRole('button', { name: en['form.leave.no'] }))

    await waitFor(() => expect(screen.queryByRole('alertdialog')).toBeNull())
    const [, init] = switchCalls()[1] as [string, RequestInit]
    expect(JSON.parse(init.body as string)).toEqual({ tenantId: 't-a' })
    expect(reload).not.toHaveBeenCalled()
    expect((await findControl()).disabled).toBe(false)
  })

  it('keeps asking when switching back fails, so the form never stays over the other company', async () => {
    await typeWhileSwitching()
    fetchMock.mockResolvedValueOnce(json(500, {}))

    fireEvent.click(screen.getByRole('button', { name: en['form.leave.no'] }))

    await waitFor(() => expect(switchCalls()).toHaveLength(2))
    // The sentence follows the failed call by a render; wait for it instead of assuming one `act` is enough.
    await waitFor(() => expect(screen.getByRole('alertdialog').textContent).toContain(en['shell.company.switchBackFailed']))
    expect(reload).not.toHaveBeenCalled()
  })

  it('makes the open screen inert while the session is moving', async () => {
    answer(json(200, twoCompanies), new Promise<Response>(() => {}))
    const open = document.body.appendChild(document.createElement('main'))
    renderSwitcher()

    expect(open.hasAttribute('inert')).toBe(false)
    await choose('Abşeron Servis MMC')

    await waitFor(() => expect(open.hasAttribute('inert')).toBe(true))
    open.remove()
  })
})

// The phone's menu is a drawer: closing it unmounts the switcher, and with it the question about work typed while the switch ran.
describe('TenantSwitcher in the phone menu', () => {
  beforeEach(() => {
    reload = vi.fn()
    vi.stubGlobal('location', { ...window.location, reload, assign: vi.fn(), pathname: '/', search: '' })
  })

  afterEach(() => {
    cleanup()
    resetUnsavedChanges()
    vi.unstubAllGlobals()
  })

  function renderMenu() {
    return render(
      <IntlProvider locale="en" messages={en} defaultLocale="en">
        <PhoneMenu
          sectionId={null}
          itemId={null}
          onHome={() => {}}
          onNavigate={() => {}}
          companySwitcher={<TenantSwitcher user={user} />}
          windows={() => null}
          footer={() => null}
        />
      </IntlProvider>,
    )
  }

  async function switchFromTheMenu() {
    let finish: (response: Response) => void = () => {}
    answer(
      json(200, twoCompanies),
      new Promise<Response>((resolve) => {
        finish = resolve
      }),
    )
    const work = renderHook((changed: boolean) => useUnsavedChanges(changed), { initialProps: false })
    renderMenu()
    fireEvent.click(screen.getByRole('button', { name: en['nav.menu'] }))
    await choose('Abşeron Servis MMC')
    await waitFor(() => expect(switchCalls()).toHaveLength(1))
    return { work, finish: (response: Response) => act(async () => finish(response)) }
  }

  it.each([
    ['Esc', () => fireEvent.keyDown(screen.getByRole('dialog', { name: en['nav.menu'] }), { key: 'Escape' })],
    ['its Close button', () => fireEvent.click(screen.getByRole('button', { name: en['form.close'] }))],
  ])('stays open on %s while the switch runs, so work typed meanwhile is still asked about', async (_, dismiss) => {
    const { work, finish } = await switchFromTheMenu()

    dismiss()
    work.rerender(true)
    await finish(new Response(null, { status: 204 }))

    expect((await screen.findByRole('alertdialog')).textContent).toContain(en['form.leave.yes'])
    expect(reload).not.toHaveBeenCalled()
  })

  it('closes as before once nothing is running', async () => {
    answer(json(200, twoCompanies))
    renderMenu()
    fireEvent.click(screen.getByRole('button', { name: en['nav.menu'] }))
    await findControl()

    fireEvent.click(screen.getByRole('button', { name: en['form.close'] }))

    await waitFor(() => expect(screen.queryByRole('dialog', { name: en['nav.menu'] })).toBeNull())
  })
})
