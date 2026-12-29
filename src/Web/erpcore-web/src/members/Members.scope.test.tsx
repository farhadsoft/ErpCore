import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react'
import axe from 'axe-core'
import { IntlProvider } from 'react-intl'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { json } from '../documents/testing'
import az from '../locales/az.json'
import en from '../locales/en.json'
import { hasUnsavedChanges, resetUnsavedChanges } from '../unsaved'
import { Members } from './Members'
import { membersApi } from './testing'

vi.mock('../auth/AuthProvider', () => ({
  useAuth: () => ({
    user: { userId: 'u-m-admin', email: 'admin@example.az', tenantId: 't-m', permissions: ['identity.members.manage'] },
  }),
}))

function renderMembers(locale: 'az' | 'en' = 'en') {
  return render(
    <IntlProvider locale={locale} messages={locale === 'az' ? { ...en, ...az } : en} defaultLocale="en">
      <Members userId="u-m-admin" />
    </IntlProvider>,
  )
}

/** The table row of one address. */
// The name cell starts with the address; a seller's cell goes on with what is left open (decision 194).
const named = (email: string) => new RegExp(`^${email}`)
const row = async (email: string) =>
  (await screen.findByRole('cell', { name: named(email) })).closest('tr') as HTMLTableRowElement

/** Opens the warehouses dialog of one address. */
async function open(email: string) {
  fireEvent.click(await screen.findByRole('button', { name: `Choose the warehouses of ${email}` }))
  return screen.getByRole('dialog')
}

const radio = (where: HTMLElement, name: string) => within(where).getByRole('radio', { name: new RegExp(`^${name}`) })
const shop = (where: HTMLElement, name: string) => within(where).getByRole('checkbox', { name: new RegExp(name) })
const queryShop = (where: HTMLElement, name: string) => within(where).queryByRole('checkbox', { name: new RegExp(name) })
const save = (where: HTMLElement) => within(where).getByRole('button', { name: 'Save' }) as HTMLButtonElement

