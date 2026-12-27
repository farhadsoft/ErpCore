import { cleanup, fireEvent, screen, waitFor, within } from '@testing-library/react'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import az from '../locales/az.json'
import { resetUnsavedChanges } from '../unsaved'
import { OldPriceSales } from './OldPriceSales'
import { SalesOrders } from './SalesOrders'
import { json, preview, stored, stubApi, wrap } from './testing'
import { InWindows } from './testingWindows'

/* An order with money taken on it and a price that went down (decision 85): the choice in "Sell" and the admin's list. */

const signedIn = vi.hoisted(() => ({ permissions: [] as string[], scope: {} as object }))
vi.mock('../auth/AuthProvider', () => ({
  useAuth: () => ({ user: { userId: 'u-1', permissions: signedIn.permissions, ...signedIn.scope } }),
}))
vi.mock('./ReferenceSelect', async () => await import('./testingSelect'))
vi.mock('../metadata/useRecordNames', () => ({
  useRecordNames: () => ({}),
  useRecordSummaries: () => ({ 'p-1': { name: 'Mal 1', code: 'K-001' } }),
}))

const SELLER = ['sales.read', 'sales.write', 'payments.read']

beforeEach(() => {
  resetUnsavedChanges()
  signedIn.permissions = SELLER
})
afterEach(() => {
  cleanup()
  vi.unstubAllGlobals()
})

const ORDER = '/api/sales/orders/o-1'
const line = (no: number, patch: object = {}) => ({
  id: `ol-${no}`,
  lineNo: no,
  productId: `p-${no}`,
  productName: `Mal ${no}`,
  unitCode: 'PCE',
  quantity: '2',
  openQuantity: '2',
  unitPrice: '10.00',
  discountPercent: '0',
  ...patch,
})
const cheaper = () => [line(1, { todayPrice: '8.00' }), line(2)]
const order = (patch: object = {}) => ({
  id: 'o-1',
  number: 'ZAM/2026/000001',
  customerId: 'c-1',
  customerName: 'Demo Müştəri MMC',
  orderDate: '2026-12-05',
  warehouseId: 'w-1',
  status: 'draft',
  invoiceId: null as string | null,
  invoices: [],
  markedForDeletion: false,
  version: 2,
  lines: cheaper(),
  ...patch,
})

const money = (held: string, rows: string[]) => ({
  currency: 'AZN',
  held,
  rows: rows.map((amount, at) => ({ id: `a-${at}`, kind: 'advance', date: '2026-12-05', method: 'cash', amount })),
  applications: [],
})

function api(current: () => object = order, answers: Record<string, () => Response | Promise<Response>> = {}) {
  return stubApi({
    'GET /api/sales/orders': () => json(200, [current()]),
    [`GET ${ORDER}`]: () => json(200, current()),
    'GET /api/identity/company': () => json(200, { baseCurrency: 'AZN' }),
    'GET /api/payments/orders/o-1/advances': () => json(200, money('15.00', ['15.00'])),
    'POST /api/sales/invoices/preview': () => json(200, { ...preview, gross: '36.00' }),
    'GET /api/sales/invoices/i-1': () => json(200, stored({ orderId: 'o-1' })),
    [`POST ${ORDER}/invoice`]: () => json(201, stored({ orderId: 'o-1' })),
    ...answers,
  })
}

async function sellWindow() {
  wrap(<InWindows><SalesOrders /></InWindows>)
  fireEvent.doubleClick((await screen.findByText('Demo Müştəri MMC')).closest('tr')!)
  await screen.findByRole('heading', { name: /^Sifariş/ })
  fireEvent.click(screen.getByRole('button', { name: 'Əsasında yarat ▾' }))
  fireEvent.click(await screen.findByRole('menuitem', { name: 'Satış qaiməsi' }))
  const dialog = await screen.findByRole('dialog', { name: 'Satış qaiməsi' })
  await waitFor(() => expect(dialog.querySelector<HTMLInputElement>('input[type="date"]')!.value).not.toBe(''))
  return dialog
}

const choices = (dialog: HTMLElement, no: number) =>
  within(within(dialog).getByRole('radiogroup', { name: `Mal ${no}: hansı qiymətlə satılır` })).getAllByRole<HTMLInputElement>('radio')
const sums = (dialog: HTMLElement) =>
  [...dialog.querySelectorAll('.sell-sums div')].map((row) => [row.querySelector('dt')!.textContent, row.querySelector('dd')!.textContent])
const create = (dialog: HTMLElement) => fireEvent.click(within(dialog).getByRole('button', { name: 'Yarat' }))

