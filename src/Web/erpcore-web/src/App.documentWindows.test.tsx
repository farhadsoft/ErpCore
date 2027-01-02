import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import App from './App'
import { preview, stored } from './documents/testing'
import { isEmployeeList, OWN_EMPLOYEES } from './employees/testing'
import { LocaleProvider } from './i18n/LocaleProvider'
import az from './locales/az.json'
import en from './locales/en.json'
import { resetUnsavedChanges } from './unsaved'

// This file renders the whole shell, which takes 0.3 to 1.7 s a test alone and several times that on a machine busy with other work.
vi.setConfig({ testTimeout: 15_000 })

/*
 * Decision 175: a document opened from a list has a window of its own, beside the list, which keeps what it showed. The journal
 * and the invoice form are the real ones.
 */

vi.mock('./auth/AuthProvider', () => ({
  AuthProvider: ({ children }: { children: React.ReactNode }) => <>{children}</>,
  useAuth: () => ({ user: { userId: 'u-1', email: 'admin@demo.example.com', tenantId: 't-a', permissions: ['*'] } }),
}))
vi.mock('./auth/TenantSwitcher', () => ({ TenantSwitcher: () => null }))
vi.mock('./pages/HomePage', () => ({ HomePage: () => <p>page:home</p> }))

function memoryStorage(): Storage {
  const items = new Map<string, string>()
  return {
    get length() {
      return items.size
    },
    clear: () => items.clear(),
    getItem: (key) => items.get(key) ?? null,
    key: (index) => [...items.keys()][index] ?? null,
    removeItem: (key) => void items.delete(key),
    setItem: (key, value) => void items.set(key, String(value)),
  }
}

const draft = stored()
const row = {
  id: draft.id,
  kind: 'invoice',
  status: 'draft',
  number: null,
  issueDate: draft.issueDate,
  currency: draft.currency,
  gross: draft.gross,
  buyerName: draft.buyerName,
}

const order = {
  id: 'o-1',
  number: 'ZAM/2026/0044',
  customerId: 'c-1',
  customerName: 'Demo Müştəri MMC',
  orderDate: '2026-12-05',
  warehouseId: 'w-1',
  status: 'draft',
  invoiceId: null,
  invoices: [],
  markedForDeletion: false,
  version: 2,
  lines: [{ id: 'ol-1', lineNo: 1, productId: 'p-1', productName: 'Mal 1', quantity: '10', openQuantity: '10', unitPrice: '10.00', discountPercent: '0' }],
}
const held = { currency: 'AZN', date: '2026-12-25', total: '255.00', orders: [{ orderId: 'o-1', number: order.number, customerId: 'c-1', amount: '255.00' }], openingAdvances: [] }

const transfer = {
  id: 't-1',
  kind: 'transfer',
  number: 'TR-7',
  documentDate: '2026-12-22',
  status: 'posted',
  warehouseId: 'w-1',
  targetWarehouseId: 'w-2',
  comment: null,
}
const onTheWay = { ...transfer, lineCount: 1, transitState: 'open', open: [{ productId: 'p-1', quantity: '12', goingBack: '0' }] }

const warehouses = [
  { id: 'w-1', code: 'W1', name: 'Əsas anbar', isActive: true },
  { id: 'w-2', code: 'W2', name: 'Mağaza', isActive: true },
]
const product = { name: 'product', label: { en: 'Product' }, fields: [{ name: 'name', type: 'string', label: { en: 'Name' } }] }

const priceRow = { id: 'd-1', number: null, documentDate: '2026-12-24', status: 'draft', comment: 'Yoxlama', createdBy: 'u-1', listCount: 1, productCount: 1 }
const priceDocument = {
  ...priceRow,
  zeroPricesOff: true,
  version: 1,
  lists: [{ priceListId: 'retail', name: 'Satış', position: 0 }],
  lines: [{ productId: 'p-1', code: 'p-1', name: 'Mal 1', unitCode: 'PCS', cells: [{ priceListId: 'retail', newUnitPrice: '12' }] }],
}
const payables = {
  total: '1140.00',
  suppliers: 1,
  currency: 'AZN',
  rows: [{ supplierId: 's-1', supplierName: 'Alfa MMC', receipts: 1, since: '2026-12-01', owed: '1140.00' }],
}
const payable = { supplierId: 's-1', supplierName: 'Alfa MMC', owed: '1140.00', since: '2026-12-01', debts: [], currency: 'AZN' }

