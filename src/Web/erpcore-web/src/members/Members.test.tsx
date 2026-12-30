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

const permissions = vi.hoisted(() => ({ current: ['identity.members.manage'] as string[] }))
vi.mock('../auth/AuthProvider', () => ({
  useAuth: () => ({ user: { userId: 'u-m-admin', email: 'admin@example.az', tenantId: 't-m', permissions: permissions.current } }),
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

describe('Members (GH #139)', () => {
  beforeEach(() => {
    resetUnsavedChanges()
    permissions.current = ['identity.members.manage']
  })
  afterEach(() => {
    cleanup()
    vi.unstubAllGlobals()
  })

  it('shows each invitation as pending or expired with its expiry, and buttons only on invitations', async () => {
    membersApi()
    renderMembers()

    const pending = await row('pending@example.az')
    expect(within(pending).getByText('Invitation pending')).toBeTruthy()
    // The shared formatter in the preset of the UI language; the day is the same in every time zone at noon UTC.
    expect(within(pending).getByText(/2999/)).toBeTruthy()
    // Warehouses, Selling limit, Resend and Revoke.
    expect(within(pending).getAllByRole('button')).toHaveLength(4)

    const expired = await row('expired@example.az')
    expect(within(expired).getByText('Invitation expired')).toBeTruthy()
    expect(within(expired).getAllByRole('button')).toHaveLength(4)

    const active = await row('admin@example.az')
    expect(within(active).getByText('Active')).toBeTruthy()
    expect(within(active).getByText('Admin')).toBeTruthy()
    expect(within(active).queryByRole('button')).toBeNull()
  })

  it('resends with an Idempotency-Key and says so', async () => {
    const api = membersApi()
    renderMembers()

    fireEvent.click(await screen.findByRole('button', { name: 'Resend the invitation to expired@example.az' }))

    expect(await screen.findByText('The invitation to expired@example.az was sent again.')).toBeTruthy()
    const [call] = api.posts()
    expect(call.path).toBe('/api/identity/members/m-expired/invitation/resend')
    expect(call.headers.get('Idempotency-Key')).toBeTruthy()
    expect(api.posts()).toHaveLength(1)
  })

  it('revokes only after the question is confirmed, with an Idempotency-Key, and shows the row revoked', async () => {
    const api = membersApi()
    renderMembers()
    const button = await screen.findByRole('button', { name: 'Revoke the invitation to pending@example.az' })

    fireEvent.click(button)
    fireEvent.click(within(await screen.findByRole('alertdialog')).getByRole('button', { name: 'Cancel' }))
    await waitFor(() => expect(screen.queryByRole('alertdialog')).toBeNull())
    expect(api.posts()).toHaveLength(0)

    fireEvent.click(button)
    fireEvent.click(within(await screen.findByRole('alertdialog')).getByRole('button', { name: 'Revoke' }))

    expect(await screen.findByText('The invitation to pending@example.az was revoked.')).toBeTruthy()
    await waitFor(async () => expect(within(await row('pending@example.az')).getByText('Invitation revoked')).toBeTruthy())
    expect(within(await row('pending@example.az')).queryByRole('button')).toBeNull()
    const [call] = api.posts()
    expect(call.path).toBe('/api/identity/members/m-pending/invitation/revoke')
    expect(call.headers.get('Idempotency-Key')).toBeTruthy()
  })

  it('invites an address with the chosen roles and clears the form', async () => {
    const api = membersApi()
    renderMembers()
    const address = (await screen.findByLabelText('Email address')) as HTMLInputElement

    fireEvent.change(address, { target: { value: ' new@example.az ' } })
    fireEvent.click(screen.getByRole('checkbox', { name: 'Sales' }))
    expect(hasUnsavedChanges()).toBe(true)
    fireEvent.click(screen.getByRole('button', { name: 'Invite' }))

    expect(await screen.findByText('Invitation sent to new@example.az.')).toBeTruthy()
    const [call] = api.posts()
    expect(call.path).toBe('/api/identity/members/invitations')
    expect(call.body).toEqual({ email: 'new@example.az', roles: ['Sales'] })
    await waitFor(() => expect(address.value).toBe(''))
    expect(hasUnsavedChanges()).toBe(false)
  })

  it('answers 409 invitation_pending with a message and a Resend for that address, keeping what was typed', async () => {
    const api = membersApi({
      invite: () => json(409, { title: 'Server words', code: 'identity.invitation_pending' }),
    })
    renderMembers()
    const address = (await screen.findByLabelText('Email address')) as HTMLInputElement

    fireEvent.change(address, { target: { value: 'Pending@Example.az' } })
    fireEvent.click(screen.getByRole('button', { name: 'Invite' }))

    const alert = await screen.findByRole('alert')
    expect(within(alert).getByText('“Pending@Example.az” already has a pending invitation. Use Resend to send it again.')).toBeTruthy()
    expect(address.value).toBe('Pending@Example.az')

    fireEvent.click(within(alert).getByRole('button', { name: 'Resend the invitation to pending@example.az' }))

    expect(await screen.findByText('The invitation to pending@example.az was sent again.')).toBeTruthy()
    expect(api.posts().map((call) => call.path)).toEqual([
      '/api/identity/members/invitations',
      '/api/identity/members/m-pending/invitation/resend',
    ])
  })

  it('names the starter roles in Azerbaijani and still sends the stored names (GH #585)', async () => {
    const api = membersApi()
    renderMembers('az')

    const sales = await row('sales@example.az')
    expect(within(sales).getByRole('cell', { name: az['members.role.sales'] })).toBeTruthy()

    fireEvent.click(within(sales).getByRole('button', { name: az['members.roles.change.label'].replace('{email}', 'sales@example.az') }))
    const dialog = screen.getByRole('dialog')
    expect(within(dialog).getByRole('checkbox', { name: az['members.role.sales'] })).toHaveProperty('checked', true)
    fireEvent.click(within(dialog).getByRole('checkbox', { name: az['members.role.warehouse'] }))
    fireEvent.click(within(dialog).getByRole('button', { name: az['members.roles.save'] }))
    await waitFor(() => expect(api.puts()).toHaveLength(1))
    expect(api.puts()[0].body).toEqual({ roles: ['Sales', 'Warehouse'] })

    // Nothing is sent while the roles are still being saved.
    await waitFor(() => expect(screen.getByRole<HTMLButtonElement>('button', { name: az['members.invite.send'] }).disabled).toBe(false))
    fireEvent.change(screen.getByLabelText(az['members.invite.email']), { target: { value: 'new@example.az' } })
    fireEvent.click(screen.getByRole('checkbox', { name: az['members.role.admin'] }))
    fireEvent.click(screen.getByRole('button', { name: az['members.invite.send'] }))
    await waitFor(() => expect(api.posts()).toHaveLength(1))
    expect(api.posts()[0].body).toEqual({ email: 'new@example.az', roles: ['Admin'] })
  })

  it('shows a role the company made under its own name', async () => {
    membersApi({ roles: () => json(200, [{ id: 'r-9', name: 'constructor', permissions: [] }]) })
    renderMembers('az')

    expect(await screen.findByRole('checkbox', { name: 'constructor' })).toBeTruthy()
  })

  it('says the same in Azerbaijani', async () => {
    membersApi({ invite: () => json(409, { title: 'Server words', code: 'identity.invitation_pending' }) })
    renderMembers('az')

    fireEvent.change(await screen.findByLabelText('E-poçt ünvanı'), { target: { value: 'pending@example.az' } })
    fireEvent.click(screen.getByRole('button', { name: 'Dəvət et' }))

    expect(await screen.findByText(az['members.error.pending'].replace('{email}', 'pending@example.az'))).toBeTruthy()
    expect(within(await row('pending@example.az')).getByText('Dəvət gözləyir')).toBeTruthy()
  })

  it('reloads the list when a resend finds the invitation already answered', async () => {
    const api = membersApi({
      resend: () => json(409, { title: 'Server words', code: 'identity.invitation_not_pending' }),
    })
    renderMembers()

    fireEvent.click(await screen.findByRole('button', { name: 'Resend the invitation to pending@example.az' }))

    expect((await screen.findByRole('alert')).textContent).toBe(en['members.error.notPending'])
    await waitFor(() => expect(api.lists()).toBe(2))
  })

  it('tells a user without the permission why the screen is empty', async () => {
    membersApi({ list: () => json(403, { title: 'Access denied' }) })
    renderMembers()

    expect((await screen.findByRole('alert')).textContent).toBe(en['members.forbidden'])
    expect(screen.queryByRole('table')).toBeNull()
  })

  it('offers no invite form to a user who may not read roles', async () => {
    membersApi({ roles: () => json(403, { title: 'Access denied' }) })
    renderMembers()

    expect(await row('pending@example.az')).toBeTruthy()
    expect(screen.queryByLabelText('Email address')).toBeNull()
  })

  it('reports no accessibility violation (axe)', async () => {
    membersApi()
    const { container } = renderMembers()
    await row('pending@example.az')

    const result = await axe.run(container, { rules: { 'color-contrast': { enabled: false }, region: { enabled: false } } })
    expect(result.violations.map((violation) => violation.id)).toEqual([])
  })

  it('offers Change roles and Disable on another active member only', async () => {
    membersApi()
    renderMembers()

    const other = await row('sales@example.az')
    expect(within(other).getByRole('button', { name: 'Change roles: sales@example.az' })).toBeTruthy()
    expect(within(other).getByRole('button', { name: 'Disable sales@example.az' })).toBeTruthy()
    // Neither your own membership nor an invitation.
    expect(within(await row('admin@example.az')).queryByRole('button')).toBeNull()
    expect(screen.queryByRole('button', { name: /Disable pending/ })).toBeNull()
  })

  it('saves the whole list of roles and shows what is stored', async () => {
    const api = membersApi()
    renderMembers()

    fireEvent.click(await screen.findByRole('button', { name: 'Change roles: sales@example.az' }))
    const dialog = screen.getByRole('dialog')
    expect(within(dialog).getByRole('checkbox', { name: 'Sales' })).toHaveProperty('checked', true)
    expect(within(dialog).getByRole('button', { name: 'Save' })).toHaveProperty('disabled', true)
    fireEvent.click(within(dialog).getByRole('checkbox', { name: 'Warehouse' }))
    expect(hasUnsavedChanges()).toBe(true)
    fireEvent.click(within(dialog).getByRole('button', { name: 'Save' }))

    expect(await screen.findByText('The roles of sales@example.az were saved.')).toBeTruthy()
    expect(api.puts()).toEqual([{ path: '/api/identity/members/m-sales/roles', body: { roles: ['Sales', 'Warehouse'] } }])
    await waitFor(async () => expect(within(await row('sales@example.az')).getByText('Sales, Warehouse')).toBeTruthy())
    expect(screen.queryByRole('dialog')).toBeNull()
    expect(hasUnsavedChanges()).toBe(false)
  })

  it('offers the shop manager role by its name and sends the stored one (decision 133)', async () => {
    const api = membersApi()
    renderMembers('az')

    const sales = await row('sales@example.az')
    fireEvent.click(within(sales).getByRole('button', { name: az['members.roles.change.label'].replace('{email}', 'sales@example.az') }))
    const dialog = screen.getByRole('dialog')
    fireEvent.click(within(dialog).getByRole('checkbox', { name: 'Satıcı-menecer' }))
    fireEvent.click(within(dialog).getByRole('button', { name: az['members.roles.save'] }))

    await waitFor(() => expect(api.puts()).toHaveLength(1))
    expect(api.puts()[0].body).toEqual({ roles: ['Sales', 'Shop manager'] })
  })

  it('asks before changed roles are thrown away', async () => {
    const api = membersApi()
    renderMembers()

    fireEvent.click(await screen.findByRole('button', { name: 'Change roles: sales@example.az' }))
    fireEvent.click(screen.getByRole('checkbox', { name: 'Warehouse' }))
    fireEvent.click(within(screen.getByRole('dialog')).getByRole('button', { name: 'Cancel' }))
    fireEvent.click(screen.getByRole('button', { name: 'Leave' }))

    await waitFor(() => expect(screen.queryByRole('dialog')).toBeNull())
    expect(hasUnsavedChanges()).toBe(false)
    expect(api.puts()).toEqual([])
  })

  it('disables only after the question is confirmed and shows the member disabled', async () => {
    const api = membersApi()
    renderMembers()
    const button = await screen.findByRole('button', { name: 'Disable sales@example.az' })

    fireEvent.click(button)
    fireEvent.click(within(await screen.findByRole('alertdialog')).getByRole('button', { name: 'Cancel' }))
    await waitFor(() => expect(screen.queryByRole('alertdialog')).toBeNull())
    expect(api.posts()).toHaveLength(0)

    fireEvent.click(button)
    const question = await screen.findByRole('alertdialog')
    expect(within(question).getByText(/cannot be enabled again yet/)).toBeTruthy()
    fireEvent.click(within(question).getByRole('button', { name: 'Disable' }))

    expect(await screen.findByText('sales@example.az was disabled.')).toBeTruthy()
    expect(api.posts().map((call) => call.path)).toEqual(['/api/identity/members/m-sales/disable'])
    await waitFor(async () => expect(within(await row('sales@example.az')).getByText('Disabled')).toBeTruthy())
    expect(within(await row('sales@example.az')).queryByRole('button')).toBeNull()
  })

  it('words a refusal of the server in the app language', async () => {
    membersApi({ disable: () => json(403, { title: 'Server words', code: 'identity.last_admin' }) })
    renderMembers('az')

    fireEvent.click(await screen.findByRole('button', { name: 'sales@example.az istifadəçisini deaktiv et' }))
    fireEvent.click(within(await screen.findByRole('alertdialog')).getByRole('button', { name: az['members.disable'] }))

    expect((await screen.findByRole('alert')).textContent).toBe(az['members.error.lastAdmin'])
  })

  it('words the refusal to change a member with more access than the caller (GH #690)', async () => {
    membersApi({ disable: () => json(403, { title: 'Server words', code: 'identity.cannot_manage_higher_member' }) })
    renderMembers('az')

    fireEvent.click(await screen.findByRole('button', { name: 'sales@example.az istifadəçisini deaktiv et' }))
    fireEvent.click(within(await screen.findByRole('alertdialog')).getByRole('button', { name: az['members.disable'] }))

    expect((await screen.findByRole('alert')).textContent).toBe(az['members.error.higherMember'])
  })

  it('switches off a role the user may not give, with the reason, unless the member already holds it', async () => {
    membersApi({
      list: () =>
        json(200, [
          { membershipId: 'm-admin', userId: 'u-m-admin', email: 'admin@example.az', status: 'Active', roles: ['Sales'], expiresAt: null },
          { membershipId: 'm-store', userId: 'u-m-store', email: 'store@example.az', status: 'Active', roles: ['Warehouse'], expiresAt: null },
        ]),
    })
    renderMembers()

    fireEvent.click(await screen.findByRole('button', { name: 'Change roles: store@example.az' }))

    const offered = within(screen.getByRole('dialog')).getAllByRole('checkbox')
    expect(offered.map((box) => [box.closest('label')?.textContent, (box as HTMLInputElement).disabled])).toEqual([
      ['Sales', false],
      ['Warehouse', false],
      ['Admin', true],
      ['Shop manager', true],
      ['Price editor', true],
    ])
    expect(
      screen.getByRole('checkbox', { name: 'Admin', description: `${en['members.role.admin.hint']} ${en['dialog.role.blocked']}` }),
    ).toBeTruthy()
  })

  it('asks to untick a held role the user cannot give before saving (GH #466)', async () => {
    const api = membersApi({
      list: () =>
        json(200, [
          { membershipId: 'm-admin', userId: 'u-m-admin', email: 'admin@example.az', status: 'Active', roles: ['Sales'], expiresAt: null },
          { membershipId: 'm-store', userId: 'u-m-store', email: 'store@example.az', status: 'Active', roles: ['Warehouse'], expiresAt: null },
        ]),
    })
    renderMembers()

    fireEvent.click(await screen.findByRole('button', { name: 'Change roles: store@example.az' }))
    const dialog = screen.getByRole('dialog')
    const save = within(dialog).getByRole('button', { name: 'Save' })
    fireEvent.click(within(dialog).getByRole('checkbox', { name: 'Sales' }))

    expect(within(dialog).getByRole('alert').textContent).toBe(
      'To save, untick: Warehouse. You cannot give a role with permissions you do not have.',
    )
    expect(save).toHaveProperty('disabled', true)

    fireEvent.click(within(dialog).getByRole('checkbox', { name: 'Warehouse' }))
    expect(within(dialog).queryByRole('alert')).toBeNull()
    fireEvent.click(save)

    await screen.findByText('The roles of store@example.az were saved.')
    expect(api.puts()).toEqual([{ path: '/api/identity/members/m-store/roles', body: { roles: ['Sales'] } }])
  })

  it('offers a user whose permissions lack identity.members.manage no action and no Actions column, and asks the host nothing to find out', async () => {
    permissions.current = ['identity.members.read']
    const api = membersApi()
    renderMembers()

    expect(await row('pending@example.az')).toBeTruthy()
    expect(screen.queryAllByRole('button')).toEqual([])
    expect(screen.queryByRole('columnheader', { name: 'Actions' })).toBeNull()
    expect(screen.queryByLabelText('Email address')).toBeNull()
    expect(api.requests().filter((request) => request.startsWith('PUT') || request.startsWith('POST'))).toEqual([])
  })

  it('shows the actions to a user whose permissions are *, without a request that changes anything', async () => {
    permissions.current = ['*']
    const api = membersApi()
    renderMembers()

    expect(await screen.findByRole('button', { name: 'Disable sales@example.az' })).toBeTruthy()
    expect(screen.getByLabelText('Email address')).toBeTruthy()
    expect(screen.getByRole('columnheader', { name: 'Actions' })).toBeTruthy()
    expect(api.requests().filter((request) => request.startsWith('PUT') || request.startsWith('POST'))).toEqual([])
  })

  it('says the missing right when a user whose list says yes is refused (the host stays authoritative)', async () => {
    membersApi({ disable: () => json(403, { title: 'Access denied' }) })
    renderMembers()

    fireEvent.click(await screen.findByRole('button', { name: 'Disable sales@example.az' }))
    fireEvent.click(within(await screen.findByRole('alertdialog')).getByRole('button', { name: 'Disable' }))

    expect(await screen.findByText(en['inventory.forbidden'])).toBeTruthy()
  })

  it('keeps disable but offers no role change to a manager who may not read roles', async () => {
    membersApi({ roles: () => json(403, { title: 'Access denied' }) })
    renderMembers()

    expect(await screen.findByRole('button', { name: 'Disable sales@example.az' })).toBeTruthy()
    expect(screen.queryByRole('button', { name: /Change roles/ })).toBeNull()
  })

  it('narrows the list by status and by address', async () => {
    membersApi()
    renderMembers()
    await row('pending@example.az')
    const shown = (email: string) => screen.queryByRole('cell', { name: named(email) }) !== null

    fireEvent.change(screen.getByRole('combobox', { name: en['journal.column.status'] }), { target: { value: 'expired' } })
    expect([shown('expired@example.az'), shown('pending@example.az')]).toEqual([true, false])

    fireEvent.change(screen.getByRole('searchbox'), { target: { value: 'nobody' } })
    expect(screen.queryByRole('cell')).toBeNull()
    expect(screen.getByText(en['members.filter.empty'])).toBeTruthy()
  })

  it('sends the invitation with Ctrl+Enter', async () => {
    const api = membersApi()
    renderMembers()
    const address = await screen.findByLabelText('Email address')
    fireEvent.change(address, { target: { value: 'new@example.az' } })
    fireEvent.click(screen.getByRole('checkbox', { name: 'Sales' }))

    fireEvent.keyDown(address, { key: 'Enter', ctrlKey: true })

    expect(await screen.findByText('Invitation sent to new@example.az.')).toBeTruthy()
    expect(api.posts()).toHaveLength(1)
  })

  it('opens the roles of the row in focus with F2', async () => {
    membersApi()
    renderMembers()
    const other = await row('sales@example.az')
    await within(other).findByRole('button', { name: 'Change roles: sales@example.az' })

    other.focus()
    fireEvent.keyDown(other, { key: 'F2' })

    expect(within(screen.getByRole('dialog')).getByRole('checkbox', { name: 'Sales' })).toHaveProperty('checked', true)
  })
})