describe('the Sell window of an order with money taken', () => {
  it('offers today’s lower price, keeps the order’s by default, and sends only the choice', async () => {
    const server = api()
    const dialog = await sellWindow()
    expect(within(dialog).getByText(az['order.sell.deposit'])).toBeTruthy()
    // Only the line whose price went down has a choice.
    expect(within(dialog).getAllByRole('radiogroup')).toHaveLength(1)
    const [ordered, today] = choices(dialog, 1)
    expect([ordered.checked, today.checked]).toEqual([true, false])
    fireEvent.click(today)
    create(dialog)
    await screen.findByRole('heading', { name: 'Qaimə (qaralama)' })
    expect((server.sent('POST', `${ORDER}/invoice`)[0].body as { lines: unknown }).lines).toEqual([
      { orderLineId: 'ol-1', quantity: '2', useTodayPrice: true },
      { orderLineId: 'ol-2', quantity: '2' },
    ])
  })

  it('shows what the held money leaves to pay, priced by the server at the chosen prices', async () => {
    const server = api()
    const dialog = await sellWindow()
    await waitFor(() =>
      expect(sums(dialog)).toEqual([
        [az['order.sell.invoiceSum'], '36,00\u00A0₼'],
        [az['order.money.fromHeld'], '\u221215,00\u00A0₼'],
        [az['order.money.stays'], '0,00\u00A0₼'],
        [az['order.money.toPay'], '21,00\u00A0₼'],
      ]),
    )
    fireEvent.click(choices(dialog, 1)[1])
    // The order's own totals ask the same route, so the window's question is told by being the last one.
    await waitFor(() =>
      expect((server.sent('POST', '/api/sales/invoices/preview').at(-1)!.body as { lines: unknown }).lines).toEqual([
        { productId: 'p-1', quantity: '2', unitPrice: '8.00', discountPercent: '0' },
        { productId: 'p-2', quantity: '2', unitPrice: '10.00', discountPercent: '0' },
      ]),
    )
  })

  it('leaves the rest on the order when the invoice is smaller than the held money', async () => {
    api(order, { 'POST /api/sales/invoices/preview': () => json(200, { ...preview, gross: '9.00' }) })
    const dialog = await sellWindow()
    await waitFor(() =>
      expect(sums(dialog).map(([, amount]) => amount)).toEqual(['9,00\u00A0₼', '\u22129,00\u00A0₼', '6,00\u00A0₼', '0,00\u00A0₼']),
    )
  })

  it('says which price is not lower any more, takes the new prices and sends the order’s', async () => {
    let lines = cheaper()
    let refused = false
    const server = api(() => order({ lines }), {
      [`POST ${ORDER}/invoice`]: () => {
        if (refused) return json(201, stored({ orderId: 'o-1' }))
        refused = true
        lines = [line(1), line(2)]
        return json(409, { title: 'Refused.', code: 'sales.today_price_not_lower', errors: { '/lines/0/useTodayPrice': ['No longer offered.'] } })
      },
    })
    const dialog = await sellWindow()
    fireEvent.click(choices(dialog, 1)[1])
    create(dialog)
    expect((await within(dialog).findByRole('alert')).textContent).toBe(az['order.sell.notLower'].replace('{productName}', 'Mal 1'))
    expect(within(dialog).queryByRole('radiogroup')).toBeNull()
    create(dialog)
    await screen.findByRole('heading', { name: 'Qaimə (qaralama)' })
    expect((server.sent('POST', `${ORDER}/invoice`)[1].body as { lines: unknown }).lines).toEqual([
      { orderLineId: 'ol-1', quantity: '2' },
      { orderLineId: 'ol-2', quantity: '2' },
    ])
  })

  it('keeps today’s price chosen when the order was saved while the window was open', async () => {
    let stored3: object = order()
    let refused = false
    const server = api(() => stored3, {
      [`POST ${ORDER}/invoice`]: () => {
        if (refused) return json(201, stored({ orderId: 'o-1' }))
        refused = true
        // Saving an order gives its lines new ids.
        stored3 = order({ version: 3, lines: [line(1, { id: 'ol-11', todayPrice: '8.00' }), line(2, { id: 'ol-12' })] })
        return json(409, { title: 'Refused.', code: 'sales.stale_version' })
      },
    })
    const dialog = await sellWindow()
    fireEvent.click(choices(dialog, 1)[1])
    create(dialog)
    await waitFor(() => expect(dialog.textContent).toContain(az['order.sell.changed']))
    expect(choices(dialog, 1)[1].checked).toBe(true)
    create(dialog)
    await screen.findByRole('heading', { name: 'Qaimə (qaralama)' })
    expect((server.sent('POST', `${ORDER}/invoice`)[1].body as { lines: unknown }).lines).toEqual([
      { orderLineId: 'ol-11', quantity: '2', useTodayPrice: true },
      { orderLineId: 'ol-12', quantity: '2' },
    ])
  })

  it('offers no choice and no money words on an order without money', async () => {
    api(() => order({ lines: [line(1), line(2)] }), { 'GET /api/payments/orders/o-1/advances': () => json(200, money('0.00', [])) })
    const dialog = await sellWindow()
    expect(within(dialog).queryByRole('radiogroup')).toBeNull()
    expect(within(dialog).queryByText(az['order.sell.deposit'])).toBeNull()
    expect(dialog.querySelector('.sell-sums')).toBeNull()
  })

  it('offers the choice without the sums to a seller who may not read payments', async () => {
    signedIn.permissions = ['sales.read', 'sales.write']
    const server = api()
    const dialog = await sellWindow()
    expect(choices(dialog, 1)).toHaveLength(2)
    expect(within(dialog).getByText(az['order.sell.deposit'])).toBeTruthy()
    expect(dialog.querySelector('.sell-sums')).toBeNull()
    expect(server.sent('GET', '/api/payments/orders/o-1/advances')).toHaveLength(0)
  })
})

