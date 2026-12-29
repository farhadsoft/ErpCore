import { act, cleanup, fireEvent, render, screen, waitFor } from '@testing-library/react'
import { IntlProvider } from 'react-intl'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import type { CardType } from '../components/windows'
import { InWindows } from '../documents/testingWindows'
import az from '../locales/az.json'
import { EntityPage } from './EntityPage'

// The narrower right of the cashier (ERPCO-787): parties.add_customer opens a new customer and nothing else. The form leaves
// out what only parties.write sets, and a saved customer is shown read-only.
const session = vi.hoisted(() => ({ permissions: [] as string[] }))
vi.mock('../auth/AuthProvider', () => ({
  useAuth: () => ({ user: { userId: 'u-1', email: 'a@example.com', tenantId: 't-a', permissions: session.permissions } }),
}))

const definition = (name: string) => ({
  name,
  label: { en: name },
  fields: [
    { name: 'code', type: 'string', label: { en: 'Code', az: 'Kod' } },
    { name: 'name', type: 'string', label: { en: 'Name', az: 'Ad' } },
    { name: 'creditLimit', type: 'money', label: { en: 'Credit limit', az: 'Kredit limiti' } },
    { name: 'group', type: 'string', hidden: true, label: { en: 'Group', az: 'Qrup' } },
  ],
})
const stored = { id: 'p-1', version: 1, data: { code: 'A-1', name: 'Alma', creditLimit: { amount: '100', currency: 'AZN' }, group: 'g-1' } }
const added = { id: 'p-2', version: 1, data: { code: 'A-2', name: 'Armud' } }
const party = { isCustomer: true, isSupplier: false, addresses: [], contacts: [] }

const json = (body: unknown, status = 200) =>
  new Response(JSON.stringify(body), { status, headers: { 'Content-Type': 'application/json' } })

const asked: string[] = []

// The group choice comes with the group list, after the card: nothing is absent for sure before it is read.
async function groupsRead() {
  await waitFor(() => expect(asked).toContain('/api/parties/groups'))
  await act(() => new Promise((resolve) => setTimeout(resolve, 0)))
}

function stub(rows: unknown[] = [stored]) {
  const posted: unknown[] = []
  asked.length = 0
  vi.stubGlobal(
    'fetch',
    vi.fn(async (input: RequestInfo | URL, init?: RequestInit) => {
      const path = new URL(String(input), 'http://localhost').pathname
      asked.push(path)
      if (init?.method === 'POST' && path === '/api/metadata/records/customer') {
        posted.push(JSON.parse(String(init.body)))
        return json(added, 201)
      }
      if ((init?.method ?? 'GET') !== 'GET') return json({}, 403)
      if (path.endsWith('/company/calendar')) return json({ timeZone: 'Asia/Baku', today: '2026-12-28' })
      const entity = /\/api\/metadata\/entities\/(\w+)$/.exec(path)
      if (entity) return json(definition(entity[1]))
      if (path === '/api/metadata/records/customer/p-1') return json(stored)
      if (path === '/api/metadata/records/customer/p-2') return json(added)
      if (path === '/api/parties/groups') return json([{ id: 'g-1', name: 'Alıcılar', parentId: null, version: 1 }])
      if (path === '/api/parties/p-1' || path === '/api/parties/p-2') return json(party)
      return json({ items: rows, nextCursor: null })
    }),
  )
  return posted
}

const say = (key: keyof typeof az) => az[key]
const named = (key: keyof typeof az) => screen.queryByRole('button', { name: new RegExp(`${say(key)}( Ins| F9| Del)?$`) })
const saveClose = () => screen.queryByRole('button', { name: new RegExp(say('product.saveClose')) })
const creditLimit = () => screen.queryByRole('textbox', { name: /Kredit limiti/ })
const groupChoice = () => screen.queryByRole('combobox', { name: /Qrup/ })