describe('Users: the warehouses of a member (GH #620)', () => {
  beforeEach(() => resetUnsavedChanges())
  afterEach(() => {
    cleanup()
    vi.unstubAllGlobals()
  })

  it('shows "All warehouses" beside a member who is not restricted, and the names beside one who is', async () => {
    membersApi({}, { 'm-sales': { restrictLocations: true, warehouseIds: ['w-2', 'w-3'] }, 'm-pending': { restrictLocations: true } })
    renderMembers()

    expect(await within(await row('admin@example.az')).findByText('All warehouses')).toBeTruthy()
    expect(within(await row('sales@example.az')).getByText('Mağaza, Sədərək')).toBeTruthy()
    expect(within(await row('pending@example.az')).getByText('No warehouse is chosen')).toBeTruthy()
    expect(within(await row('expired@example.az')).getByText('All warehouses')).toBeTruthy()
  })

  it('says it in Azerbaijani', async () => {
    membersApi()
    renderMembers('az')

    expect(await within(await row('sales@example.az')).findByText('Bütün anbarlar')).toBeTruthy()
  })

  it('offers Warehouses on another active member and on an invitation, not on your own row', async () => {
    // Your own row is not an administrator's here, so that only its being yours hides the button.
    membersApi({}, { 'm-admin': { roles: ['Sales'] } })
    renderMembers()

    for (const email of ['sales@example.az', 'pending@example.az', 'expired@example.az']) {
      expect(await screen.findByRole('button', { name: `Choose the warehouses of ${email}` })).toBeTruthy()
    }
    expect(within(await row('admin@example.az')).queryByRole('button')).toBeNull()
  })

  it('offers no Warehouses on an administrator, whose warehouses cannot be limited', async () => {
    membersApi({}, { 'm-sales': { roles: ['Admin'] } })
    renderMembers()

    await screen.findByRole('button', { name: 'Choose the warehouses of pending@example.az' })
    expect(screen.queryByRole('button', { name: 'Choose the warehouses of sales@example.az' })).toBeNull()
  })

  it('does not send back a warehouse the company no longer has', async () => {
    const api = membersApi({}, { 'm-sales': { restrictLocations: true, warehouseIds: ['w-2', 'w-gone'] } })
    renderMembers()
    const dialog = await open('sales@example.az')

    fireEvent.click(shop(dialog, 'WH-1'))
    fireEvent.click(save(dialog))

    await waitFor(() =>
      expect(api.puts()).toEqual([
        { path: '/api/identity/members/m-sales/scope', body: { restrictLocations: true, warehouseIds: ['w-1', 'w-2'] } },
      ]),
    )
  })

  it('saves the chosen warehouses of a member and shows them', async () => {
    const api = membersApi()
    renderMembers()
    const dialog = await open('sales@example.az')

    expect(radio(dialog, 'All warehouses')).toHaveProperty('checked', true)
    expect(queryShop(dialog, 'Mağaza')).toBeNull()
    expect(save(dialog).disabled).toBe(true)

    fireEvent.click(radio(dialog, 'Only chosen warehouses'))
    fireEvent.click(shop(dialog, 'WH-1'))
    fireEvent.click(shop(dialog, 'Mağaza'))
    expect(within(dialog).getByText('Chosen: 2 of 3')).toBeTruthy()
    expect(
      within(dialog).getByText('Reports, key figures, accounting, the audit log and the user list are closed.'),
    ).toBeTruthy()
    expect(hasUnsavedChanges()).toBe(true)

    fireEvent.click(save(dialog))

    expect(
      await screen.findByText('The warehouses of sales@example.az were saved. They apply from the next action.'),
    ).toBeTruthy()
    expect(api.puts()).toEqual([
      { path: '/api/identity/members/m-sales/scope', body: { restrictLocations: true, warehouseIds: ['w-1', 'w-2'] } },
    ])
    expect(await within(await row('sales@example.az')).findByText('Əsas anbar, Mağaza')).toBeTruthy()
    expect(screen.queryByRole('dialog')).toBeNull()
    expect(hasUnsavedChanges()).toBe(false)
  })

  it('lifts the limit with "All warehouses", sending no list', async () => {
    const api = membersApi({}, { 'm-sales': { restrictLocations: true, warehouseIds: ['w-2'] } })
    renderMembers()
    const dialog = await open('sales@example.az')
    expect(radio(dialog, 'Only chosen warehouses')).toHaveProperty('checked', true)
    expect(shop(dialog, 'Mağaza')).toHaveProperty('checked', true)

    fireEvent.click(radio(dialog, 'All warehouses'))
    fireEvent.click(save(dialog))

    await screen.findByText(/were saved/)
    expect(api.puts()[0].body).toEqual({ restrictLocations: false, warehouseIds: [] })
  })

  it('tells an invited member that the choice applies when the invitation is accepted', async () => {
    membersApi()
    renderMembers()
    const dialog = await open('pending@example.az')

    fireEvent.click(radio(dialog, 'Only chosen warehouses'))
    fireEvent.click(shop(dialog, 'Mağaza'))
    fireEvent.click(save(dialog))

    expect(
      await screen.findByText(
        'The warehouses of pending@example.az were saved. They apply as soon as the invitation is accepted.',
      ),
    ).toBeTruthy()
  })

  it('warns what an empty list does, and still saves it', async () => {
    const api = membersApi()
    renderMembers()
    const dialog = await open('sales@example.az')

    fireEvent.click(radio(dialog, 'Only chosen warehouses'))

    expect(within(dialog).getByText(/will see no sales, payment or stock documents/)).toBeTruthy()
    fireEvent.click(save(dialog))
    await screen.findByText(/were saved/)
    expect(api.puts()[0].body).toEqual({ restrictLocations: true, warehouseIds: [] })
  })

  it('does not offer a warehouse that is switched off, unless the member already has it', async () => {
    const shops = [
      { id: 'w-1', code: 'WH-1', name: 'Əsas anbar', isActive: true },
      { id: 'w-2', code: 'WH-2', name: 'Mağaza', isActive: false },
      { id: 'w-3', code: 'WH-3', name: 'Sədərək', isActive: false },
    ]
    membersApi({ warehouses: () => json(200, shops) }, { 'm-sales': { restrictLocations: true, warehouseIds: ['w-2'] } })
    renderMembers()
    const dialog = await open('sales@example.az')

    expect(shop(dialog, 'Mağaza')).toHaveProperty('checked', true)
    expect(queryShop(dialog, 'Sədərək')).toBeNull()
    expect(within(dialog).getByText('Chosen: 1 of 2')).toBeTruthy()
  })

  it('saves with Ctrl+S', async () => {
    const api = membersApi()
    renderMembers()
    const dialog = await open('sales@example.az')
    fireEvent.click(radio(dialog, 'Only chosen warehouses'))
    fireEvent.click(shop(dialog, 'Mağaza'))

    fireEvent.keyDown(shop(dialog, 'Mağaza'), { key: 's', code: 'KeyS', ctrlKey: true })

    await screen.findByText(/were saved/)
    expect(api.puts()).toHaveLength(1)
  })

  it('saves nothing with Ctrl+S when nothing changed', async () => {
    const api = membersApi()
    renderMembers()
    const dialog = await open('sales@example.az')

    fireEvent.keyDown(radio(dialog, 'All warehouses'), { key: 's', code: 'KeyS', ctrlKey: true })

    expect(screen.getByRole('dialog')).toBeTruthy()
    expect(api.puts()).toHaveLength(0)
  })

  it('asks before a changed choice is thrown away', async () => {
    membersApi()
    renderMembers()
    const dialog = await open('sales@example.az')
    fireEvent.click(radio(dialog, 'Only chosen warehouses'))

    fireEvent.click(within(dialog).getByRole('button', { name: 'Cancel' }))

    expect(screen.getByRole('alertdialog')).toBeTruthy()
  })

  it.each([
    ['identity.warehouse_not_found', 'The warehouses were not saved. One of the warehouses no longer exists. The list has been reloaded.'],
    ['identity.member_has_full_access', 'An administrator sees all warehouses. Their warehouses cannot be limited.'],
    ['identity.cannot_change_own_scope', 'You cannot change your own warehouses.'],
  ])('words the refusal %s in the app language', async (code, words) => {
    membersApi({ scope: () => json(409, { title: 'Server words', code }) })
    renderMembers()
    const dialog = await open('sales@example.az')
    fireEvent.click(radio(dialog, 'Only chosen warehouses'))

    fireEvent.click(save(dialog))

    expect(await screen.findByText(words)).toBeTruthy()
  })

  it('reads the warehouses again after a refusal', async () => {
    const api = membersApi({ scope: () => json(400, { title: 'Server words', code: 'identity.warehouse_not_found' }) })
    renderMembers()
    const dialog = await open('sales@example.az')
    const reads = () => api.requests().filter((request) => request === 'GET /api/inventory/warehouses').length
    const before = reads()
    fireEvent.click(radio(dialog, 'Only chosen warehouses'))

    fireEvent.click(save(dialog))

    await waitFor(() => expect(reads()).toBeGreaterThan(before))
  })

  it('offers no choice when the warehouses cannot be read, and still says who is limited', async () => {
    membersApi(
      { warehouses: () => json(403, { title: 'Access denied' }) },
      { 'm-sales': { restrictLocations: true, warehouseIds: ['w-2'] } },
    )
    renderMembers()

    expect(within(await row('sales@example.az')).getByText('Only chosen warehouses')).toBeTruthy()
    expect(screen.queryByRole('button', { name: /Choose the warehouses/ })).toBeNull()
    expect(screen.queryByRole('radio')).toBeNull()
  })

  it('reports no accessibility violation (axe)', async () => {
    membersApi()
    renderMembers()
    const dialog = await open('sales@example.az')
    fireEvent.click(radio(dialog, 'Only chosen warehouses'))

    const result = await axe.run(document.body, { rules: { 'color-contrast': { enabled: false }, region: { enabled: false } } })
    expect(result.violations.map((violation) => violation.id)).toEqual([])
  })
})