const sale = (patch: object = {}) => ({
  id: 's-1',
  date: '2026-12-20',
  orderId: 'o-1',
  orderNumber: 'ZAM/2026/000001',
  invoiceId: 'i-1',
  invoiceNumber: 'INV/2026/000007',
  lineNo: 1,
  warehouseId: 'w-1',
  productId: 'p-1',
  productName: 'Mal 1',
  unitCode: 'C62',
  quantity: '2.000',
  unitPrice: '8.0000',
  discountPercent: '0.00',
  lowestPrice: null as string | null,
  deposit: '15.00' as string | null,
  currency: 'AZN',
  createdBy: null as string | null,
  postedBy: 'u-9',
  recordedAt: '2026-12-20T10:00:00Z',
  ...patch,
})

describe('the list of sales at an old price', () => {
  const list = (rows: object[]) => stubApi({ 'GET /api/sales/old-price-sales': () => json(200, rows) })
  const listed = async () => (await screen.findByText('INV/2026/000007')).closest('tr')!
  const value = (row: HTMLElement, column: keyof typeof az) => row.querySelector(`td[data-label="${az[column]}"]`)!.textContent

  it('shows the price, the lowest price or its absence, and the money taken then', async () => {
    signedIn.permissions = ['sales.price.override', 'sales.read', 'payments.read']
    list([sale()])
    wrap(<InWindows><OldPriceSales /></InWindows>)
    const row = await listed()
    expect(value(row, 'oldPrice.col.order')).toBe('ZAM/2026/000001')
    expect(value(row, 'form.line.price')).toBe('8,00\u00A0₼')
    expect(value(row, 'form.line.quantity')).toBe(`2 ${az['unit.C62']}`)
    expect(value(row, 'oldPrice.col.lowest')).toBe(az['oldPrice.noPrice'])
    expect(value(row, 'oldPrice.col.advance')).toBe('15,00\u00A0₼')
    for (const name of ['INV/2026/000007', 'ZAM/2026/000001']) {
      expect(within(row).getByRole('button', { name }).className).toBe('journal-number')
    }
    // The product keeps room (UI Designer's look of 26 Dec).
    expect(row.querySelector(`td[data-label="${az['form.line.product']}"] > .old-price-product`)).toBeTruthy()
  })

  it('asks the server for one warehouse and has no money column without the right to read it', async () => {
    signedIn.permissions = ['sales.price.override']
    const server = list([sale({ deposit: null })])
    wrap(<InWindows><OldPriceSales /></InWindows>)
    const row = await listed()
    expect(row.querySelector(`td[data-label="${az['oldPrice.col.advance']}"]`)).toBeNull()
    // Without the right to read sales the numbers are words, not links.
    expect(within(row).queryByRole('button')).toBeNull()
    await screen.findByRole('option', { name: 'Əsas anbar' })
    fireEvent.change(screen.getByRole('combobox', { name: az['journal.column.warehouse'] }), { target: { value: 'w-1' } })
    await waitFor(() => expect(server.sent('GET', '/api/sales/old-price-sales').at(-1)!.query.get('warehouseId')).toBe('w-1'))
  })

  it('says there is nothing in the period', async () => {
    signedIn.permissions = ['sales.price.override']
    list([])
    wrap(<InWindows><OldPriceSales /></InWindows>)
    expect(await screen.findByText(az['oldPrice.empty'])).toBeTruthy()
  })
})