const shopsToday = {
  currency: 'AZN',
  today: '2026-12-25',
  sales: null,
  receivables: null,
  stock: null,
  day: { sales: '10.00', money: '10.00', shops: [{ warehouseId: 'w-2', name: 'Mağaza', sales: '10.00', money: '10.00' }] },
}

const writes: string[] = []
/** When set, the server holds its answer to a transfer until this resolves. */
let transferHeld: Promise<void> | null = null
/** What the server holds of the draft now. */
let served = draft
/** The invoice list and the retail buyers the server answers with. */
let listed: object[] = [row]
let buyers: object[] = []
/** What the server holds of the supplier s-1 now. */
let supplier = { id: 's-1', version: 1, data: { name: 'Alfa MMC' } }
const json = (body: unknown) => new Response(JSON.stringify(body), { status: 200, headers: { 'Content-Type': 'application/json' } })

beforeEach(() => {
  resetUnsavedChanges()
  writes.length = 0
  served = draft
  listed = [row]
  buyers = []
  transferHeld = null
  supplier = { id: 's-1', version: 1, data: { name: 'Alfa MMC' } }
  vi.stubGlobal(
    'matchMedia',
    () => ({ matches: false, addEventListener: vi.fn(), removeEventListener: vi.fn(), addListener: vi.fn(), removeListener: vi.fn() }),
  )
  vi.stubGlobal(
    'fetch',
    vi.fn(async (input: RequestInfo | URL, init?: RequestInit) => {
      const path = new URL(String(input), window.location.origin).pathname
      const method = init?.method ?? 'GET'
      if (method !== 'GET' && !path.endsWith('/preview')) writes.push(`${method} ${path}`)
      if (isEmployeeList(input)) return json(OWN_EMPLOYEES)
      if (path === '/api/sales/invoices') return json(listed)
      if (path === '/api/parties/retail-buyers') return json(buyers)
      if (path === `/api/sales/invoices/${draft.id}`) return json(served)
      if (path === '/api/sales/invoices/preview') return json(preview)
      if (path === '/api/sales/orders') return json([order])
      if (path === `/api/sales/orders/${order.id}`) return json(order)
      if (path === `/api/payments/orders/${order.id}/advances`) return json({ currency: 'AZN', held: '0', canTake: '0', rows: [], applications: [] })
      if (path === '/api/payments/advances/held') return json(held)
      if (path === '/api/reporting/dashboard') return json(shopsToday)
      if (path.startsWith('/api/reporting/') || path.startsWith('/api/payments/day-totals')) return new Response('', { status: 404 })
      if (path === '/api/inventory/documents') return json({ items: String(input).includes('onTheWay') ? [onTheWay] : [], nextCursor: null })
      if (path === `/api/inventory/documents/${transfer.id}`) return json({ ...onTheWay, lines: [{ lineNo: 1, productId: 'p-1', quantity: '12', open: '12' }] })
      if (path === '/api/inventory/warehouses') return json(warehouses)
      if (path === '/api/metadata/entities/product') return json(product)
      if (path === '/api/metadata/entities/supplier') return json({ ...product, name: 'supplier' })
      if (path === '/api/metadata/records/supplier') return json({ items: [supplier], nextCursor: null })
      if (path === '/api/metadata/records/supplier/s-1') return json(supplier)
      if (path === '/api/parties/s-1') return json({ isCustomer: false, isSupplier: true, addresses: [], contacts: [] })
      if (path === '/api/metadata/records/product/p-1') return json({ id: 'p-1', version: 1, data: { name: 'Mal 1' } })
      if (path.endsWith('/price')) return new Response('{"code":"catalog.price_not_found"}', { status: 404 })
      if (path === '/api/metadata/records/product') return json({ items: [{ id: 'p-1', version: 1, data: { name: 'Mal 1' } }], nextCursor: null })
      if (path === '/api/inventory/transfers') await transferHeld
      if (path === '/api/catalog/price-setting/documents') return json([priceRow])
      if (path === '/api/catalog/price-setting/documents/d-1') return method === 'DELETE' ? new Response(null, { status: 204 }) : json(priceDocument)
      if (path === '/api/catalog/price-lists') return json([{ id: 'retail', name: 'Satış', isDefault: true, currency: 'AZN' }])
      if (path === '/api/catalog/price-settings') return json({ allowPastDates: false })
      if (path === '/api/catalog/price-setting/current-prices') return json({ products: [] })
      if (path === '/api/payments/payables') return json(payables)
      if (path === '/api/payments/payables/s-1') return json(payable)
      if (path === '/api/inventory/transfers') return json({ documentId: transfer.id, number: transfer.number, documentDate: transfer.documentDate, movements: [] })
      if (path.endsWith('/availability')) return json({ invoiceId: draft.id, warehouseId: 'w-1', short: false, lines: [] })
      return json([])
    }),
  )
})
afterEach(() => {
  cleanup()
  vi.unstubAllGlobals()
})

