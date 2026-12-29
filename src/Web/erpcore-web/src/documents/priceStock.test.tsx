// @vitest-environment jsdom
import { cleanup, fireEvent, screen, waitFor, within } from '@testing-library/react'
import { useState } from 'react'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { RecordList } from '../components/RecordList'
import type { EntityDefinition } from '../metadata/types'
import { DocumentLines } from './DocumentLines'
import { blankLine } from './draft'
import { ReferenceSelect } from './ReferenceSelect'
import { json, stubApi, wrap } from './testing'

const api = vi.hoisted(() => ({ listRecords: vi.fn() }))
const session = vi.hoisted(() => ({ user: {} as Record<string, unknown> }))

const product = vi.hoisted(
  (): EntityDefinition => ({
    name: 'product',
    label: { en: 'Product' },
    fields: [
      { name: 'code', type: 'string', label: { en: 'Code', az: 'Kod' } },
      { name: 'name', type: 'string', label: { en: 'Name', az: 'Ad' } },
      { name: 'unit', type: 'enum', label: { en: 'Unit', az: 'Vahid' }, options: [{ value: 'C62', label: { en: 'pc', az: 'Ədəd' } }] },
      { name: 'isActive', type: 'boolean', label: { en: 'Active', az: 'Aktiv' } },
    ],
  }),
)

vi.mock('../auth/AuthProvider', () => ({ useAuth: () => ({ user: session.user }) }))
vi.mock('../metadata/references', () => ({
  getDefinitionCached: async () => product,
  loadReferenceLabels: async () => ({}),
}))
vi.mock('../metadata/api', async (original) => ({ ...(await original<object>()), ...api }))

const record = (id: string, code: string, name: string, kind = 'goods') => ({
  id,
  version: 1,
  data: { code, name, kind, unit: 'C62', isActive: true },
})

const admin = { userId: 'u-1', tenantId: 't-a', permissions: ['*'] }
const PRICES = '/api/sales/price-lists/L-1/prices'

const priced = (vatPayer: boolean) =>
  json(200, {
    currency: 'AZN',
    vatPayer,
    prices: [
      { productId: 'p-1', unitPrice: '3.8', priceWithVat: vatPayer ? '4.48' : null },
      { productId: 'p-3', unitPrice: '5', priceWithVat: vatPayer ? '5.9' : null },
    ],
  })

let requests: ReturnType<typeof stubApi>
let payer: boolean

beforeEach(() => {
  localStorage.clear()
  payer = true
  session.user = admin
  api.listRecords.mockResolvedValue({
    items: [record('p-1', 'YAG-1', 'Yağ'), record('p-2', 'QND-1', 'Qənd'), record('p-3', 'XD-1', 'Çatdırılma', 'service')],
    nextCursor: null,
  })
  requests = stubApi({
    [`GET ${PRICES}`]: () => priced(payer),
    'GET /api/sales/price-lists': () => json(200, [{ id: 'L-1', name: 'Satış', isDefault: true, currency: 'AZN' }]),
    'GET /api/inventory/stock': () => json(200, [{ productId: 'p-1', warehouseId: 'w-1', quantity: '12.000' }]),
  })
})

afterEach(() => {
  cleanup()
  vi.clearAllMocks()
  vi.unstubAllGlobals()
})

function Field() {
  const [value, setValue] = useState({ id: '', label: '' })
  return (
    <ReferenceSelect
      entity="product"
      forLine
      stockAt={{ warehouseId: 'w-1', always: true }}
      priceAt={{ listId: 'L-1', on: '2026-12-28' }}
      ariaLabel="Məhsul"
      value={value.id}
      label={value.label}
      onChange={(id, label) => setValue({ id, label })}
    />
  )
}

async function type() {
  wrap(<Field />)
  const field = screen.getByRole('combobox', { name: 'Məhsul' })
  fireEvent.change(field, { target: { value: 'a' } })
  const list = await screen.findByRole('listbox', { name: 'Məhsul' })
  await within(list).findByText('Qənd')
  return list
}

const column = (list: HTMLElement, at: number) =>
  within(list)
    .getAllByRole('option')
    .map((option) => option.querySelectorAll('.stock-cell')[at]?.textContent?.replace(/\s/g, ' '))
const head = (list: HTMLElement) => Array.from(list.parentElement!.querySelector('.picker-head')!.children, (cell) => cell.textContent)