describe('Users: the warehouses chosen in the invitation (GH #620)', () => {
  beforeEach(() => resetUnsavedChanges())
  afterEach(() => {
    cleanup()
    vi.unstubAllGlobals()
  })

  const form = async () => (await screen.findByLabelText('Email address')).closest('form') as HTMLFormElement

  async function filled(role: string) {
    const invite = await form()
    fireEvent.change(within(invite).getByLabelText('Email address'), { target: { value: 'new@example.az' } })
    fireEvent.click(within(invite).getByRole('checkbox', { name: role }))
    await within(invite).findByRole('radio', { name: /^Only chosen warehouses/ })
    return invite
  }

  it('sends the chosen warehouses with the invitation and clears the choice', async () => {
    const api = membersApi()
    renderMembers()
    const invite = await filled('Sales')
    expect(radio(invite, 'All warehouses')).toHaveProperty('checked', true)

    fireEvent.click(radio(invite, 'Only chosen warehouses'))
    fireEvent.click(shop(invite, 'Mağaza'))
    fireEvent.click(within(invite).getByRole('button', { name: 'Invite' }))

    expect(await screen.findByText('Invitation sent to new@example.az.')).toBeTruthy()
    expect(api.posts()[0].body).toEqual({
      email: 'new@example.az',
      roles: ['Sales'],
      restrictLocations: true,
      warehouseIds: ['w-2'],
    })
    await waitFor(() => expect(radio(invite, 'All warehouses')).toHaveProperty('checked', true))
    expect(hasUnsavedChanges()).toBe(false)
  })

  it('leaves the invitation as before for "All warehouses", even after warehouses were ticked', async () => {
    const api = membersApi()
    renderMembers()
    const invite = await filled('Sales')

    fireEvent.click(radio(invite, 'Only chosen warehouses'))
    fireEvent.click(shop(invite, 'Mağaza'))
    fireEvent.click(radio(invite, 'All warehouses'))
    fireEvent.click(within(invite).getByRole('button', { name: 'Invite' }))

    await screen.findByText('Invitation sent to new@example.az.')
    expect(api.posts()[0].body).toEqual({ email: 'new@example.az', roles: ['Sales'] })
  })

  it('sends no limit with a role that sees everything, and says why', async () => {
    const api = membersApi()
    renderMembers()
    const invite = await filled('Sales')
    fireEvent.click(radio(invite, 'Only chosen warehouses'))
    fireEvent.click(shop(invite, 'Mağaza'))

    fireEvent.click(within(invite).getByRole('checkbox', { name: 'Admin' }))

    expect(
      within(invite).getByText('An administrator sees all warehouses. Their warehouses cannot be limited.'),
    ).toBeTruthy()
    expect(within(invite).queryByRole('radio')).toBeNull()
    fireEvent.click(within(invite).getByRole('button', { name: 'Invite' }))
    await screen.findByText('Invitation sent to new@example.az.')
    expect(api.posts()[0].body).toEqual({ email: 'new@example.az', roles: ['Sales', 'Admin'] })
  })

  it('asks for a warehouse when "Only chosen warehouses" has none ticked (ERPCO-782)', async () => {
    membersApi()
    renderMembers()
    const invite = await filled('Sales')

    fireEvent.click(radio(invite, 'Only chosen warehouses'))

    expect(within(invite).getByRole('note').textContent).toBe(en['members.scope.chooseOne'])
  })

  it('counts a chosen limit as unsaved', async () => {
    membersApi()
    renderMembers()
    const invite = await form()
    await within(invite).findByRole('radio', { name: /^Only chosen warehouses/ })
    expect(hasUnsavedChanges()).toBe(false)

    fireEvent.click(radio(invite, 'Only chosen warehouses'))

    expect(hasUnsavedChanges()).toBe(true)
  })
})