async function start() {
  render(
    <LocaleProvider initialLocale="az" initialMessages={{ ...en, ...az }} storage={memoryStorage()}>
      <App />
    </LocaleProvider>,
  )
  await screen.findByText('Demo Müştəri MMC')
}

const strip = () => within(screen.getByRole('navigation', { name: az['nav.windows'] }))
const tab = (name: string) => strip().queryByRole('button', { name: new RegExp(`^${name} \\(açıq pəncərə`) })
const click = (name: string | RegExp) => fireEvent.click(screen.getByRole('button', { name }))
const openRow = () => fireEvent.doubleClick(screen.getByRole('cell', { name: 'Demo Müştəri MMC' }))
const DRAFT = 'Qaimə: Demo Müştəri MMC'
const quantity = () => screen.getByRole<HTMLInputElement>('textbox', { name: 'Miqdar 1' })

describe('a document opened from the list (decision 175)', () => {
  it('has a window of its own, and closing it goes back to the list as it was', async () => {
    await start()
    const cell = screen.getByRole('cell', { name: 'Demo Müştəri MMC' })

    openRow()
    await screen.findByRole('textbox', { name: 'Miqdar 1' })
    await waitFor(() => expect(tab(DRAFT)).not.toBeNull())
    expect(tab('Satış sənədləri')).not.toBeNull()
    // Still mounted, out of sight.
    expect(cell.isConnected).toBe(true)

    fireEvent.click(within(screen.getByRole('toolbar')).getByRole('button', { name: /^Bağla/ }))

    expect(tab(DRAFT)).toBeNull()
    expect(screen.getByRole('cell', { name: 'Demo Müştəri MMC' })).toBe(cell)
  })

  it('shows the window it already has when opened again', async () => {
    await start()
    openRow()
    await waitFor(() => expect(tab(DRAFT)).not.toBeNull())
    const field = quantity()
    fireEvent.change(field, { target: { value: '9' } })

    fireEvent.click(tab('Satış sənədləri')!)
    openRow()

    expect(quantity()).toBe(field)
    expect(field.value).toBe('9')
    expect(strip().getAllByRole('button', { name: new RegExp(`^${DRAFT} \\(`) })).toHaveLength(1)
  })

  it('gives each new document a window of its own, numbered', async () => {
    await start()

    click('Yarat')
    await screen.findByRole('heading', { name: 'Yeni qaimə' })
    fireEvent.click(tab('Satış sənədləri')!)
    click('Yarat')

    await waitFor(() => expect(tab('Yeni qaimə 2')).not.toBeNull())
    expect(tab('Yeni qaimə')).not.toBeNull()
  })

  it('is not posted from the list while its window holds unsaved changes', async () => {
    await start()
    openRow()
    await waitFor(() => expect(tab(DRAFT)).not.toBeNull())
    fireEvent.change(quantity(), { target: { value: '9' } })
    fireEvent.click(tab('Satış sənədləri')!)

    fireEvent.click(screen.getByRole('cell', { name: 'Demo Müştəri MMC' }))
    click('Təsdiqlə')

    const box = screen.getByRole('alertdialog')
    expect(box.textContent).toContain('Demo Müştəri MMC: bu sənədin pəncərəsində yadda saxlanılmamış dəyişiklik var')
    fireEvent.click(within(box).getByRole('button', { name: 'Tamam' }))
    // Its window is on screen, with what was typed, and nothing was sent.
    expect(quantity().value).toBe('9')
    expect(writes.filter((write) => write.includes('/api/sales/'))).toEqual([])
  })

  it('takes no counter-sale payment from the list while its window holds unsaved changes', async () => {
    listed = [{ ...row, customerId: draft.customerId, warehouseId: draft.warehouseId }]
    buyers = [{ id: draft.customerId, name: 'Demo Müştəri MMC', warehouseId: draft.warehouseId, offered: true }]
    await start()
    openRow()
    await waitFor(() => expect(tab(DRAFT)).not.toBeNull())
    fireEvent.change(quantity(), { target: { value: '9' } })
    fireEvent.click(tab('Satış sənədləri')!)

    fireEvent.click(screen.getByRole('cell', { name: 'Demo Müştəri MMC' }))
    click('Təsdiqlə')

    expect(screen.getByRole('alertdialog').textContent).toContain('bu sənədin pəncərəsində yadda saxlanılmamış dəyişiklik var')
    expect(screen.queryByRole('dialog', { name: az['payment.title'] })).toBeNull()
    expect(writes.filter((write) => write.includes('/api/sales/'))).toEqual([])
  })

  it('is not marked from the list while its window holds unsaved changes', async () => {
    await start()
    openRow()
    await waitFor(() => expect(tab(DRAFT)).not.toBeNull())
    fireEvent.change(quantity(), { target: { value: '9' } })
    fireEvent.click(tab('Satış sənədləri')!)

    fireEvent.click(screen.getByRole('cell', { name: 'Demo Müştəri MMC' }))
    click(new RegExp(`^${az['journal.action.markDeleted']}`))

    expect(screen.getByRole('alertdialog').textContent).toContain('bu sənədin pəncərəsində yadda saxlanılmamış dəyişiklik var')
    expect(writes.filter((write) => write.includes('/api/sales/'))).toEqual([])
  })

  it('reads a document with nothing typed again when its window is shown again', async () => {
    await start()
    openRow()
    await waitFor(() => expect(tab(DRAFT)).not.toBeNull())
    fireEvent.click(tab('Satış sənədləri')!)
    served = stored({ lines: [{ ...draft.lines[0], quantity: '7' }] })

    fireEvent.click(tab(DRAFT)!)

    await waitFor(() => expect(quantity().value).toBe('7'))
  })
})

