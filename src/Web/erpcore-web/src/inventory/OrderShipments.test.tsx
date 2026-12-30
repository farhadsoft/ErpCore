import { cleanup, fireEvent, screen, waitFor, within } from '@testing-library/react'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { json, stubApi, wrap } from '../documents/testing'
import { OrderLink } from './OrderLink'
import { OrderShipments } from './OrderShipments'

/* The warehouse's list of customer orders that wait for goods (plan H, H1w). */

const signedIn = vi.hoisted(() => ({ permissions: [] as string[] }))
vi.mock('../auth/AuthProvider', () => ({
  useAuth: () => ({ user: { userId: 'u-1', permissions: signedIn.permissions } }),
}))
vi.mock('../metadata/useRecordNames', () => ({
  useRecordNames: () => ({}),
  useRecordSummaries: () => ({ 'p-1': { name: 'Süd', code: 'K-001', unit: 'PCE' } }),
}))

beforeEach(() => {
  signedIn.permissions = ['sales.order_transfer', 'inventory.read']
})
afterEach(() => {
  cleanup()
  vi.unstubAllGlobals()
})

const goods = (productName: string, moved: string, inTransit: string, leftToSend: string, productId = 'p-1') => ({
  productId,
  productName,
  quantity: '10',
  moved,
  inTransit,
  leftToSend,
})
const first = { id: 'o-2', number: 'ZAM/2026/0045', warehouseId: 'w-shop', orderDate: '2026-12-26', lines: [goods('Süd', '0', '0', '10')] }
const second = {
  id: 'o-1',
  number: 'ZAM/2026/0044',
  warehouseId: 'w-far',
  orderDate: '2026-12-25',
  lines: [goods('Çörək', '3', '2', '5'), goods('Yağ', '0', '0', '10', 'p-2')],
}

const SEND = '/api/sales/orders/o-2/transfer'

function api(orders: () => object[] = () => [first, second], answers: Record<string, () => Response> = {}) {
  return stubApi({
    'GET /api/sales/orders/transferable': () => json(200, orders()),
    'GET /api/inventory/warehouses': () =>
      json(200, [
        { id: 'w-1', code: 'A', name: 'Əsas anbar', isActive: true, kind: 'warehouse' },
        { id: 'w-shop', code: 'M', name: 'Mərkəz mağazası', isActive: true, kind: 'shop' },
        { id: 'w-far', code: 'N', name: 'Nərimanov mağazası', isActive: true, kind: 'shop' },
      ]),
    'GET /api/inventory/stock': () => json(200, []),
    [`POST ${SEND}`]: () => json(201, { documentId: 't-1', number: 'YR/2026/0014' }),
    ...answers,
  })
}