describe('Users: an invitation with no warehouse ticked, and the lines under the roles (ERPCO-760)', () => {
  beforeEach(() => resetUnsavedChanges())
  afterEach(() => {
    cleanup()
    vi.unstubAllGlobals()
  })

  it('does not send it, says why, and sends it once a warehouse is ticked', async () => {
    const api = membersApi()
    renderMembers()
    const address = await screen.findByLabelText('Email address')
    fireEvent.change(address, { target: { value: 'new@example.az' } })
    const form = address.closest('form') as HTMLFormElement
    fireEvent.click(within(form).getByRole('checkbox', { name: 'Sales' }))
    fireEvent.click(await within(form).findByRole('radio', { name: /^Only chosen warehouses/ }))

    fireEvent.submit(form)
    const invites = () => api.posts().filter((post) => post.path === '/api/identity/members/invitations')

    expect(await screen.findByRole('alert')).toHaveProperty(
      'textContent',
      expect.stringContaining('The invitation is not sent: no warehouse is chosen.'),
    )
    expect(invites()).toEqual([])

    fireEvent.click(shop(form, 'Mağaza'))
    fireEvent.submit(form)

    await waitFor(() => expect(invites()).toHaveLength(1))
  })

  it('says under each starter role what it may do, in the invitation and in the roles of a member', async () => {
    membersApi()
    renderMembers()
    const sales = 'Sells, takes money, returns and refunds; keeps customers, sees sales reports.'

    const box = await screen.findByRole('checkbox', { name: 'Sales' })
    expect(document.getElementById(box.getAttribute('aria-describedby') ?? '')?.textContent).toBe(sales)

    fireEvent.click(screen.getByRole('button', { name: 'Change roles: sales@example.az' }))
    expect(within(screen.getByRole('dialog')).getByText(sales)).toBeTruthy()
  })
})