describe('price and stock in the product choice of a sale (ERPCO-808)', () => {
  it('shows both without a tick box, with one read of each for the page', async () => {
    const list = await type()

    await waitFor(() => expect(column(list, 1)).toEqual(['12', 'yoxdur', 'Xidmət']))
    await waitFor(() => expect(column(list, 0)).toEqual(['4,48 ₼', 'qiymət yoxdur', '5,90 ₼']))
    expect(head(list)).toEqual(['Kod', 'Ad', 'Vahid', 'Qiymət, ƏDV ilə', 'Əsas anbar', 'Digər anbarlar'])
    expect(screen.queryByRole('checkbox')).toBeNull()

    const [read] = requests.sent('GET', PRICES)
    expect(requests.sent('GET', PRICES)).toHaveLength(1)
    expect(read.query.getAll('productId')).toEqual(['p-1', 'p-2', 'p-3'])
    expect(read.query.get('on')).toBe('2026-12-28')
    expect(requests.sent('GET', '/api/inventory/stock')).toHaveLength(1)
  })

  it('speaks of no VAT where the company is not a payer', async () => {
    payer = false
    const list = await type()

    await waitFor(() => expect(column(list, 0)[0]).toBe('3,80 ₼'))
    expect(head(list)[3]).toBe('Qiymət')
  })

  it('shows a dash, never the price without VAT, where a payer’s price has no price with VAT', async () => {
    requests = stubApi({
      [`GET ${PRICES}`]: () =>
        json(200, { currency: 'AZN', vatPayer: true, prices: [{ productId: 'p-1', unitPrice: '3.8', priceWithVat: null }] }),
      'GET /api/inventory/stock': () => json(200, []),
    })
    const list = await type()

    await waitFor(() => expect(column(list, 0)).toEqual(['—', 'qiymət yoxdur', 'qiymət yoxdur']))
  })

  it('has both columns in the selection window', async () => {
    wrap(<Field />)
    fireEvent.keyDown(screen.getByRole('combobox', { name: 'Məhsul' }), { key: 'F4' })
    const dialog = await screen.findByRole('dialog', { name: 'Məhsul: seçim' })

    const row = await within(dialog).findByRole('row', { name: /Yağ/ })
    await waitFor(() => expect(row.querySelector('.price-cell')!.textContent!.replace(/\s/g, ' ')).toBe('4,48 ₼'))
    await waitFor(() => expect(row.querySelector('.stock-cell')!.textContent).toBe('12'))
    expect(within(dialog).queryByRole('checkbox')).toBeNull()
  })

  it('reads no price for a user who may not write sales documents', async () => {
    session.user = { userId: 'u-1', tenantId: 't-a', permissions: ['inventory.read'] }
    const list = await type()

    await waitFor(() => expect(column(list, 0)[0]).toBe('12'))
    expect(requests.sent('GET', PRICES)).toHaveLength(0)
  })

  it('is what a line of a sale document offers', async () => {
    wrap(
      <DocumentLines
        lines={[blankLine()]}
        amounts={() => null}
        totals={null}
        currency="AZN"
        readOnly={false}
        onChange={() => {}}
        stockWarehouseId="w-1"
        priceAt={{ listId: 'L-1', on: '2026-12-28' }}
      />,
    )
    const field = screen.getByRole('combobox', { name: /1$/ })
    fireEvent.change(field, { target: { value: 'a' } })
    const list = await screen.findByRole('listbox')

    await waitFor(() => expect(column(list, 0)[0]).toBe('4,48 ₼'))
    await waitFor(() => expect(column(list, 1)[0]).toBe('12'))
  })
})

describe('price and stock in the product list (ERPCO-808)', () => {
  const list = (definition: EntityDefinition = product) =>
    wrap(
      <RecordList definition={definition} onOpen={() => {}} toolbar={() => null} selectedId={null} onSelect={() => {}} locale="az" />,
    )
  const heads = () => screen.getAllByRole('columnheader').map((cell) => cell.textContent)
  const row = (name: string) =>
    Array.from(screen.getByText(name).closest('tr')!.querySelectorAll('td'), (cell) => cell.textContent!.replace(/\s/g, ' '))

  it('adds the price of the default list and the stock of the own shop, before "Active"', async () => {
    session.user = { ...admin, restrictLocations: true, warehouseIds: ['w-1'] }
    list()

    await waitFor(() => expect(row('Yağ')).toEqual(['YAG-1', 'Yağ', 'Ədəd', '4,48 ₼', '12', '✓']))
    expect(heads()).toEqual(['Kod', 'Ad', 'Vahid', 'Qiymət, ƏDV ilə', 'Anbarda · Əsas anbar', 'Aktiv'])
    expect(screen.getByText('Qiymət: “Satış” qiymət növü, bu gün.')).toBeTruthy()
    expect(requests.sent('GET', PRICES)).toHaveLength(1)
    expect(requests.sent('GET', '/api/inventory/stock')).toHaveLength(1)
  })

  it('adds up all warehouses, and says so, for a user with no shop of their own', async () => {
    list()

    await screen.findByText('Yağ')
    await waitFor(() => expect(heads()).toContain('Anbarda · Bütün anbarlar'))
  })

  it('has no stock column without the right to see stock, and no price column without the right to sell', async () => {
    session.user = { userId: 'u-1', tenantId: 't-a', permissions: ['catalog.read'] }
    list()

    await screen.findByText('Yağ')
    expect(heads()).toEqual(['Kod', 'Ad', 'Vahid', 'Aktiv'])
    expect(requests.sent('GET', PRICES)).toHaveLength(0)
    expect(requests.sent('GET', '/api/inventory/stock')).toHaveLength(0)
  })

  it('adds nothing to the list of anything but products', async () => {
    list({ ...product, name: 'customer' })

    await screen.findByText('Yağ')
    expect(heads()).toEqual(['Kod', 'Ad', 'Vahid', 'Aktiv'])
    expect(requests.sent('GET', '/api/sales/price-lists')).toHaveLength(0)
    expect(requests.sent('GET', '/api/inventory/stock')).toHaveLength(0)
  })
})
