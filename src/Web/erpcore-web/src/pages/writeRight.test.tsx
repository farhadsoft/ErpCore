import { cleanup, fireEvent, render, screen } from '@testing-library/react'
import { IntlProvider } from 'react-intl'
import { afterEach, describe, expect, it, vi } from 'vitest'
import az from '../locales/az.json'
import { StockCounts } from '../inventory/StockCounts'
import { Warehouses } from '../inventory/Warehouses'
import { EntityPage } from './EntityPage'

// A screen offers a write only with the right the server asks for (GH #943, GH #894): without it there is no button and no
// key for Create, Copy, Save, Add price or the deletion mark, and the product card's fields cannot be edited.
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
  ],
})
const record = { id: 'p-1', version: 1, data: { code: 'A-1', name: 'Alma' } }
const list = { id: 'l-1', name: 'Pərakəndə', isDefault: true, currency: 'AZN' }

const json = (body: unknown, status = 200) =>
  new Response(JSON.stringify(body), { status, headers: { 'Content-Type': 'application/json' } })

function stub(records: unknown[] = [record]) {
  const writes: string[] = []
  vi.stubGlobal(
    'fetch',
    vi.fn(async (input: RequestInfo | URL, init?: RequestInit) => {
      const url = new URL(String(input), 'http://localhost')
      const path = url.pathname
      if ((init?.method ?? 'GET') !== 'GET') {
        writes.push(`${init?.method} ${path}`)
        return json({}, 403)
      }
      if (path.endsWith('/company/calendar')) return json({ timeZone: 'Asia/Baku', today: '2026-12-23' })
      const entity = /\/api\/metadata\/entities\/(\w+)$/.exec(path)
      if (entity) return json(definition(entity[1]))
      if (/\/api\/metadata\/records\/\w+\/p-1$/.test(path)) return json(record)
      if (path === '/api/catalog/price-lists') return json([list])
      if (path.endsWith('/price')) return json({ code: 'catalog.price_not_found' }, 404)
      if (path === '/api/inventory/warehouses') return json([{ id: 'w-1', code: 'W-1', name: 'Mərkəz', isActive: true }])
      if (path === '/api/catalog/vat-rates') return json([])
      if (path === '/api/inventory/counts') return json([])
      return json({ items: records, nextCursor: null })
    }),
  )
  return writes
}

const say = (key: keyof typeof az) => az[key]
const named = (key: keyof typeof az) => screen.queryByRole('button', { name: new RegExp(`${say(key)}( Ins| F9| Del)?$`) })
const press = (key: string, more: KeyboardEventInit = {}) => fireEvent.keyDown(window, { key, ...more })

function show(node: React.ReactElement) {
  render(
    <IntlProvider locale="az" messages={az} defaultLocale="en">
      {node}
    </IntlProvider>,
  )
}

afterEach(() => {
  cleanup()
  vi.unstubAllGlobals()
})

// The session holds every read right and the writes of every other module, never the one the screen needs.
const without = (permission: string) =>
  ['catalog.write', 'parties.write', 'inventory.write', 'metadata.records.write', 'catalog.read', 'inventory.read'].filter(
    (candidate) => candidate !== permission,
  )

const LISTS = [
  ['product', 'catalog.write'],
  ['customer', 'parties.write'],
  ['supplier', 'parties.write'],
  ['vehicle', 'metadata.records.write'],
] as const

describe.each(LISTS)('the %s list and the write right %s', (entity, permission) => {
  it('offers no Create, Copy or deletion mark without it, by button or by key', async () => {
    session.permissions = without(permission)
    stub()
    show(<EntityPage entity={entity} />)

    fireEvent.click((await screen.findByText('Alma')).closest('tr')!)

    expect(named('journal.action.create')).toBeNull()
    expect(named('journal.action.copy')).toBeNull()
    expect(named('journal.action.markDeleted')).toBeNull()
    expect(named('journal.action.open')).not.toBeNull()

    press('Insert')
    press('F9')
    press('Delete')
    await Promise.resolve()
    expect(screen.queryByRole('textbox', { name: 'Ad' })).toBeNull()
    expect(screen.queryByRole('alertdialog')).toBeNull()
  })

  it('offers them with it', async () => {
    session.permissions = [permission]
    stub()
    show(<EntityPage entity={entity} />)

    fireEvent.click((await screen.findByText('Alma')).closest('tr')!)

    expect(named('journal.action.create')).not.toBeNull()
    expect(named('journal.action.copy')).not.toBeNull()
  })
})

