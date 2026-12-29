import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react'
import axe from 'axe-core'
import { IntlProvider } from 'react-intl'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { json } from '../documents/testing'
import az from '../locales/az.json'
import en from '../locales/en.json'
import { resetUnsavedChanges } from '../unsaved'
import { Employees } from './Employees'

const permissions = vi.hoisted(() => ({ current: [] as string[] }))
vi.mock('../auth/AuthProvider', () => ({
  useAuth: () => ({ user: { userId: 'u-1', email: 'admin@example.az', tenantId: 't-1', permissions: permissions.current } }),
}))

const listed = [
  { id: 'e-1', name: 'Aysel', warehouseId: 'w-1', userId: 'u-2', isActive: true },
  { id: 'e-2', name: 'Rashad', warehouseId: null, userId: null, isActive: false },
]

function api(save: () => Response = () => json(201, {}), employees: typeof listed = listed) {
  const sent: { path: string; method: string; body: unknown }[] = []
  vi.stubGlobal(
    'fetch',
    vi.fn(async (input: RequestInfo | URL, init?: RequestInit) => {
      const path = new URL(String(input), window.location.origin).pathname
      if (init?.method === 'POST' || init?.method === 'PUT') {
        sent.push({ path, method: init.method, body: JSON.parse(String(init.body)) })
        return save()
      }
      if (path === '/api/identity/employees') {
        return json(200, employees)
      }
      if (path === '/api/inventory/warehouses') return json(200, [{ id: 'w-1', code: 'N', name: 'Nizami', isActive: true }])
      if (path === '/api/identity/members') {
        return json(200, [{ membershipId: 'm-2', userId: 'u-2', email: 'aysel@example.az', status: 'Active', roles: [], expiresAt: null }])
      }
      return json(404, {})
    }),
  )
  return sent
}

function renderEmployees(locale: 'az' | 'en' = 'en') {
  return render(
    <IntlProvider locale={locale} messages={locale === 'az' ? { ...en, ...az } : en} defaultLocale="en">
      <Employees />
    </IntlProvider>,
  )
}

const row = async (name: string) => (await screen.findByText(name)).closest('tr') as HTMLTableRowElement

describe('Employees (decision 47)', () => {
  beforeEach(() => {
    resetUnsavedChanges()
    permissions.current = ['identity.employees.manage']
  })
  afterEach(() => {
    cleanup()
    vi.unstubAllGlobals()
  })

  it('lists each name with its shop, login and whether it is active', async () => {
    api()
    const { container } = renderEmployees()

    const aysel = await row('Aysel')
    await within(aysel).findByText('Nizami')
    await within(aysel).findByText('aysel@example.az')
    expect(within(aysel).getByRole('img', { name: 'Active' })).toBeTruthy()
    const rashad = await row('Rashad')
    expect(within(rashad).getByText('All shops')).toBeTruthy()
    // Two copies: the tag beside the name (shown on a phone) and the one in the Active column.
    expect(within(rashad).getAllByText('Inactive')).toHaveLength(2)
    expect((await axe.run(container, { rules: { 'color-contrast': { enabled: false } } })).violations).toEqual([])
  })

  it('adds an employee with Insert and sends what was typed', async () => {
    const sent = api()
    renderEmployees()
    await row('Aysel')

    fireEvent.keyDown(window, { key: 'Insert' })
    const dialog = await screen.findByRole('dialog')
    fireEvent.change(within(dialog).getByLabelText('Name'), { target: { value: 'Orxan' } })
    fireEvent.click(within(dialog).getByRole('button', { name: 'Save' }))

    await waitFor(() => expect(screen.queryByRole('dialog')).toBeNull())
    expect(sent).toEqual([
      { path: '/api/identity/employees', method: 'POST', body: { name: 'Orxan', warehouseId: null, userId: null, isActive: true } },
    ])
  })

  it('keeps the form open and says why in the language of the screen', async () => {
    api(() => json(409, { title: 'taken', code: 'identity.employee_user_taken' }))
    renderEmployees('az')

    fireEvent.click(await screen.findByRole('button', { name: 'Aysel' }))
    const dialog = await screen.findByRole('dialog')
    fireEvent.click(within(dialog).getByRole('button', { name: az['form.action.save'] }))

    expect(await within(dialog).findByText(az['employees.error.userTaken'])).toBeTruthy()
  })

  it('names the employee who has the sign-in already', async () => {
    api(() => json(409, { title: 'taken', code: 'identity.employee_user_taken' }))
    renderEmployees('az')

    fireEvent.click(await screen.findByRole('button', { name: 'Rashad' }))
    const dialog = await screen.findByRole('dialog')
    const login = (await within(dialog).findByRole('option', { name: 'aysel@example.az' })).closest('select') as HTMLSelectElement
    fireEvent.change(login, { target: { value: 'u-2' } })
    fireEvent.click(within(dialog).getByRole('button', { name: az['form.action.save'] }))

    expect(await within(dialog).findByText(az['employees.error.userTakenBy'].replace('{name}', 'Aysel'))).toBeTruthy()
  })

  it.each([
    ['the right is missing', () => json(403, { title: 'Access denied' }), az['inventory.forbidden']],
    ['the connection is lost', () => { throw new TypeError('Failed to fetch') }, az['employees.error.failed']],
  ])('says in the language of the screen that %s', async (_, answer, sentence) => {
    api(answer)
    renderEmployees('az')

    fireEvent.click(await screen.findByRole('button', { name: 'Aysel' }))
    const dialog = await screen.findByRole('dialog')
    fireEvent.click(within(dialog).getByRole('button', { name: az['form.action.save'] }))

    expect(await within(dialog).findByText(sentence)).toBeTruthy()
  })

  it('shows names only, without add or edit, to someone who may not manage', async () => {
    permissions.current = ['identity.employees.read']
    api()
    renderEmployees()

    await row('Aysel')
    expect(screen.queryByRole('button')).toBeNull()
    fireEvent.keyDown(window, { key: 'Insert' })
    expect(screen.queryByRole('dialog')).toBeNull()
  })

  it('offers one add button, inside the empty state, when the list is empty', async () => {
    api(undefined, [])
    renderEmployees()
    await screen.findByText(en['employees.empty'])

    const add = screen.getAllByRole('button')
    expect(add).toHaveLength(1)
    expect(add[0]!.closest('.journal-toolbar')).toBeNull()
    expect(screen.queryByRole('table')).toBeNull()
    fireEvent.click(add[0]!)
    expect(await screen.findByRole('dialog')).toBeTruthy()
  })

  it('offers no add button on an empty list to someone who may not manage', async () => {
    permissions.current = ['identity.employees.read']
    api(undefined, [])
    renderEmployees()

    await screen.findByText(en['employees.empty'])
    expect(screen.queryByRole('button')).toBeNull()
  })
})
