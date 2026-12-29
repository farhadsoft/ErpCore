// @vitest-environment jsdom
import { cleanup, fireEvent, screen, waitFor, within } from '@testing-library/react'
import { useState } from 'react'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { ReferenceSelect } from './ReferenceSelect'
import type { StockAt } from './stockColumn'
import { json, stubApi, wrap } from './testing'

const api = vi.hoisted(() => ({ listRecords: vi.fn() }))
const session = vi.hoisted(() => ({ user: {} as Record<string, unknown> }))

vi.mock('../auth/AuthProvider', () => ({ useAuth: () => ({ user: session.user }) }))
vi.mock('../metadata/references', () => ({
  getDefinitionCached: async () => ({
    name: 'product',
    label: { en: 'Product' },
    fields: [
      { name: 'code', type: 'string', label: { en: 'Code', az: 'Kod' } },
      { name: 'name', type: 'string', label: { en: 'Name', az: 'Ad' } },
      { name: 'kind', type: 'enum', label: { en: 'Kind', az: 'Növ' }, options: [{ value: 'goods', label: { az: 'Mal' } }] },
      { name: 'unit', type: 'enum', label: { en: 'Unit', az: 'Vahid' }, options: [{ value: 'C62', label: { az: 'Ədəd' } }] },
    ],
  }),
}))
vi.mock('../metadata/api', async (original) => ({ ...(await original<object>()), ...api }))

const record = (id: string, code: string, name: string, kind = 'goods') => ({ id, version: 1, data: { code, name, kind, unit: 'C62' } })
const stock = (productId: string, warehouseId: string, quantity: string) => ({ productId, warehouseId, quantity })

const admin = { userId: 'u-1', tenantId: 't-a', permissions: ['*'] }

let requests: ReturnType<typeof stubApi>

beforeEach(() => {
  localStorage.clear()
  session.user = admin
  api.listRecords.mockResolvedValue({
    items: [record('p-1', 'YF-001', 'Yağ filtri'), record('p-2', 'MY-200', 'Yağ'), record('p-3', 'XD-1', 'Yağ dəyişmə', 'service')],
    nextCursor: null,
  })
  requests = stubApi({
    'GET /api/inventory/warehouses': () =>
      json(200, [
        { id: 'w-1', name: 'Əsas anbar' },
        { id: 'w-2', name: 'Mağaza' },
        { id: 'w-3', name: 'Filial' },
      ]),
    'GET /api/inventory/stock': () =>
      json(200, [stock('p-1', 'w-1', '24.000'), stock('p-1', 'w-2', '4.000'), stock('p-1', 'w-3', '96.000')]),
  })
})

afterEach(() => {
  cleanup()
  vi.clearAllMocks()
  vi.unstubAllGlobals()
})

function Field({ at }: { at: StockAt }) {
  const [value, setValue] = useState({ id: '', label: '' })
  return (
    <ReferenceSelect
      entity="product"
      forLine
      stockAt={at}
      ariaLabel="Məhsul"
      value={value.id}
      label={value.label}
      onChange={(id, label) => setValue({ id, label })}
    />
  )
}

function open(at: StockAt = { warehouseId: 'w-1' }) {
  wrap(<Field at={at} />)
  return screen.getByRole('combobox', { name: 'Məhsul' }) as HTMLInputElement
}

async function type(field: HTMLInputElement) {
  fireEvent.change(field, { target: { value: 'yağ' } })
  const list = await screen.findByRole('listbox', { name: 'Məhsul' })
  await within(list).findByText('Yağ filtri')
  return list
}

const tick = () => screen.getByRole('checkbox', { name: 'Qalığı göstər' }) as HTMLInputElement
const stockReads = () => requests.sent('GET', '/api/inventory/stock')
const cells = (list: HTMLElement) =>
  within(list)
    .getAllByRole('option')
    .map((option) => option.querySelector('.stock-cell')?.textContent)
const head = (list: HTMLElement) => Array.from(list.parentElement!.querySelector('.picker-head')!.children, (cell) => cell.textContent)