describe('a customer order has a window of its own too (decision 175)', () => {
  const ORDERS = az['nav.item.customerOrders']
  const comment = () => screen.getByRole<HTMLTextAreaElement>('textbox', { name: 'Şərh' })
  async function openOrder() {
    await start()
    click(ORDERS)
    fireEvent.doubleClick(await screen.findByRole('cell', { name: 'Demo Müştəri MMC' }))
    await waitFor(() => expect(tab(order.number)).not.toBeNull())
  }
  const toList = () => fireEvent.click(tab(ORDERS)!)

  it('opens from the order list and goes back to it as it was', async () => {
    await start()
    click(ORDERS)
    const cell = await screen.findByRole('cell', { name: 'Demo Müştəri MMC' })

    fireEvent.doubleClick(cell)
    await waitFor(() => expect(tab(order.number)).not.toBeNull())
    expect(tab(ORDERS)).not.toBeNull()
    expect(cell.isConnected).toBe(true)

    fireEvent.click(within(screen.getByRole('toolbar')).getByRole('button', { name: /^Bağla/ }))

    expect(tab(order.number)).toBeNull()
    expect(screen.getByRole('cell', { name: 'Demo Müştəri MMC' })).toBe(cell)
  })

  it('is not marked from the list while its window holds unsaved changes', async () => {
    await openOrder()
    fireEvent.change(comment(), { target: { value: 'Zəng edin' } })
    toList()

    fireEvent.click(screen.getByRole('cell', { name: 'Demo Müştəri MMC' }))
    click(new RegExp(`^${az['journal.action.markDeleted']}`))

    const box = screen.getByRole('alertdialog')
    expect(box.textContent).toContain('bu sənədin pəncərəsində yadda saxlanılmamış dəyişiklik var')
    fireEvent.click(within(box).getByRole('button', { name: 'Tamam' }))
    expect(comment().value).toBe('Zəng edin')
    expect(writes.filter((write) => write.includes('/api/sales/'))).toEqual([])
  })

  it('opens from the money held on orders, and closing it goes back to the payments', async () => {
    await start()
    click(az['nav.item.paymentReceipts'])
    fireEvent.click(screen.getByRole('tab', { name: az['dayTotal.tabHeld'] }))
    const link = await screen.findByRole('button', { name: order.number })

    fireEvent.click(link)
    await screen.findByRole('textbox', { name: 'Miqdar 1' })
    await waitFor(() => expect(tab(order.number)).not.toBeNull())

    fireEvent.click(within(screen.getByRole('toolbar')).getByRole('button', { name: /^Bağla/ }))

    expect(tab(order.number)).toBeNull()
    expect(screen.getByRole('tab', { name: az['dayTotal.tabHeld'] }).getAttribute('aria-selected')).toBe('true')
  })
})

