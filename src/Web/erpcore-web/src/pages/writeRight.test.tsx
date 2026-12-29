import { cleanup, fireEvent, render, screen, within } from '@testing-library/react'
import { IntlProvider } from 'react-intl'
import { afterEach, describe, expect, it, vi } from 'vitest'
import az from '../locales/az.json'
import { SalesOrders } from '../documents/SalesOrders'
import { StockCounts } from '../inventory/StockCounts'
import { Warehouses } from '../inventory/Warehouses'
import type { CardType } from '../components/windows'
import { InWindows } from '../documents/testingWindows'
import { EntityPage } from './EntityPage'
import { RecordCard } from './RecordCard'

// A screen offers a write only with the right the server asks for (GH #943, GH #894): without it there is no button and no
// key for Create, Copy, Save, Add price or the deletion mark, and the product card's fields cannot be edited. The warehouse,
// stock count, partner and own-entity forms are locked the same way (GH #980).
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

const count = {
  id: 'c-1',
  warehouseId: 'w-1',
  status: 'draft',
  version: 1,
  number: null,
  documentDate: null,
  lines: [{ productId: 'p-1', countedQuantity: '3.0000' }],
}
const countRow = { id: 'c-1', warehouseId: 'w-1', status: 'draft', number: null, documentDate: null, createdAt: '2026-12-23T08:00:00Z', lineCount: 1 }
const party = {
  isCustomer: true,
  isSupplier: false,
  addresses: [{ id: 'a-1', kind: 'registered', line1: 'Nizami 10', line2: null, city: 'Bakı', postalCode: 'AZ1000', country: 'AZ', isPrimary: true }],
  contacts: [{ id: 't-1', name: 'Aysel', role: null, email: null, phone: null }],
}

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
      if (path === '/api/inventory/counts') return json(records.length ? [countRow] : [])
      if (path === '/api/inventory/counts/c-1') return json(count)
      if (path === '/api/parties/p-1') return json(party)
      if (path === '/api/sales/orders') return json([])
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
    show(
      <InWindows>
        <EntityPage entity={entity} />
      </InWindows>,
    )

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
    show(
      <InWindows>
        <EntityPage entity={entity} />
      </InWindows>,
    )

    fireEvent.click((await screen.findByText('Alma')).closest('tr')!)

    expect(named('journal.action.create')).not.toBeNull()
    expect(named('journal.action.copy')).not.toBeNull()
  })
})

it('offers no Create on an empty list without the right', async () => {
  session.permissions = without('catalog.write')
  stub([])
  show(
    <InWindows>
      <EntityPage entity="product" />
    </InWindows>,
  )

  await screen.findByText(say('records.empty'))

  expect(named('journal.action.create')).toBeNull()
  expect(screen.queryByText(say('records.empty.hint'))).toBeNull()
})

