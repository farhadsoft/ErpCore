import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react'
import { IntlProvider } from 'react-intl'
import { afterEach, describe, expect, it, vi } from 'vitest'
import az from '../locales/az.json'
import en from '../locales/en.json'
import uk from '../locales/uk.json'
import { hasUnsavedChanges, resetUnsavedChanges } from '../unsaved'
import type { PartyDetail } from './api'
import { PartyDetails } from './PartyDetails'

const stored: PartyDetail = {
  addresses: [
    { id: 'a-1', kind: 'registered', line1: 'Nizami 10', line2: null, city: 'Baku', postalCode: 'AZ1000', country: 'AZ', isPrimary: true },
    { id: 'a-2', kind: 'delivery', line1: 'Anbar 2', line2: 'Gate 3', city: 'Sumqayit', postalCode: 'AZ5000', country: 'AZ', isPrimary: false },
  ],
  contacts: [{ id: 'c-1', name: 'Aysel Aliyeva', role: 'Buyer', email: 'aysel@example.com', phone: '+994 12 555 01 01' }],
}

const json = (body: unknown, status = 200) =>
  new Response(JSON.stringify(body), { status, headers: { 'Content-Type': 'application/json' } })

type Sent = { method: string; url: string; body: unknown }

/** `write` answers every change and `read` every GET; a change answers with `after` otherwise. */
function stub({ write, read, after = stored }: { write?: () => Response; read?: () => Response | Promise<Response>; after?: PartyDetail } = {}) {
  const writes: Sent[] = []
  const reads: string[] = []
  vi.stubGlobal(
    'fetch',
    vi.fn(async (input: RequestInfo | URL, init?: RequestInit) => {
      const url = String(input)
      const method = init?.method ?? 'GET'
      if (method === 'GET') {
        reads.push(url)
        return read ? read() : json(stored)
      }
      writes.push({ method, url, body: init?.body ? JSON.parse(String(init.body)) : undefined })
      return write ? write() : json(after)
    }),
  )
  return { writes, reads }
}

const renderDetails = (messages: Record<string, string> = en) =>
  render(
    <IntlProvider locale={messages === en ? 'en' : messages === az ? 'az' : 'uk'} messages={messages} defaultLocale="en">
      <PartyDetails partyId="p-1" country="AZ" />
    </IntlProvider>,
  )

const button = (name: string | RegExp) => screen.getByRole('button', { name })
const input = (label: string) => screen.getByLabelText(new RegExp(`^${label}( \\*)?$`))
const type = (label: string, value: string) => fireEvent.change(input(label), { target: { value } })
const rows = (table: string) => within(screen.getByRole('table', { name: table })).getAllByRole('row').slice(1)
const row = (text: string) => screen.getByRole('cell', { name: text }).closest('tr')!
/** A table's buttons act on its chosen row. */
const choose = (text: string) => fireEvent.click(row(text))

afterEach(() => {
  cleanup()
  resetUnsavedChanges()
  vi.unstubAllGlobals()
})