function show(entity: 'customer' | 'supplier', first?: { type: CardType; id: string | null; copyOf?: string }) {
  render(
    <IntlProvider locale="az" messages={az} defaultLocale="en">
      <InWindows first={first}>
        <EntityPage entity={entity} />
      </InWindows>
    </IntlProvider>,
  )
}

const cashier = ['parties.read', 'parties.add_customer']
const writer = ['parties.read', 'parties.write']

beforeEach(() => {
  session.permissions = cashier
})

afterEach(() => {
  cleanup()
  vi.unstubAllGlobals()
})

describe('parties.add_customer on the lists', () => {
  it('offers Create and Copy on customers', async () => {
    stub()
    show('customer')

    fireEvent.click((await screen.findByText('Alma')).closest('tr')!)

    expect(named('journal.action.create')).not.toBeNull()
    expect(named('journal.action.copy')).not.toBeNull()
  })

  it('offers Create on an empty customer list too', async () => {
    stub([])
    show('customer')

    expect(await screen.findByRole('button', { name: say('state.empty.create') })).toBeTruthy()
  })

  it('offers neither on suppliers', async () => {
    stub()
    show('supplier')

    fireEvent.click((await screen.findByText('Alma')).closest('tr')!)

    expect(named('journal.action.create')).toBeNull()
    expect(named('journal.action.copy')).toBeNull()
  })
})

describe('a new customer and parties.add_customer', () => {
  it('can be filled and saved, without credit limit, group or the words about addresses', async () => {
    stub()
    show('customer', { type: 'customer', id: null })

    const name = await screen.findByRole('textbox', { name: 'Ad' })
    await groupsRead()

    expect(name.matches(':disabled')).toBe(false)
    expect(saveClose()).not.toBeNull()
    expect(creditLimit()).toBeNull()
    expect(groupChoice()).toBeNull()
    expect(screen.queryByText(say('partner.saveFirst'))).toBeNull()
  })

  it('has them all with parties.write', async () => {
    session.permissions = writer
    stub()
    show('customer', { type: 'customer', id: null })

    await screen.findByRole('textbox', { name: 'Ad' })

    expect(creditLimit()).not.toBeNull()
    await waitFor(() => expect(groupChoice()).not.toBeNull())
    expect(screen.getByText(say('partner.saveFirst'))).toBeTruthy()
  })

  it('copied from one with a credit limit and a group sends neither, and is read-only once saved', async () => {
    const posted = stub()
    show('customer', { type: 'customer', id: null, copyOf: 'p-1' })

    const name = await screen.findByRole<HTMLInputElement>('textbox', { name: 'Ad' })
    fireEvent.change(name, { target: { value: 'Armud' } })
    fireEvent.click(screen.getByRole('button', { name: new RegExp(`^${say('record.save')}\\s*(Ctrl\\+S)?$`) }))

    await waitFor(() => expect(posted).toHaveLength(1))
    expect(posted[0]).toEqual({ data: expect.not.objectContaining({ creditLimit: expect.anything() }) })
    expect(posted[0]).toEqual({ data: expect.not.objectContaining({ group: expect.anything() }) })
    expect(posted[0]).toEqual({ data: expect.objectContaining({ name: 'Armud' }) })
    await waitFor(() => expect(screen.getByRole('textbox', { name: 'Ad' }).matches(':disabled')).toBe(true))
    expect(saveClose()).toBeNull()
  })
})

it('shows a saved customer read-only, its credit limit included, and still offers Copy', async () => {
  stub()
  show('customer', { type: 'customer', id: 'p-1' })

  await screen.findByRole('heading', { level: 2, name: 'Alma' })

  expect(screen.getByRole('textbox', { name: 'Ad' }).matches(':disabled')).toBe(true)
  expect(creditLimit()?.matches(':disabled')).toBe(true)
  expect(saveClose()).toBeNull()
  expect(named('journal.action.copy')).not.toBeNull()
})