describe('"Show stock" on a product choice (decision 177)', () => {
  it('is off the first time: no column and nothing read', async () => {
    const list = await type(open())

    expect(tick().checked).toBe(false)
    expect(list.querySelector('.stock-cell')).toBeNull()
    expect(head(list)).toEqual(['Kod', 'Ad', 'Vahid'])
    expect(stockReads()).toHaveLength(0)
  })

  it('adds the warehouse column with one read for the page, and remembers the tick for the user', async () => {
    const list = await type(open())
    fireEvent.click(screen.getByText('Qalığı göstər'))

    await waitFor(() => expect(cells(list)).toEqual(['24', 'yoxdur', 'Xidmət']))
    expect(head(list)).toEqual(['Kod', 'Ad', 'Vahid', 'Əsas anbar', 'Digər anbarlar'])
    expect(stockReads()).toHaveLength(1)
    // A service is not asked about.
    expect(stockReads()[0].query.getAll('productId')).toEqual(['p-1', 'p-2'])
    expect(localStorage.getItem('erpcore.showStock.u-1')).toBe('1')
    expect(tick().checked).toBe(true)
  })

  it('opens the other warehouses on the row, most first, without choosing the product', async () => {
    localStorage.setItem('erpcore.showStock.u-1', '1')
    const field = open()
    const list = await type(field)
    await waitFor(() => expect(cells(list)[0]).toBe('24'))

    fireEvent.click(within(list).getByRole('button', { name: 'Digər anbarlar: Yağ filtri', hidden: true }))

    const opened = list.querySelector('.stock-detail')!
    expect(Array.from(opened.children, (line) => line.textContent)).toEqual(['Filial96', 'Mağaza4'])
    expect(field.value).toBe('yağ')

    // → on the highlighted row, with the caret at the end, closes it again. "Yağ" is the second row's whole
    // name, so the highlight starts there (ERPCO-752): one ↑ goes to the opened row.
    fireEvent.keyDown(field, { key: 'ArrowUp' })
    field.setSelectionRange(3, 3)
    fireEvent.keyDown(field, { key: 'ArrowRight' })
    expect(list.querySelector('.stock-detail')).toBeNull()
  })

  it('says what the line holds when the warehouse has less', async () => {
    localStorage.setItem('erpcore.showStock.u-1', '1')
    const list = await type(open({ warehouseId: 'w-2', needed: '10' }))

    await waitFor(() => expect(cells(list)[0]).toBe('4 · çatmır'))
    expect(screen.getByText('Sətirdəki miqdar: 10')).toBeTruthy()
  })

  it('compares a quantity typed with a comma', async () => {
    localStorage.setItem('erpcore.showStock.u-1', '1')
    const list = await type(open({ warehouseId: 'w-1', needed: '24,5' }))

    await waitFor(() => expect(cells(list)[0]).toBe('24 · çatmır'))
  })

  it('takes a comma quantity below the stock as enough', async () => {
    localStorage.setItem('erpcore.showStock.u-1', '1')
    const list = await type(open({ warehouseId: 'w-1', needed: '23,5' }))

    await waitFor(() => expect(cells(list)[0]).toBe('24'))
  })

  it('reads the warehouse names once, not again for each search', async () => {
    localStorage.setItem('erpcore.showStock.u-1', '1')
    const field = open()
    const list = await type(field)
    await waitFor(() => expect(head(list)[3]).toBe('Əsas anbar'))
    api.listRecords.mockResolvedValue({ items: [record('p-2', 'MY-200', 'Yağ')], nextCursor: null })

    fireEvent.change(field, { target: { value: 'yağ m' } })
    await waitFor(() => expect(stockReads()).toHaveLength(2))

    expect(requests.sent('GET', '/api/inventory/warehouses')).toHaveLength(1)
  })

  it('asks for a warehouse and reads nothing without one', async () => {
    localStorage.setItem('erpcore.showStock.u-1', '1')
    const list = await type(open({ warehouseId: '' }))

    expect(screen.getByText('Qalığı görmək üçün anbar seçin.')).toBeTruthy()
    expect(list.querySelector('.stock-cell')).toBeNull()
    expect(stockReads()).toHaveLength(0)
  })

  it('totals all warehouses where the document has no one warehouse', async () => {
    localStorage.setItem('erpcore.showStock.u-1', '1')
    const list = await type(open({ warehouseId: null }))

    await waitFor(() => expect(cells(list)[0]).toBe('124'))
    expect(head(list)).toEqual(['Kod', 'Ad', 'Vahid', 'Bütün anbarlar', 'Anbar üzrə'])
  })

  it('totals only their own warehouses for a member limited to some', async () => {
    localStorage.setItem('erpcore.showStock.u-1', '1')
    session.user = { ...admin, restrictLocations: true, warehouseIds: ['w-1', 'w-2'] }
    const list = await type(open({ warehouseId: null }))

    await waitFor(() => expect(cells(list)[0]).toBe('28'))
    expect(head(list)[3]).toBe('Anbarlarım')
  })

  it('has the same tick and column in the selection window', async () => {
    const field = open()
    fireEvent.keyDown(field, { key: 'F4' })
    const dialog = await screen.findByRole('dialog', { name: 'Məhsul: seçim' })
    await within(dialog).findByRole('row', { name: /Yağ filtri/ })
    expect(stockReads()).toHaveLength(0)

    // Neither a press on the box nor on its words takes the cursor out of the search box.
    const box = within(dialog).getByRole('checkbox', { name: 'Qalığı göstər' })
    expect(fireEvent.mouseDown(box)).toBe(false)
    expect(fireEvent.mouseDown(within(dialog).getByText('Qalığı göstər'))).toBe(false)
    expect(fireEvent.click(within(dialog).getByText('Qalığı göstər'))).toBe(false)

    await waitFor(() =>
      expect(within(dialog).getByRole('row', { name: /Yağ filtri/ }).querySelector('.stock-cell')!.textContent).toBe('24'),
    )
    expect(within(dialog).getAllByRole('columnheader').map((cell) => cell.textContent)).toEqual([
      'Kod',
      'Ad',
      'Vahid',
      'Əsas anbar',
      'Digər anbarlar',
    ])
    fireEvent.click(within(dialog).getByRole('button', { name: 'Digər anbarlar: Yağ filtri' }))
    expect(within(dialog).getByText('Filial')).toBeTruthy()
    expect(screen.getByRole('dialog', { name: 'Məhsul: seçim' })).toBeTruthy()
  })

  it('offers no tick without the right to see stock', async () => {
    localStorage.setItem('erpcore.showStock.u-1', '1')
    session.user = { userId: 'u-1', tenantId: 't-a', permissions: ['sales.write'] }
    const list = await type(open())

    expect(screen.queryByRole('checkbox', { name: 'Qalığı göstər' })).toBeNull()
    expect(list.querySelector('.stock-cell')).toBeNull()
    expect(stockReads()).toHaveLength(0)
  })

  it('shows a dash and still lets the product be chosen when the read fails', async () => {
    localStorage.setItem('erpcore.showStock.u-1', '1')
    requests = stubApi({ 'GET /api/inventory/stock': () => json(500, { title: 'Down' }) })
    const field = open()
    const list = await type(field)

    await waitFor(() => expect(cells(list)[0]).toBe('—'))
    fireEvent.click(within(list).getByText('Yağ filtri'))
    expect(field.value).toBe('Yağ filtri')
  })

  it('names the unit of every number in the other warehouses on a phone', async () => {
    vi.stubGlobal('matchMedia', (query: string) => ({
      matches: query === 'screen and (max-width: 600px)',
      addEventListener: () => undefined,
      removeEventListener: () => undefined,
    }))
    localStorage.setItem('erpcore.showStock.u-1', '1')
    fireEvent.click(open())
    const dialog = await screen.findByRole('dialog', { name: 'Məhsul: seçim' })
    fireEvent.click(await within(dialog).findByRole('button', { name: 'Digər anbarlar: Yağ filtri' }))

    // The button is there before the stock is read, so the lines may come after the press.
    await waitFor(() =>
      expect(Array.from(dialog.querySelector('.stock-detail')!.children, (line) => line.textContent)).toEqual([
        'Filial96 Ədəd',
        'Mağaza4 Ədəd',
      ]),
    )
  })

  it('opens the selection window on a tap on a phone, which has no room for a list under the field', async () => {
    vi.stubGlobal('matchMedia', (query: string) => ({
      matches: query === 'screen and (max-width: 600px)',
      addEventListener: () => undefined,
      removeEventListener: () => undefined,
    }))
    const field = open()
    fireEvent.click(field)

    expect(await screen.findByRole('dialog', { name: 'Məhsul: seçim' })).toBeTruthy()
  })
})