it('offers no Create on an empty list without the right', async () => {
  session.permissions = without('catalog.write')
  stub([])
  show(<EntityPage entity="product" />)

  await screen.findByText(say('records.empty'))

  expect(named('journal.action.create')).toBeNull()
  expect(screen.queryByText(say('records.empty.hint'))).toBeNull()
})

describe('the product card and catalog.write', () => {
  async function card() {
    show(<EntityPage entity="product" initialRecordId="p-1" />)
    await screen.findByRole('heading', { level: 2, name: 'Alma' })
    // The price list is read after the card: without it there is no Add price for anyone.
    await screen.findByText(say('product.price.none'))
  }

  it('is read-only without it: locked fields, no Save, Copy or Add price, and no key for them', async () => {
    session.permissions = without('catalog.write')
    const writes = stub()
    await card()

    for (const name of ['Ad', 'Kod']) expect(screen.getByRole('textbox', { name }).matches(':disabled')).toBe(true)
    expect(named('record.save')).toBeNull()
    expect(screen.queryByRole('button', { name: new RegExp(say('product.saveClose')) })).toBeNull()
    expect(named('journal.action.copy')).toBeNull()
    expect(screen.queryByRole('button', { name: new RegExp(say('product.price.add')) })).toBeNull()

    press('s', { code: 'KeyS', ctrlKey: true })
    press('Enter', { ctrlKey: true })
    press('F9')
    press('Insert')
    await Promise.resolve()
    expect(writes).toEqual([])
    expect(screen.queryByRole('dialog')).toBeNull()
    expect(screen.getByRole('heading', { level: 2, name: 'Alma' })).toBeTruthy()

    // Close still works.
    press('Escape')
    expect(await screen.findByRole('toolbar')).toBeTruthy()
  })

  it('can be edited with it, and offers Add price with catalog.prices.post too', async () => {
    session.permissions = ['catalog.write', 'catalog.prices.post']
    stub()
    await card()

    expect(screen.getByRole('textbox', { name: 'Ad' }).matches(':disabled')).toBe(false)
    expect(named('journal.action.copy')).not.toBeNull()
    expect(screen.getByRole('button', { name: new RegExp(say('product.saveClose')) })).toBeTruthy()
    expect(screen.getByRole('button', { name: new RegExp(say('product.price.add')) })).toBeTruthy()
  })

  it('edits the card with catalog.write alone but offers no Add price and no key for it', async () => {
    session.permissions = ['catalog.write']
    const writes = stub()
    await card()

    expect(screen.getByRole('textbox', { name: 'Ad' }).matches(':disabled')).toBe(false)
    expect(screen.getByRole('button', { name: new RegExp(say('product.saveClose')) })).toBeTruthy()
    expect(screen.queryByRole('button', { name: new RegExp(say('product.price.add')) })).toBeNull()

    press('Insert')
    await Promise.resolve()
    expect(screen.queryByRole('dialog')).toBeNull()
    expect(writes).toEqual([])
  })
})

it.each(['customer', 'supplier'])('offers no Copy on the %s card without parties.write', async (entity) => {
  session.permissions = without('parties.write')
  stub()
  show(<EntityPage entity={entity} initialRecordId="p-1" />)

  await screen.findByRole('heading', { level: 2, name: 'Alma' })

  expect(named('journal.action.copy')).toBeNull()
})

describe.each([
  ['warehouses', <Warehouses key="w" />, 'Mərkəz'],
  ['stocktaking', <StockCounts key="s" />, null],
] as const)('the %s journal and inventory.write', (_, node, row) => {
  async function journal() {
    show(node)
    if (row) await screen.findByText(row)
    else await screen.findByRole('toolbar')
  }

  it('offers no Create without it, by button or by key', async () => {
    session.permissions = without('inventory.write')
    stub([])
    await journal()

    expect(named('journal.action.create')).toBeNull()
    press('Insert')
    await Promise.resolve()
    expect(screen.queryByRole('textbox')).toBeNull()
  })

  it('offers it with it', async () => {
    session.permissions = ['inventory.write']
    stub([])
    await journal()

    expect(named('journal.action.create')).not.toBeNull()
  })
})