describe('a warehouse document has a window of its own too (decision 175)', () => {
  async function openScreen(item: string) {
    await start()
    // The section bar is first; the phone menu repeats it.
    fireEvent.click(screen.getAllByRole('button', { name: az['nav.section.warehouse'] })[0])
    fireEvent.click(screen.getByRole('button', { name: item }))
  }
  const create = async () => fireEvent.click(await screen.findByRole('button', { name: az['journal.action.create'] }))

  it('gives each new goods receipt a window beside its journal', async () => {
    const journal = az['nav.item.goodsReceipt']
    await openScreen(journal)

    await create()
    await waitFor(() => expect(tab(az['nav.document.new.receipt'])).not.toBeNull())
    fireEvent.click(tab(journal)!)
    await create()

    await waitFor(() => expect(tab(`${az['nav.document.new.receipt']} 2`)).not.toBeNull())
    expect(tab(az['nav.document.new.receipt'])).not.toBeNull()
    expect(tab(journal)).not.toBeNull()
  })

  it('gives a new stock count a window beside its journal', async () => {
    const journal = az['nav.item.stocktaking']
    await openScreen(journal)

    await create()

    await waitFor(() => expect(tab(az['nav.document.new.count'])).not.toBeNull())
    expect(tab(journal)).not.toBeNull()
  })

  it('keeps the menu on "goods on the way" for a transfer opened from it, and closing goes back there', async () => {
    const report = az['nav.item.goodsOnTheWay']
    await openScreen(report)

    fireEvent.click(await screen.findByRole('button', { name: transfer.number }))
    await waitFor(() => expect(tab(transfer.number)).not.toBeNull())
    // The item's name carries the count of transfers on the way once that is read.
    expect(screen.getByRole('button', { name: new RegExp(`^${report}\\s*\\d*$`) }).getAttribute('aria-current')).toBe('page')

    fireEvent.click(within(screen.getByRole('toolbar')).getByRole('button', { name: /^Bağla/ }))

    expect(tab(transfer.number)).toBeNull()
    expect(screen.getByRole('button', { name: transfer.number })).toBeTruthy()
  })

  it('shows a transfer posted in its window with its actions once it is opened again', async () => {
    await openScreen(az['nav.item.transfer'])
    await create()

    const choose = async (field: string, option: string) => {
      fireEvent.change(await screen.findByRole('combobox', { name: field }), { target: { value: option } })
      fireEvent.click(await screen.findByRole('option', { name: new RegExp(option) }))
    }
    await choose(az['posting.from'], 'Əsas anbar')
    await choose(az['posting.to'], 'Mağaza')
    await choose('Məhsul (sətir 1)', 'Mal 1')
    fireEvent.change(screen.getByRole('textbox', { name: `${az['posting.quantity']} (sətir 1)` }), { target: { value: '12' } })
    fireEvent.click(within(screen.getByRole('toolbar')).getByRole('button', { name: az['journal.action.post'] }))
    fireEvent.click(within(screen.getByRole('alertdialog')).getByRole('button', { name: az['journal.confirm.yes'] }))

    // Until the window is left it is still the form, saying what was posted.
    await waitFor(() => expect(tab(transfer.number)).not.toBeNull())
    expect(screen.queryByRole('button', { name: az['transit.receive'] })).toBeNull()
    expect(within(screen.getByRole('toolbar')).getByRole('button', { name: `+ ${az['journal.action.create']}` })).toBeTruthy()

    fireEvent.click(screen.getByRole('button', { name: new RegExp(`^${az['nav.item.goodsOnTheWay']}\\s*\\d*$`) }))
    fireEvent.click(await screen.findByRole('button', { name: transfer.number }))

    expect(await screen.findByRole('button', { name: az['transit.receive'] })).toBeTruthy()
    // One window for it, under its number once the stored document is read.
    await waitFor(() => expect(strip().getAllByRole('button', { name: new RegExp(`^${transfer.number} \\(`) })).toHaveLength(1))
  })

  it('closes a window posted with "Post and close", also when it was left and shown again before the answer', async () => {
    let answer = () => {}
    transferHeld = new Promise<void>((resolve) => (answer = resolve))
    await openScreen(az['nav.item.transfer'])
    await create()
    const choose = async (field: string, option: string) => {
      fireEvent.change(await screen.findByRole('combobox', { name: field }), { target: { value: option } })
      fireEvent.click(await screen.findByRole('option', { name: new RegExp(option) }))
    }
    await choose(az['posting.from'], 'Əsas anbar')
    await choose(az['posting.to'], 'Mağaza')
    await choose('Məhsul (sətir 1)', 'Mal 1')
    fireEvent.change(screen.getByRole('textbox', { name: `${az['posting.quantity']} (sətir 1)` }), { target: { value: '12' } })
    fireEvent.click(within(screen.getByRole('toolbar')).getByRole('button', { name: az['form.action.postClose'] }))
    fireEvent.click(within(screen.getByRole('alertdialog')).getByRole('button', { name: az['journal.confirm.yes'] }))
    await waitFor(() => expect(writes).toContain('POST /api/inventory/transfers'))

    fireEvent.click(tab(az['nav.item.transfer'])!)
    fireEvent.click(tab(az['nav.document.new.transfer'])!)
    // Counted, not looked up by name: a window that wrongly stays has no number in its title until the document is read.
    const windows = () => strip().getAllByRole('button', { name: /^Bağla:/ }).length
    const before = windows()
    answer()

    await waitFor(() => expect(windows()).toBe(before - 1))
    expect(tab(az['nav.document.new.transfer'])).toBeNull()
    expect(tab(transfer.number)).toBeNull()
    expect(tab(az['nav.item.transfer'])).not.toBeNull()
  })
})