describe('PartyDetails', () => {
  it('reads the party and lists its addresses and contact persons', async () => {
    const { reads } = stub()
    renderDetails()

    await screen.findByRole('table', { name: 'Addresses' })

    expect(reads).toEqual(['/api/parties/p-1'])
    expect(rows('Addresses').map((row) => row.textContent)).toEqual([
      'RegisteredNizami 10AZ1000 BakuAZYes',
      'DeliveryAnbar 2, Gate 3AZ5000 SumqayitAZ',
    ])
    expect(rows('Contact persons')[0].textContent).toContain('Aysel AliyevaBuyeraysel@example.com+994 12 555 01 01')
  })

  it('adds an address in the country of the partner and shows what the server answered', async () => {
    const added = { id: 'a-3', kind: 'billing' as const, line1: 'Port 1', line2: null, city: 'Baku', postalCode: 'AZ1001', country: 'AZ', isPrimary: true }
    const { writes } = stub({ after: { ...stored, addresses: [...stored.addresses, added] } })
    renderDetails()
    await screen.findByRole('table', { name: 'Addresses' })

    fireEvent.click(button('Add address'))
    expect(input('Country code \\(2 letters\\)')).toHaveProperty('value', 'AZ')
    type('Type', 'billing')
    type('Street and building', '  Port 1 ')
    type('City', 'Baku')
    type('Postal code', 'AZ1001')
    fireEvent.click(screen.getByLabelText('Primary address of this type'))
    fireEvent.click(button('Save'))

    await waitFor(() => expect(rows('Addresses')).toHaveLength(3))
    expect(writes).toEqual([
      {
        method: 'POST',
        url: '/api/parties/p-1/addresses',
        body: { kind: 'billing', line1: 'Port 1', line2: null, city: 'Baku', postalCode: 'AZ1001', country: 'AZ', isPrimary: true },
      },
    ])
    expect(screen.queryByRole('dialog')).toBeNull()
    expect(hasUnsavedChanges()).toBe(false)
  })

  it('edits an address with its stored values', async () => {
    const { writes } = stub()
    renderDetails()
    await screen.findByRole('table', { name: 'Addresses' })

    choose('Anbar 2, Gate 3')
    fireEvent.click(button(/^Edit Anbar 2/))
    type('City', 'Ganja')
    fireEvent.click(button('Save'))

    await waitFor(() => expect(screen.queryByRole('dialog')).toBeNull())
    expect(writes).toEqual([
      {
        method: 'PUT',
        url: '/api/parties/p-1/addresses/a-2',
        body: { kind: 'delivery', line1: 'Anbar 2', line2: 'Gate 3', city: 'Ganja', postalCode: 'AZ5000', country: 'AZ', isPrimary: false },
      },
    ])
  })

  it('adds and edits a contact person, sending an empty optional field as null', async () => {
    const { writes } = stub()
    renderDetails()
    await screen.findByRole('table', { name: 'Contact persons' })

    fireEvent.click(button('Add contact person'))
    type('Name', 'Rashad')
    fireEvent.click(button('Save'))
    await waitFor(() => expect(screen.queryByRole('dialog')).toBeNull())

    await screen.findByRole('cell', { name: 'Aysel Aliyeva' })
    choose('Aysel Aliyeva')
    fireEvent.click(button('Edit Aysel Aliyeva'))
    type('Email', '')
    fireEvent.click(button('Save'))
    await waitFor(() => expect(screen.queryByRole('dialog')).toBeNull())

    expect(writes).toEqual([
      { method: 'POST', url: '/api/parties/p-1/contacts', body: { name: 'Rashad', role: null, email: null, phone: null } },
      {
        method: 'PUT',
        url: '/api/parties/p-1/contacts/c-1',
        body: { name: 'Aysel Aliyeva', role: 'Buyer', email: null, phone: '+994 12 555 01 01' },
      },
    ])
  })

  it('words a refused contact in the app language, beside the field, and keeps what was typed', async () => {
    stub({
      write: () => json({ code: 'parties.contact_invalid', title: 'The contact is not valid.', errors: { '/email': ["'x' is not an email address."] } }, 400),
    })
    renderDetails(az)
    await screen.findByRole('table', { name: az['parties.contacts'] })

    fireEvent.click(button(az['parties.contact.add']))
    type(az['parties.name'], 'Rashad')
    type(az['parties.email'], 'x')
    fireEvent.click(button(az['record.save']))

    expect((await screen.findByRole('alert')).textContent).toBe(az['record.refusal.parties.contact_invalid'])
    expect(input(az['parties.email']).getAttribute('aria-invalid')).toBe('true')
    expect(screen.getByText(az['parties.email.invalid'])).toBeTruthy()
    expect(input(az['parties.name'])).toHaveProperty('value', 'Rashad')
  })

  it('says that the permission is missing when a write gets a bare 403', async () => {
    stub({ write: () => new Response(null, { status: 403 }) })
    renderDetails(uk)
    await screen.findByRole('table', { name: uk['parties.contacts'] })

    fireEvent.click(button(uk['parties.contact.add']))
    type(uk['parties.name'], 'Olha')
    fireEvent.click(button(uk['record.save']))

    expect((await screen.findByRole('alert')).textContent).toBe(uk['record.refusal.metadata.forbidden'])
  })

  it('asks before a changed dialog is thrown away', async () => {
    const { writes } = stub()
    renderDetails()
    await screen.findByRole('table', { name: 'Contact persons' })

    fireEvent.click(button('Add contact person'))
    type('Name', 'Rashad')
    expect(hasUnsavedChanges()).toBe(true)
    fireEvent.click(button('Cancel'))
    fireEvent.click(button('Stay'))
    expect(input('Name')).toHaveProperty('value', 'Rashad')

    fireEvent.click(button('Cancel'))
    fireEvent.click(button('Leave'))

    expect(screen.queryByRole('dialog')).toBeNull()
    expect(hasUnsavedChanges()).toBe(false)
    expect(writes).toEqual([])
  })

  it('deletes only after the question is confirmed', async () => {
    const { writes } = stub({ after: { ...stored, contacts: [] } })
    renderDetails()
    await screen.findByRole('table', { name: 'Contact persons' })
    choose('Aysel Aliyeva')

    fireEvent.click(button('Delete Aysel Aliyeva'))
    fireEvent.click(button('Cancel'))
    expect(writes).toEqual([])

    fireEvent.click(button('Delete Aysel Aliyeva'))
    fireEvent.click(within(screen.getByRole('alertdialog')).getByRole('button', { name: 'Delete' }))

    await screen.findByText('No contact persons yet.')
    expect(writes).toEqual([{ method: 'DELETE', url: '/api/parties/p-1/contacts/c-1', body: undefined }])
  })

  it('reads the party again after a refused delete', async () => {
    const { reads } = stub({ write: () => json({ code: 'parties.not_found', title: 'Not found.' }, 404) })
    renderDetails()
    await screen.findByRole('table', { name: 'Addresses' })

    choose('Nizami 10')
    fireEvent.click(button(/^Delete Nizami/))
    fireEvent.click(within(screen.getByRole('alertdialog')).getByRole('button', { name: 'Delete' }))

    expect((await screen.findByRole('alert')).textContent).toBe(en['record.refusal.parties.not_found'])
    await waitFor(() => expect(reads).toHaveLength(2))
  })

  it('takes no other change until the party is read again after a refused delete', async () => {
    let answer: (response: Response) => void = () => {}
    let reading = 0
    stub({
      write: () => json({ code: 'parties.not_found' }, 404),
      read: () => (reading++ === 0 ? json(stored) : new Promise<Response>((resolve) => (answer = resolve))),
    })
    renderDetails()
    await screen.findByRole('table', { name: 'Addresses' })

    choose('Nizami 10')
    fireEvent.click(button(/^Delete Nizami/))
    fireEvent.click(within(screen.getByRole('alertdialog')).getByRole('button', { name: 'Delete' }))
    await waitFor(() => expect(reading).toBe(2))
    choose('Aysel Aliyeva')

    expect(button('Add address')).toHaveProperty('disabled', true)
    expect(button('Edit Aysel Aliyeva')).toHaveProperty('disabled', true)
    answer(json(stored))
    await waitFor(() => expect(button('Add address')).toHaveProperty('disabled', false))
  })

  it('says so and offers to try again when that second read fails', async () => {
    let reading = 0
    stub({
      write: () => json({ code: 'parties.not_found' }, 404),
      read: () => (++reading === 2 ? json({ title: 'Server error', code: 'server.error' }, 500) : json(stored)),
    })
    renderDetails()
    await screen.findByRole('table', { name: 'Addresses' })

    choose('Nizami 10')
    fireEvent.click(button(/^Delete Nizami/))
    fireEvent.click(within(screen.getByRole('alertdialog')).getByRole('button', { name: 'Delete' }))

    await screen.findByText('Server error')
    expect(screen.getByRole('table', { name: 'Addresses' })).toBeTruthy()
    fireEvent.click(button('Try again'))
    await waitFor(() => expect(screen.queryByText('Server error')).toBeNull())
    expect(reading).toBe(3)
  })

  it.each([
    [
      'save',
      () => {
        fireEvent.click(button('Add contact person'))
        type('Name', 'Rashad')
        fireEvent.click(button('Save'))
      },
    ],
    [
      'delete',
      () => {
        choose('Aysel Aliyeva')
        fireEvent.click(button('Delete Aysel Aliyeva'))
        fireEvent.click(within(screen.getByRole('alertdialog')).getByRole('button', { name: 'Delete' }))
      },
    ],
  ])('clears the old read error after a later successful %s', async (_, change) => {
    let writing = 0
    let reading = 0
    stub({
      write: () => (++writing === 1 ? json({ code: 'parties.not_found' }, 404) : json({ ...stored, contacts: [] })),
      read: () => (++reading === 2 ? json({ title: 'Server error', code: 'server.error' }, 500) : json(stored)),
    })
    renderDetails()
    await screen.findByRole('table', { name: 'Addresses' })
    choose('Nizami 10')
    fireEvent.click(button(/^Delete Nizami/))
    fireEvent.click(within(screen.getByRole('alertdialog')).getByRole('button', { name: 'Delete' }))
    await screen.findByText('Server error')
    await waitFor(() => expect(button('Add contact person')).toHaveProperty('disabled', false))

    change()

    await screen.findByText('No contact persons yet.')
    expect(screen.queryByText('Server error')).toBeNull()
    expect(screen.queryByRole('button', { name: 'Try again' })).toBeNull()
  })

  it('edits and removes only a chosen row, and answers Ins, F2, Del and Enter in its own table', async () => {
    const { writes } = stub()
    renderDetails()
    await screen.findByRole('table', { name: 'Addresses' })
    const addresses = within(screen.getByRole('region', { name: 'Addresses' }))
    expect(addresses.getByRole('button', { name: 'Edit' }).getAttribute('aria-disabled')).toBe('true')
    expect(addresses.getByRole('button', { name: 'Delete' }).getAttribute('aria-disabled')).toBe('true')

    choose('Anbar 2, Gate 3')
    expect(row('Anbar 2, Gate 3').getAttribute('aria-current')).toBe('true')
    fireEvent.keyDown(row('Anbar 2, Gate 3'), { key: 'F2' })
    expect(input('City')).toHaveProperty('value', 'Sumqayit')
    fireEvent.click(button('Cancel'))

    fireEvent.keyDown(row('Nizami 10'), { key: 'Enter' })
    expect(input('City')).toHaveProperty('value', 'Baku')
    fireEvent.click(button('Cancel'))

    choose('Aysel Aliyeva')
    fireEvent.keyDown(row('Aysel Aliyeva'), { key: 'Delete' })
    expect(screen.getByRole('alertdialog').textContent).toContain('Aysel Aliyeva')
    fireEvent.click(within(screen.getByRole('alertdialog')).getByRole('button', { name: 'Cancel' }))

    fireEvent.keyDown(row('Aysel Aliyeva'), { key: 'Insert' })
    expect(input('Name')).toHaveProperty('value', '')
    expect(writes).toEqual([])
  })

  it('says in words why Edit and Delete are off, under their own table, and on a tap or a key (GH #820)', async () => {
    stub({ read: () => json({ addresses: [], contacts: stored.contacts }) })
    renderDetails()
    await screen.findByRole('table', { name: 'Contact persons' })
    const panel = (name: string) => screen.getByRole('region', { name })
    const line = (name: string) => panel(name).querySelector('.off-reasons')?.textContent ?? null
    const bubble = () => document.querySelector('.off-bubble')?.textContent ?? null
    expect(line('Addresses')).toBe('Add an address first: Edit, Delete.')
    expect(line('Contact persons')).toBe('Select a row first: Edit, Delete.')

    fireEvent.click(within(panel('Addresses')).getByRole('button', { name: 'Edit' }))
    expect(bubble()).toBe('Add an address first.')
    fireEvent.pointerDown(document.body)
    expect(bubble()).toBeNull()
    fireEvent.keyDown(within(panel('Contact persons')).getByRole('button', { name: 'Add contact person' }), { key: 'Delete' })
    expect(bubble()).toBe('Select a row first.')

    choose('Aysel Aliyeva')
    await waitFor(() => expect(line('Contact persons')).toBeNull())
  })

  it('offers to try again when the party cannot be read', async () => {
    let failures = 1
    stub({ read: () => (failures-- > 0 ? json({ title: 'Server error', code: 'server.error' }, 500) : json(stored)) })
    renderDetails()

    expect((await screen.findByRole('alert')).textContent).toBe('Server error')
    fireEvent.click(button('Try again'))

    await screen.findByRole('table', { name: 'Addresses' })
  })
})