const rowOf = async (number: string) => (await screen.findByRole('button', { name: number })).closest('tr')!
const shown = () => screen.queryAllByRole('button', { name: /^ZAM\// }).map((button) => button.textContent)

describe('the orders waiting to be sent', () => {
  it('shows each order with its shop, goods and how far they are, and no money or customer', async () => {
    api()
    wrap(<OrderShipments />)
    const waiting = await rowOf('ZAM/2026/0045')
    await waitFor(() => expect(waiting.textContent).toContain('Mərkəz mağazası'))
    expect(waiting.textContent).toContain('Göndərilməyib')
    const partly = await rowOf('ZAM/2026/0044')
    expect(partly.textContent).toContain('Çörək +1')
    expect(partly.textContent).toContain('Qismən göndərilib')
    expect(partly.textContent).toContain('Yolda')
    // An empty circle where nothing left the warehouse, a half one where part did.
    expect(waiting.querySelector('.list-mark svg circle')).toBeTruthy()
    expect(waiting.querySelector('.list-mark svg path')).toBeNull()
    expect(partly.querySelector('.list-mark svg path')).toBeTruthy()
    expect(document.body.textContent).not.toMatch(/AZN|Qiymət|Məbləğ|Müştəri/)
  })

  it('narrows the list by shop and by the number or a product', async () => {
    api()
    wrap(<OrderShipments />)
    await rowOf('ZAM/2026/0045')
    const shop = screen.getByRole<HTMLSelectElement>('combobox', { name: 'Mağaza' })
    fireEvent.change(shop, { target: { value: 'w-far' } })
    expect(shown()).toEqual(['ZAM/2026/0044'])
    fireEvent.change(shop, { target: { value: '' } })
    fireEvent.change(screen.getByRole('searchbox'), { target: { value: 'süd' } })
    await waitFor(() => expect(shown()).toEqual(['ZAM/2026/0045']))
  })

  it('opens an order, sends its goods and shows the transfer', async () => {
    const calls = api(undefined, {
      'GET /api/inventory/documents/t-1': () =>
        json(200, {
          id: 't-1',
          kind: 'transfer',
          number: 'YR/2026/0014',
          documentDate: '2026-12-26',
          status: 'posted',
          warehouseId: 'w-1',
          targetWarehouseId: 'w-shop',
          salesOrder: { id: 'o-2', number: 'ZAM/2026/0045' },
          lines: [{ lineNo: 1, productId: 'p-1', quantity: '10' }],
        }),
    })
    wrap(<OrderShipments />)
    fireEvent.click(await screen.findByRole('button', { name: 'ZAM/2026/0045' }))
    expect(await screen.findByRole('heading', { name: 'Sifariş ZAM/2026/0045, 26.12.2026' })).toBeTruthy()
    // The phone pins the main action of a document at the foot of the screen.
    expect(screen.getByRole('button', { name: 'Göndər' }).closest('.document-primary')).toBeTruthy()
    fireEvent.click(screen.getByRole('button', { name: 'Göndər' }))
    const dialog = await screen.findByRole('dialog', { name: 'Anbarlar arası yerdəyişmə' })
    await waitFor(() => expect(within(dialog).getByRole<HTMLSelectElement>('combobox').value).toBe('w-1'))
    fireEvent.click(within(dialog).getByRole('button', { name: /^Göndər/ }))

    await waitFor(() => expect(calls.sent('POST', SEND)).toHaveLength(1))
    expect(calls.sent('POST', SEND)[0].body).toEqual({ fromWarehouseId: 'w-1', lines: [{ productId: 'p-1', quantity: '10' }] })
    await waitFor(() => expect(calls.sent('GET', '/api/inventory/documents/t-1')).not.toHaveLength(0))
    // The order the transfer was made for; without the right to read sales it is not a link.
    expect(await screen.findByText('ZAM/2026/0045')).toBeTruthy()
    expect(screen.queryByRole('button', { name: 'ZAM/2026/0045' })).toBeNull()
  })

  it('says so when the order turns out to be all sent', async () => {
    let orders: object[] = [first]
    api(() => orders, {
      [`POST ${SEND}`]: () => {
        orders = []
        return json(409, { code: 'sales.order_nothing_left', title: 'Nothing is left to send.' })
      },
    })
    wrap(<OrderShipments />)
    fireEvent.click(await screen.findByRole('button', { name: 'ZAM/2026/0045' }))
    fireEvent.click(await screen.findByRole('button', { name: 'Göndər' }))
    const dialog = await screen.findByRole('dialog', { name: 'Anbarlar arası yerdəyişmə' })
    await waitFor(() => expect(within(dialog).getByRole<HTMLSelectElement>('combobox').value).toBe('w-1'))
    fireEvent.click(within(dialog).getByRole('button', { name: /^Göndər/ }))
    expect(await screen.findByText('Bu sifarişdə göndəriləcək mal qalmayıb.')).toBeTruthy()
    expect(screen.queryByRole('button', { name: 'Göndər' })).toBeNull()
  })
})

describe('the order a transfer was made for', () => {
  const order = { id: 'o-2', number: 'ZAM/2026/0045' }

  it('opens for a member who may read sales', () => {
    signedIn.permissions = ['sales.read']
    const openItem = vi.fn()
    wrap(<OrderLink order={order} openItem={openItem} />)
    fireEvent.click(screen.getByRole('button', { name: 'ZAM/2026/0045' }))
    expect(openItem).toHaveBeenCalledWith('sales', 'sales.orders', 'o-2')
  })

  it('is a number only for a member who may not', () => {
    wrap(<OrderLink order={order} openItem={vi.fn()} />)
    expect(screen.queryByRole('button')).toBeNull()
    expect(screen.getByText('ZAM/2026/0045')).toBeTruthy()
  })
})