describe('price documents and a supplier debt have windows of their own too (decision 175)', () => {
  const PRICES = az['nav.item.priceSetting']
  const PRICE_DRAFT = 'Qiymətlər: 24.12.2026'
  async function openPriceDraft() {
    await start()
    click(PRICES)
    const cell = await screen.findByRole('cell', { name: 'Yoxlama' })
    fireEvent.doubleClick(cell)
    await waitFor(() => expect(tab(PRICE_DRAFT)).not.toBeNull())
    return cell
  }
  const comment = () => screen.getByRole<HTMLInputElement>('textbox', { name: az['journal.column.comment'] })
  const deleteDraft = () => click(new RegExp(`^${az['priceSetting.delete']}`))

  it('closes the window of a draft deleted from the journal', async () => {
    const cell = await openPriceDraft()
    await screen.findByRole('button', { name: az['priceSetting.post'] })
    fireEvent.click(tab(PRICES)!)
    expect(screen.getByRole('cell', { name: 'Yoxlama' })).toBe(cell)

    fireEvent.click(cell)
    deleteDraft()
    fireEvent.click(within(screen.getByRole('alertdialog')).getByRole('button', { name: az['journal.confirm.yes'] }))

    await waitFor(() => expect(tab(PRICE_DRAFT)).toBeNull())
    expect(writes).toEqual(['DELETE /api/catalog/price-setting/documents/d-1'])
  })

  it('does not delete a draft whose window holds unsaved changes', async () => {
    await openPriceDraft()
    await screen.findByRole('button', { name: az['priceSetting.post'] })
    fireEvent.change(comment(), { target: { value: 'Dəyişdi' } })
    fireEvent.click(tab(PRICES)!)

    fireEvent.click(screen.getByRole('cell', { name: 'Yoxlama' }))
    deleteDraft()

    const refusal = screen.getByRole('alertdialog')
    expect(refusal.textContent).toContain('bu sənədin pəncərəsində yadda saxlanılmamış dəyişiklik var')
    fireEvent.click(within(refusal).getByRole('button'))
    fireEvent.click(tab(PRICE_DRAFT)!)
    expect(comment().value).toBe('Dəyişdi')
    expect(writes).toEqual([])
  })

  it("opens a supplier's debt beside the list, under the supplier's name", async () => {
    await start()
    fireEvent.click(screen.getAllByRole('button', { name: az['nav.section.purchases'] })[0])
    fireEvent.click(screen.getByRole('button', { name: az['nav.item.payables'] }))
    const cell = await screen.findByRole('cell', { name: 'Alfa MMC' })

    fireEvent.doubleClick(cell)

    await waitFor(() => expect(tab('Borc: Alfa MMC')).not.toBeNull())
    expect(tab(az['nav.item.payables'])).not.toBeNull()
    expect(cell.isConnected).toBe(true)
    fireEvent.click(within(screen.getByRole('toolbar')).getByRole('button', { name: /^Bağla/ }))
    expect(tab('Borc: Alfa MMC')).toBeNull()
    expect(screen.getByRole('cell', { name: 'Alfa MMC' })).toBe(cell)
  })
})