describe('the product card and catalog.write', () => {
  async function card() {
    show(
      <InWindows first={{ type: 'product', id: 'p-1' }}>
        <EntityPage entity="product" />
      </InWindows>,
    )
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
  show(
      <InWindows first={{ type: entity as CardType, id: 'p-1' }}>
        <EntityPage entity={entity} />
      </InWindows>,
    )

  await screen.findByRole('heading', { level: 2, name: 'Alma' })

  expect(named('journal.action.copy')).toBeNull()
})

describe.each([
  ['warehouses', <Warehouses key="w" />, 'Mərkəz'],
  ['stocktaking', <InWindows key="s"><StockCounts /></InWindows>, null],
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

// The whole name, with the key it may show: "Təsdiqlə" must not match "Təsdiqlə və bağla".
const button = (name: string) => screen.queryByRole('button', { name: new RegExp(`^${name}\\s*(Ins|F2|Del|Ctrl\\+Enter|Ctrl\\+S)?$`) })
const locked = (name: string) => screen.getByRole('textbox', { name }).matches(':disabled')

describe('the warehouse form and inventory.write', () => {
  async function open() {
    show(<Warehouses />)
    fireEvent.doubleClick((await screen.findByText('Mərkəz')).closest('tr')!)
    await screen.findByRole('heading', { level: 2, name: 'Mərkəz' })
  }

  it('is locked without it: no Save, no editable field, nothing sent', async () => {
    session.permissions = without('inventory.write')
    const writes = stub()
    await open()

    expect(locked(`${say('journal.column.code')} *`)).toBe(true)
    expect(locked(`${say('journal.column.name')} *`)).toBe(true)
    expect(screen.getByRole('checkbox', { name: say('warehouse.active') }).matches(':disabled')).toBe(true)
    expect(button(say('record.save'))).toBeNull()
    press('s', { code: 'KeyS', ctrlKey: true })
    await Promise.resolve()
    expect(writes).toEqual([])
    expect(button(say('product.close'))).not.toBeNull()
  })

  it('can be saved with it', async () => {
    session.permissions = ['inventory.write']
    stub()
    await open()

    expect(locked(`${say('journal.column.name')} *`)).toBe(false)
    expect(button(say('record.save'))).not.toBeNull()
  })
})

describe('a draft stock count and inventory.write', () => {
  async function open() {
    show(<InWindows><StockCounts /></InWindows>)
    fireEvent.doubleClick((await screen.findByRole('cell', { name: 'Mərkəz' })).closest('tr')!)
    await screen.findByRole('heading', { level: 2, name: say('nav.item.stocktaking') })
  }

  it('is locked without it: no Save, Post or Add, no editable line, no key for them', async () => {
    session.permissions = without('inventory.write')
    const writes = stub()
    await open()

    for (const key of ['form.action.postClose', 'form.action.save', 'journal.action.post', 'form.line.add', 'form.line.delete'] as const)
      expect(button(say(key)), key).toBeNull()
    expect(screen.queryByRole('textbox', { name: new RegExp(say('count.counted')) })).toBeNull()
    expect(screen.queryByRole('combobox', { name: new RegExp(say('form.line.product')) })).toBeNull()
    // It is still the draft it was: not shown as posted, with no book quantity or difference.
    // The list under the count's window has a draft of its own: the word that counts is the form's.
    const form = within(document.querySelector<HTMLElement>('.window-pane:not([hidden])')!)
    expect(form.getByText(say('sales.status.draft'))).toBeTruthy()
    expect(screen.queryByText(say('count.readonly'))).toBeNull()
    expect(screen.queryByRole('columnheader', { name: say('count.difference') })).toBeNull()
    expect(await screen.findByRole('cell', { name: /^3/ })).toBeTruthy()

    press('s', { code: 'KeyS', ctrlKey: true })
    press('Enter', { ctrlKey: true })
    press('Insert')
    await Promise.resolve()
    expect(writes).toEqual([])
    expect(screen.queryByRole('alertdialog')).toBeNull()

    // A document's Escape is taken from inside the page, not from the window itself.
    fireEvent.keyDown(document.body, { key: 'Escape' })
    expect(await screen.findByRole('cell', { name: 'Mərkəz' })).toBeTruthy()
  })

  it('can be edited and posted with it', async () => {
    session.permissions = ['inventory.write']
    stub()
    await open()

    for (const key of ['form.action.postClose', 'form.action.save', 'journal.action.post', 'form.line.add'] as const)
      expect(button(say(key)), key).not.toBeNull()
    expect(screen.getByRole('textbox', { name: new RegExp(say('count.counted')) }).matches(':disabled')).toBe(false)
  })
})

describe.each(['customer', 'supplier'])('the %s card, its addresses and contacts and parties.write', (entity) => {
  async function open() {
    show(
      <InWindows first={{ type: entity as CardType, id: 'p-1' }}>
        <EntityPage entity={entity} />
      </InWindows>,
    )
    await screen.findByRole('cell', { name: 'Nizami 10' })
    await screen.findByRole('cell', { name: 'Aysel' })
  }
  const role = () => screen.queryByRole('button', { name: say('parties.role.add.supplier') })

  it('is locked without it: no Save, Add, Edit, Delete or other role, by button, key or double click', async () => {
    session.permissions = without('parties.write')
    const writes = stub()
    await open()

    for (const name of ['Ad', 'Kod']) expect(locked(name)).toBe(true)
    for (const key of ['product.saveClose', 'record.save', 'parties.add', 'parties.edit', 'parties.delete'] as const)
      expect(button(say(key)), key).toBeNull()
    expect(screen.queryByRole('button', { name: new RegExp(say('parties.address.add')) })).toBeNull()
    expect(screen.queryByRole('button', { name: new RegExp(say('parties.contact.add')) })).toBeNull()
    expect(role()).toBeNull()

    for (const name of ['Nizami 10', 'Aysel']) {
      const row = screen.getByRole('cell', { name }).closest('tr')!
      fireEvent.click(row)
      for (const key of ['Insert', 'F2', 'Delete', 'Enter']) fireEvent.keyDown(row, { key })
      fireEvent.doubleClick(row)
    }
    press('s', { code: 'KeyS', ctrlKey: true })
    await Promise.resolve()
    expect(screen.queryByRole('dialog')).toBeNull()
    expect(screen.queryByRole('alertdialog')).toBeNull()
    expect(writes).toEqual([])
  })

  it('can be changed with it', async () => {
    session.permissions = ['parties.write']
    stub()
    await open()

    expect(locked('Ad')).toBe(false)
    expect(button(say('product.saveClose'))).not.toBeNull()
    expect(screen.getByRole('button', { name: say('parties.address.add') })).toBeTruthy()
    expect(screen.getByRole('button', { name: say('parties.contact.add') })).toBeTruthy()
    if (entity === 'customer') expect(role()).not.toBeNull()
    fireEvent.doubleClick(screen.getByRole('cell', { name: 'Nizami 10' }).closest('tr')!)
    expect(screen.getByRole('dialog')).toBeTruthy()
  })
})

describe('the record form of an own entity and metadata.records.write', () => {
  async function open() {
    show(<RecordCard entity="vehicle" id="p-1" onClose={() => {}} onCopy={() => {}} />)
    await screen.findByRole('textbox', { name: 'Ad' })
  }

  it('is locked without it: no Save and no editable field', async () => {
    session.permissions = without('metadata.records.write')
    stub()
    await open()

    for (const name of ['Ad', 'Kod']) expect(locked(name)).toBe(true)
    expect(button(say('record.save'))).toBeNull()
    expect(button(say('record.back'))).not.toBeNull()
  })

  it('can be saved with it', async () => {
    session.permissions = ['metadata.records.write']
    stub()
    await open()

    expect(locked('Ad')).toBe(false)
    expect(button(say('record.save'))).not.toBeNull()
  })
})

describe('the sales order journal and sales.write', () => {
  async function journal() {
    show(<InWindows><SalesOrders /></InWindows>)
    await screen.findByRole('toolbar')
  }

  it('offers no Create without it, by button or by key', async () => {
    session.permissions = ['sales.read']
    stub([])
    await journal()

    expect(named('journal.action.create')).toBeNull()
    press('Insert')
    await Promise.resolve()
    expect(screen.queryByRole('textbox', { name: new RegExp(say('form.field.customer')) })).toBeNull()
    expect(screen.getByRole('toolbar')).toBeTruthy()
  })

  it('offers it with it', async () => {
    session.permissions = ['sales.write']
    stub([])
    await journal()

    expect(named('journal.action.create')).not.toBeNull()
  })
})