describe('PartyDetails: the missing role', () => {
  const customer: PartyDetail = { ...stored, isCustomer: true, isSupplier: false }
  const both: PartyDetail = { ...stored, isCustomer: true, isSupplier: true }

  const show = (onRoleAdded: () => void) =>
    render(
      <IntlProvider locale="en" messages={en} defaultLocale="en">
        <PartyDetails partyId="p-1" country="AZ" onRoleAdded={onRoleAdded} />
      </IntlProvider>,
    )

  const confirm = () => within(screen.getByRole('alertdialog'))
  const offered = () => screen.queryByRole('button', { name: /^Add as / })

  it('clears the old read error after the role is added', async () => {
    let writing = 0
    let reading = 0
    stub({
      write: () => (++writing === 1 ? json({ code: 'parties.not_found' }, 404) : json(both)),
      read: () => (++reading === 2 ? json({ title: 'Server error', code: 'server.error' }, 500) : json(customer)),
    })
    show(() => {})
    await screen.findByRole('table', { name: 'Addresses' })
    choose('Nizami 10')
    fireEvent.click(button(/^Delete Nizami/))
    fireEvent.click(confirm().getByRole('button', { name: 'Delete' }))
    await screen.findByText('Server error')
    await waitFor(() => expect(button('Add contact person')).toHaveProperty('disabled', false))

    fireEvent.click(button(/^Add as /))
    fireEvent.click(confirm().getByRole('button', { name: /^Add as / }))

    await screen.findByRole('status')
    expect(screen.queryByText('Server error')).toBeNull()
    expect(screen.queryByRole('button', { name: 'Try again' })).toBeNull()
  })

  it.each([
    ['supplier', true, false],
    ['customer', false, true],
  ])('asks, adds the %s role and has the record read again', async (role, isCustomer, isSupplier) => {
    const { writes } = stub({ read: () => json({ ...stored, isCustomer, isSupplier }), after: both })
    const added = vi.fn()
    show(added)

    fireEvent.click(await screen.findByRole('button', { name: `Add as ${role}` }))
    expect(screen.getByRole('alertdialog').textContent).toContain('The role cannot be removed on screen.')
    expect(screen.getByRole('alertdialog').textContent).not.toContain('will be lost')
    expect(writes).toEqual([])
    fireEvent.click(confirm().getByRole('button', { name: `Add as ${role}` }))

    await waitFor(() => expect(added).toHaveBeenCalledTimes(1))
    expect(writes).toEqual([{ method: 'POST', url: '/api/parties/p-1/roles', body: { role } }])
    expect(offered()).toBeNull()
    expect(screen.getByRole('status').textContent).toContain(`${role === 'supplier' ? 'Suppliers' : 'Customers'}.`)
  })

  it('changes nothing when the question is cancelled', async () => {
    const { writes } = stub({ read: () => json(customer) })
    const added = vi.fn()
    show(added)

    fireEvent.click(await screen.findByRole('button', { name: 'Add as supplier' }))
    fireEvent.click(confirm().getByRole('button', { name: 'Cancel' }))

    expect(screen.queryByRole('alertdialog')).toBeNull()
    expect(writes).toEqual([])
    expect(added).not.toHaveBeenCalled()
  })

  it('offers nothing to a partner that has both roles', async () => {
    stub({ read: () => json(both) })
    show(vi.fn())

    await screen.findByRole('table', { name: 'Addresses' })

    expect(offered()).toBeNull()
  })

  it('shows a refused role and keeps offering it', async () => {
    stub({ read: () => json(customer), write: () => new Response(null, { status: 403 }) })
    const added = vi.fn()
    show(added)

    fireEvent.click(await screen.findByRole('button', { name: 'Add as supplier' }))
    fireEvent.click(confirm().getByRole('button', { name: 'Add as supplier' }))

    expect((await screen.findByRole('alert')).textContent).toBe(en['record.refusal.metadata.forbidden'])
    expect(offered()).not.toBeNull()
    expect(screen.queryByRole('status')).toBeNull()
    expect(added).not.toHaveBeenCalled()
  })
})