describe('a card has a window of its own too (decision 175)', () => {
  const SUPPLIERS = 'Təchizatçılar'
  const name = () => screen.getByRole<HTMLInputElement>('textbox', { name: /^Name/ })
  const row = () => screen.getByRole('cell', { name: 'Alfa MMC' })
  async function openSuppliers() {
    await start()
    fireEvent.click(screen.getAllByRole('button', { name: az['nav.section.purchases'] })[0])
    fireEvent.click(screen.getByRole('button', { name: SUPPLIERS }))
    return screen.findByRole('cell', { name: 'Alfa MMC' })
  }
  async function openCard() {
    const cell = await openSuppliers()
    // A real double click selects the row first.
    fireEvent.click(cell)
    fireEvent.doubleClick(cell)
    await waitFor(() => expect(tab('Alfa MMC')).not.toBeNull())
    await screen.findByRole('textbox', { name: /^Name/ })
    return cell
  }

  it('opens beside the list under the record’s name, and closing it goes back to the list as it was', async () => {
    const cell = await openCard()
    expect(tab(SUPPLIERS)).not.toBeNull()
    expect(cell.isConnected).toBe(true)

    click(az['product.close'])

    expect(tab('Alfa MMC')).toBeNull()
    expect(row()).toBe(cell)
    expect(cell.closest('tr')!.getAttribute('aria-current')).toBe('true')
  })

  it('shows the window it already has, with what was typed, when opened again', async () => {
    await openCard()
    fireEvent.change(name(), { target: { value: 'Alfa yeni' } })

    fireEvent.click(tab(SUPPLIERS)!)
    fireEvent.doubleClick(row())

    expect(name().value).toBe('Alfa yeni')
    expect(screen.queryByRole('alertdialog')).toBeNull()
    expect(strip().getAllByRole('button', { name: /^Alfa MMC \(/ })).toHaveLength(1)
  })

  it('copies from the list into a window of its own, leaving the card being written', async () => {
    await openCard()
    fireEvent.change(name(), { target: { value: 'Alfa yeni' } })
    fireEvent.click(tab(SUPPLIERS)!)

    fireEvent.click(row())
    click(new RegExp(`^${az['journal.action.copy']}`))

    await waitFor(() => expect(tab(az['nav.document.new.supplier'])).not.toBeNull())
    await waitFor(() => expect(name().value).toBe('Alfa MMC'))
    fireEvent.click(tab('Alfa MMC')!)
    expect(name().value).toBe('Alfa yeni')
  })

  it('reads a card with nothing typed again when its window is shown again', async () => {
    await openCard()
    fireEvent.click(tab(SUPPLIERS)!)
    supplier = { id: 's-1', version: 2, data: { name: 'Alfa Ticarət' } }

    fireEvent.click(tab('Alfa MMC')!)

    await waitFor(() => expect(name().value).toBe('Alfa Ticarət'))
    await waitFor(() => expect(tab('Alfa Ticarət')).not.toBeNull())
  })

  it('keeps what was typed in a card shown again, though the record has changed since', async () => {
    await openCard()
    fireEvent.change(name(), { target: { value: 'Alfa yeni' } })
    fireEvent.click(tab(SUPPLIERS)!)
    supplier = { id: 's-1', version: 2, data: { name: 'Alfa Ticarət' } }

    fireEvent.click(tab('Alfa MMC')!)
    // The read a clean card would make has had its time.
    await new Promise((resolve) => setTimeout(resolve, 50))

    expect(name().value).toBe('Alfa yeni')
  })

  it('is not marked from the list while its window holds unsaved changes', async () => {
    await start()
    fireEvent.click(screen.getAllByRole('button', { name: az['nav.section.warehouse'] })[0])
    fireEvent.click(screen.getByRole('button', { name: 'Məhsullar' }))
    fireEvent.doubleClick(await screen.findByRole('cell', { name: 'Mal 1' }))
    await waitFor(() => expect(tab('Mal 1')).not.toBeNull())
    fireEvent.change(await screen.findByRole('textbox', { name: /^Name/ }), { target: { value: 'Mal 2' } })
    fireEvent.click(tab('Məhsullar')!)

    fireEvent.click(screen.getByRole('cell', { name: 'Mal 1' }))
    click(new RegExp(`^${az['journal.action.markDeleted']}`))

    const box = screen.getByRole('alertdialog')
    expect(box.textContent).toContain('pəncərəsində yadda saxlanılmamış dəyişiklik var')
    fireEvent.click(within(box).getByRole('button'))
    // Its window is on screen, with what was typed, and nothing was sent.
    expect(name().value).toBe('Mal 2')
    expect(writes).toEqual([])
  })
})

describe('a shop on the key figures (ERPCO-809)', () => {
  it.each([
    ['', false],
    [', also when the payments are open already', true],
  ])('opens the payments on its day total%s', async (_case, alreadyOpen) => {
    await start()
    if (alreadyOpen) {
      click(az['nav.item.paymentReceipts'])
      expect(screen.getByRole('tab', { name: az['dayTotal.tab'] }).getAttribute('aria-selected')).toBe('false')
    }
    fireEvent.click(screen.getAllByRole('button', { name: az['nav.section.reports'] })[0])
    fireEvent.click(screen.getByRole('button', { name: az['nav.item.dashboard'] }))
    fireEvent.click(await screen.findByRole('button', { name: 'Mağaza' }))

    await waitFor(() => expect(tab(az['nav.item.paymentReceipts'])).not.toBeNull())
    expect(screen.getByRole('tab', { name: az['dayTotal.tab'] }).getAttribute('aria-selected')).toBe('true')
    await waitFor(() => expect(screen.getByLabelText<HTMLSelectElement>(az['payment.till']).value).toBe('w-2'))
  })
})
