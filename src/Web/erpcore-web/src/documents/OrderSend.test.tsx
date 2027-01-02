import { cleanup, fireEvent, screen, waitFor, within } from '@testing-library/react'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { resetUnsavedChanges } from '../unsaved'
import { SalesOrders } from './SalesOrders'
import { json, preview, stubApi, wrap } from './testing'
import { InWindows } from './testingWindows'

/* Sending the goods of a customer order to its shop (plan H, H1w): the send window and what a transfer changes on the order. */

const signedIn = vi.hoisted(() => ({ permissions: [] as string[] }))
vi.mock('../auth/AuthProvider', () => ({
  useAuth: () => ({ user: { userId: 'u-1', permissions: signedIn.permissions } }),
}))
vi.mock('./ReferenceSelect', async () => await import('./testingSelect'))
vi.mock('../metadata/useRecordNames', () => ({
  useRecordNames: () => ({}),
  useRecordSummaries: () => ({ 'p-1': { name: 'Mal 1', code: 'K-001', unit: 'PCE' }, 'p-2': { name: 'Mal 2' } }),
}))

beforeEach(() => {
  resetUnsavedChanges()
  signedIn.permissions = ['sales.read', 'sales.write', 'sales.order_transfer', 'inventory.read', 'catalog.read']
})
afterEach(() => {
  cleanup()
  vi.unstubAllGlobals()
})

const ORDER = '/api/sales/orders/o-1'
const SEND = `${ORDER}/transfer`
const line = (no: number, quantity: string) => ({
  id: `ol-${no}`,
  lineNo: no,
  productId: `p-${no}`,
  productName: `Mal ${no}`,
  unitCode: 'PCE',
  quantity,
  openQuantity: quantity,
  unitPrice: '10.00',
  discountPercent: '0',
})
const goods = (no: number, quantity: string, moved: string, inTransit: string, leftToSend: string) => ({
  productId: `p-${no}`,
  productName: `Mal ${no}`,
  quantity,
  moved,
  inTransit,
  leftToSend,
})
const order = (patch: object = {}) => ({
  id: 'o-1',
  number: 'ZAM/2026/0044',
  customerId: 'c-1',
  customerName: 'Demo Müştəri MMC',
  orderDate: '2026-12-25',
  warehouseId: 'w-shop',
  status: 'draft',
  invoiceId: null as string | null,
  invoices: [] as object[],
  markedForDeletion: false,
  version: 2,
  lines: [line(1, '10'), line(2, '3')],
  transfers: [] as object[],
  toSend: [goods(1, '10', '0', '0', '10'), goods(2, '3', '0', '0', '3')],
  sold: 'none',
  moved: 'none',
  ...patch,
})
const sentOnce = (patch: object = {}) =>
  order({
    transfers: [{ documentId: 't-1', number: 'YR/2026/0014', documentDate: '2026-12-25' }],
    toSend: [goods(1, '10', '4', '2', '4'), goods(2, '3', '0', '0', '3')],
    ...patch,
  })

function api(current: () => object, answers: Record<string, () => Response | Promise<Response>> = {}) {
  return stubApi({
    'GET /api/sales/orders': () => json(200, [current()]),
    [`GET ${ORDER}`]: () => json(200, current()),
    'GET /api/identity/company': () => json(200, { baseCurrency: 'AZN' }),
    'POST /api/sales/invoices/preview': () => json(200, preview),
    'GET /api/inventory/warehouses': () =>
      json(200, [
        { id: 'w-1', code: 'A', name: 'Əsas anbar', isActive: true, kind: 'warehouse' },
        { id: 'w-shop', code: 'M', name: 'Mərkəz mağazası', isActive: true, kind: 'shop' },
      ]),
    'GET /api/inventory/stock': () => json(200, [{ productId: 'p-1', warehouseId: 'w-1', quantity: '25' }]),
    'GET /api/inventory/documents/t-1': () =>
      json(200, {
        id: 't-1',
        kind: 'transfer',
        number: 'YR/2026/0014',
        documentDate: '2026-12-25',
        status: 'posted',
        warehouseId: 'w-1',
        targetWarehouseId: 'w-shop',
        transitState: 'open',
        lines: [{ lineNo: 1, productId: 'p-1', quantity: '2', open: '2' }],
      }),
    [`POST ${SEND}`]: () => json(201, { documentId: 't-2', number: 'YR/2026/0015' }),
    ...answers,
  })
}

async function openOrder(openItem?: (section: string, item: string, record?: string) => void) {
  wrap(<InWindows openItem={openItem}><SalesOrders /></InWindows>)
  fireEvent.doubleClick((await screen.findByText('Demo Müştəri MMC')).closest('tr')!)
  await screen.findByRole('heading', { name: /^Sifariş/ })
}

async function sendWindow() {
  fireEvent.click(screen.getByRole('button', { name: 'Əsasında yarat ▾' }))
  fireEvent.click(await screen.findByRole('menuitem', { name: 'Anbarlar arası yerdəyişmə' }))
  return screen.findByRole('dialog', { name: 'Anbarlar arası yerdəyişmə' })
}

const quantity = (dialog: HTMLElement, product: string) =>
  within(dialog).getByRole<HTMLInputElement>('textbox', { name: `${product}: indi göndərilən miqdar` })
const row = (dialog: HTMLElement, product: string) => within(dialog).getByText(product).closest('tr')!

describe('sending an order to its shop', () => {
  it('offers the transfer only with the right to send', async () => {
    signedIn.permissions = ['sales.read', 'sales.write']
    api(() => order())
    await openOrder()
    fireEvent.click(screen.getByRole('button', { name: 'Əsasında yarat ▾' }))
    expect(await screen.findByRole('menuitem', { name: 'Satış qaiməsi' })).toBeTruthy()
    expect(screen.queryByRole('menuitem', { name: 'Anbarlar arası yerdəyişmə' })).toBeNull()
  })

  it('sends what is ticked and typed from the company warehouse to the shop, then reads the order again', async () => {
    let current = order()
    const calls = api(() => current, {
      [`POST ${SEND}`]: () => {
        current = sentOnce()
        return json(201, { documentId: 't-1', number: 'YR/2026/0014' })
      },
    })
    signedIn.permissions = [...signedIn.permissions, 'inventory.write']
    await openOrder(vi.fn())
    const dialog = await sendWindow()

    // The one warehouse that is not a shop is chosen; the shop is where the goods go.
    await waitFor(() => expect(within(dialog).getByRole<HTMLSelectElement>('combobox').value).toBe('w-1'))
    expect(within(dialog).getByDisplayValue('Mərkəz mağazası')).toBeTruthy()
    expect(dialog.closest('.modal-frame')!.classList.contains('order-lines-window')).toBe(true)
    await waitFor(() => expect(row(dialog, 'Mal 1').textContent).toContain('25'))
    expect(quantity(dialog, 'Mal 1').value).toBe('10')
    expect(calls.sent('GET', '/api/inventory/stock')[0].query.get('warehouseId')).toBe('w-1')

    fireEvent.change(quantity(dialog, 'Mal 1'), { target: { value: '6' } })
    fireEvent.click(within(dialog).getByRole('checkbox', { name: 'Göndər: Mal 2' }))
    fireEvent.click(within(dialog).getByRole('button', { name: /^Göndər/ }))

    await waitFor(() => expect(calls.sent('POST', SEND)).toHaveLength(1))
    expect(calls.sent('POST', SEND)[0].body).toEqual({ fromWarehouseId: 'w-1', lines: [{ productId: 'p-1', quantity: '6' }] })
    expect(calls.sent('POST', SEND)[0].key).not.toBeNull()
    expect(await screen.findByRole('button', { name: 'YR/2026/0014' })).toBeTruthy()
    expect(screen.queryByRole('dialog')).toBeNull()
  })

  it('refuses more than is left without asking the server', async () => {
    const calls = api(() => order())
    await openOrder()
    const dialog = await sendWindow()
    await waitFor(() => expect(within(dialog).getByRole<HTMLSelectElement>('combobox').value).toBe('w-1'))
    fireEvent.change(quantity(dialog, 'Mal 2'), { target: { value: '4' } })
    fireEvent.click(within(dialog).getByRole('button', { name: /^Göndər/ }))
    expect(await within(dialog).findByText('Göndəriləcək cəmi 3 qalıb.')).toBeTruthy()
    expect(calls.sent('POST', SEND)).toHaveLength(0)
  })

  it('refuses a quantity finer than 4 decimals without asking the server (ERPCO-971)', async () => {
    const calls = api(() => order())
    await openOrder()
    const dialog = await sendWindow()
    await waitFor(() => expect(within(dialog).getByRole<HTMLSelectElement>('combobox').value).toBe('w-1'))
    fireEvent.change(quantity(dialog, 'Mal 2'), { target: { value: '1,00005' } })
    fireEvent.click(within(dialog).getByRole('button', { name: /^Göndər/ }))
    expect(await within(dialog).findByText('Ən çoxu 4 onluq rəqəmi olan miqdar yazın.')).toBeTruthy()
    expect(calls.sent('POST', SEND)).toHaveLength(0)
  })

  it('reads the order again when the server says less is left, and cuts what was typed', async () => {
    let current = order()
    api(() => current, {
      [`POST ${SEND}`]: () => {
        current = order({ toSend: [goods(1, '10', '0', '6', '4'), goods(2, '3', '0', '0', '3')] })
        return json(409, { code: 'sales.order_quantity_exceeded', title: 'Line 1: only 4 is left to send.' })
      },
    })
    await openOrder()
    const dialog = await sendWindow()
    await waitFor(() => expect(within(dialog).getByRole<HTMLSelectElement>('combobox').value).toBe('w-1'))
    fireEvent.change(quantity(dialog, 'Mal 1'), { target: { value: '7' } })
    fireEvent.click(within(dialog).getByRole('button', { name: /^Göndər/ }))

    expect(await within(dialog).findByText('Siz 7 yazmışdınız.')).toBeTruthy()
    expect(quantity(dialog, 'Mal 1').value).toBe('4')
    expect(within(dialog).getByText(/yenidən «Göndər» düyməsini basın/)).toBeTruthy()
  })

  it('says under the line which goods the warehouse is short of', async () => {
    api(() => order(), {
      [`POST ${SEND}`]: () =>
        json(409, {
          code: 'inventory.insufficient_stock',
          title: 'Not enough stock',
          productId: 'p-2',
          productCode: 'K-002',
          productName: 'Mal 2',
          available: '1',
          requested: '3',
        }),
    })
    await openOrder()
    const dialog = await sendWindow()
    await waitFor(() => expect(within(dialog).getByRole<HTMLSelectElement>('combobox').value).toBe('w-1'))
    fireEvent.click(within(dialog).getByRole('button', { name: /^Göndər/ }))
    await waitFor(() => expect(quantity(dialog, 'Mal 2').getAttribute('aria-invalid')).toBe('true'))
    expect(quantity(dialog, 'Mal 1').getAttribute('aria-invalid')).not.toBe('true')
    expect(dialog.querySelector('.sell-note .error')!.textContent).toContain('Mal 2')
  })

  it('names the goods of the line a refusal points at (decision 174)', async () => {
    api(() => order(), {
      [`POST ${SEND}`]: () =>
        json(409, { code: 'sales.lines_invalid', title: 'Refused.', errors: { '/lines/1/quantity': ['A quantity above 0.'] } }),
    })
    await openOrder()
    const dialog = await sendWindow()
    await waitFor(() => expect(within(dialog).getByRole<HTMLSelectElement>('combobox').value).toBe('w-1'))
    fireEvent.click(within(dialog).getByRole('button', { name: /^Göndər/ }))
    await waitFor(() => expect(quantity(dialog, 'Mal 2').getAttribute('aria-invalid')).toBe('true'))
    expect(within(dialog).getByRole('alert').textContent).toContain('Göndərmək alınmadı: Mal 2: ')
  })

  it('asks for the series of goods kept by series before anything is sent', async () => {
    const calls = api(() => order(), {
      'GET /api/catalog/products/p-1/characteristic-tracking': () => json(200, { isTracked: true, isSwitchedOn: true }),
      'GET /api/catalog/products/p-2/characteristic-tracking': () => json(200, { isTracked: false, isSwitchedOn: true }),
      'GET /api/catalog/products/p-1/characteristics': () =>
        json(200, [{ id: 's-1', value: 'L-2409', isActive: true, version: 1 }]),
      'GET /api/inventory/stock/characteristics': () => json(200, []),
    })
    await openOrder()
    const dialog = await sendWindow()
    await waitFor(() => expect(within(dialog).getByRole<HTMLSelectElement>('combobox', { name: 'Haradan (anbar)' }).value).toBe('w-1'))
    await waitFor(() => expect(within(dialog).getByText('Mal 1').closest('td')!.textContent).toContain('Seriya'))
    fireEvent.click(within(dialog).getByRole('button', { name: /^Göndər/ }))
    expect(await within(dialog).findByText('Seriya seçin')).toBeTruthy()
    expect(calls.sent('POST', SEND)).toHaveLength(0)
  })

  it('leaves the focus where the user types while a series is still not chosen (GH #1555)', async () => {
    api(() => order(), {
      'GET /api/catalog/products/p-1/characteristic-tracking': () => json(200, { isTracked: true, isSwitchedOn: true }),
      'GET /api/catalog/products/p-2/characteristic-tracking': () => json(200, { isTracked: false, isSwitchedOn: true }),
      'GET /api/catalog/products/p-1/characteristics': () =>
        json(200, [{ id: 's-1', value: 'L-2409', isActive: true, version: 1 }]),
      'GET /api/inventory/stock/characteristics': () => json(200, []),
    })
    await openOrder()
    const dialog = await sendWindow()
    await waitFor(() => expect(within(dialog).getByRole<HTMLSelectElement>('combobox', { name: 'Haradan (anbar)' }).value).toBe('w-1'))
    await waitFor(() => expect(within(dialog).getByText('Mal 1').closest('td')!.textContent).toContain('Seriya'))
    fireEvent.click(within(dialog).getByRole('button', { name: /^Göndər/ }))
    const series = within(dialog).getByText('Mal 1').closest('td')!.querySelector('input')!
    expect(document.activeElement).toBe(series)
    quantity(dialog, 'Mal 2').focus()
    fireEvent.change(quantity(dialog, 'Mal 2'), { target: { value: '2' } })
    expect(document.activeElement).toBe(quantity(dialog, 'Mal 2'))
  })

  it('names the other row that takes a series and dims what is then short (ERPCO-1133)', async () => {
    // Line 1 was ordered with its series, line 2 of the same goods without one.
    api(() => order({ toSend: [{ ...goods(1, '3', '0', '0', '3'), characteristicId: 's-1', characteristic: 'L-2409' }, goods(1, '2', '0', '0', '2')] }), {
      'GET /api/catalog/products/p-1/characteristic-tracking': () => json(200, { isTracked: true, isSwitchedOn: true }),
      'GET /api/catalog/products/p-2/characteristic-tracking': () => json(200, { isTracked: false, isSwitchedOn: true }),
      'GET /api/catalog/products/p-1/characteristics': () =>
        json(200, [{ id: 's-1', value: 'L-2409', isActive: true, version: 1 }]),
      'GET /api/inventory/stock/characteristics': () =>
        json(200, [
          { productId: 'p-1', warehouseId: 'w-1', characteristicId: 's-1', characteristic: 'L-2409', isActive: true, quantity: '4' },
        ]),
    })
    await openOrder()
    const dialog = await sendWindow()
    const series = await within(dialog).findByRole('combobox', { name: 'Seriya: Mal 1' })
    await waitFor(() => expect(within(dialog).getByRole<HTMLSelectElement>('combobox', { name: 'Haradan (anbar)' }).value).toBe('w-1'))

    fireEvent.focus(series)

    const option = await within(dialog).findByRole('option', { name: /L-2409/ })
    expect(option.textContent).toContain('Bu seriya artıq 1-ci sətirdə var.')
    expect(option.hasAttribute('data-short')).toBe(true)
  })

  it('numbers its rows, which are not the order’s lines, and names those numbers (ERPCO-1133)', async () => {
    // Line 1 of the order is a service, which has no row here: line 2, with the series, is the first row.
    api(() => order({
      toSend: [{ ...goods(1, '3', '0', '0', '3'), characteristicId: 's-1', characteristic: 'L-2409' }, goods(1, '2', '0', '0', '2')],
      lines: [line(2, '1'), line(1, '3'), { ...line(1, '2'), id: 'ol-3', lineNo: 3 }] }), {
      'GET /api/catalog/products/p-1/characteristic-tracking': () => json(200, { isTracked: true, isSwitchedOn: true }),
      'GET /api/catalog/products/p-2/characteristic-tracking': () => json(200, { isTracked: false, isSwitchedOn: true }),
      'GET /api/catalog/products/p-1/characteristics': () =>
        json(200, [{ id: 's-1', value: 'L-2409', isActive: true, version: 1 }]),
      'GET /api/inventory/stock/characteristics': () =>
        json(200, [
          { productId: 'p-1', warehouseId: 'w-1', characteristicId: 's-1', characteristic: 'L-2409', isActive: true, quantity: '4' },
        ]),
    })
    await openOrder()
    const dialog = await sendWindow()
    const series = await within(dialog).findByRole('combobox', { name: 'Seriya: Mal 1' })

    const numbers = [...dialog.querySelectorAll('.sell-number')].map((number) => number.textContent)
    expect(numbers).toEqual(['1.', '2.'])

    fireEvent.focus(series)
    const option = await within(dialog).findByRole('option', { name: /L-2409/ })
    expect(option.textContent).toContain('Bu seriya artıq 1-ci sətirdə var.')
  })

  it('asks for a source when the company has several warehouses', async () => {
    const calls = api(() => order(), {
      'GET /api/inventory/warehouses': () =>
        json(200, [
          { id: 'w-1', code: 'A', name: 'Əsas anbar', isActive: true, kind: 'warehouse' },
          { id: 'w-2', code: 'B', name: 'İkinci anbar', isActive: true, kind: 'warehouse' },
          { id: 'w-shop', code: 'M', name: 'Mərkəz mağazası', isActive: true, kind: 'shop' },
        ]),
    })
    await openOrder()
    const dialog = await sendWindow()
    const from = within(dialog).getByRole<HTMLSelectElement>('combobox')
    await waitFor(() => expect(from.options).toHaveLength(3))
    expect(from.value).toBe('')
    expect([...from.options].map((option) => option.textContent)).not.toContain('Mərkəz mağazası')
    fireEvent.click(within(dialog).getByRole('button', { name: /^Göndər/ }))
    expect(within(dialog).getByRole('alert').textContent).toContain('Haradan (anbar)')
    expect(calls.sent('POST', SEND)).toHaveLength(0)
  })

  it('says whether the goods wait to be received, only as far as this member may know', async () => {
    api(() => order())
    await openOrder()
    let dialog = await sendWindow()
    expect(within(dialog).getByText('Sənədi dəyişmək və ya ləğv etmək olmayacaq.')).toBeTruthy()
    cleanup()
    vi.unstubAllGlobals()

    signedIn.permissions = [...signedIn.permissions, 'inventory.settings.manage']
    api(() => order(), {
      'GET /api/inventory/settings': () => json(200, { requireTransferReceipt: false }),
    })
    await openOrder()
    dialog = await sendWindow()
    expect(await within(dialog).findByText(/^Mal dərhal yerdəyişdiriləcək/)).toBeTruthy()
    expect(within(dialog).getByRole('button', { name: /^Göndər/ })).toBeTruthy()
  })
})

describe('an order that was just saved', () => {
  // The answer to a save carries no `toSend` and no states; only the read of one order does.
  const saved = () => json(200, order({ toSend: undefined, sold: undefined, moved: undefined, version: 3 }))
  const save = async () => {
    fireEvent.change(screen.getByRole('textbox', { name: 'Şərh' }), { target: { value: 'Sabah' } })
    fireEvent.click(screen.getByRole('button', { name: 'Yadda saxla' }))
    await screen.findByText('Yadda saxlandı.')
    fireEvent.click(screen.getByRole('button', { name: 'Əsasında yarat ▾' }))
  }

  it('offers the transfer at once', async () => {
    const calls = api(() => order(), { [`PUT ${ORDER}`]: saved })
    await openOrder()
    await save()
    expect(await screen.findByRole('menuitem', { name: 'Anbarlar arası yerdəyişmə' })).toBeTruthy()
    expect(calls.sent('GET', ORDER)).toHaveLength(2)
  })

  it('is still saved where it cannot be read again', async () => {
    let failing = false
    api(() => order(), {
      [`GET ${ORDER}`]: () => (failing ? json(500, {}) : json(200, order())),
      [`PUT ${ORDER}`]: () => {
        failing = true
        return saved()
      },
    })
    await openOrder()
    await save()
    expect(screen.queryByRole('alert')).toBeNull()
  })
})

describe('an order goods were sent for', () => {
  it('names its transfers without opening them for a member who cannot open a transfer', async () => {
    api(() => sentOnce({ toSend: [goods(1, '10', '10', '0', '0'), goods(2, '3', '3', '0', '0')] }))
    await openOrder(vi.fn())
    const sent = screen.getByRole('table', { name: 'Sifarişin yerdəyişmələri' })
    expect(within(sent).getByText('YR/2026/0014')).toBeTruthy()
    expect(within(sent).queryByRole('button')).toBeNull()
    const dialog = await sendWindow()
    expect(within(dialog).getByText(/YR\/2026\/0014/)).toBeTruthy()
    expect(within(dialog).queryByRole('button', { name: 'YR/2026/0014' })).toBeNull()
  })

  it('is locked and shows what moved and each transfer, which opens', async () => {
    signedIn.permissions = [...signedIn.permissions, 'inventory.write']
    const openItem = vi.fn()
    api(() => sentOnce())
    await openOrder(openItem)

    const save = screen.getByRole('button', { name: 'Yadda saxla' })
    expect(save.getAttribute('aria-disabled')).toBe('true')
    expect(save.getAttribute('title')).toBe('Bu sifariş üzrə mal göndərilib; sifarişi dəyişdirmək olmur.')
    // Once, in the line under the buttons (UI Designer's look of 26 Dec).
    expect(document.querySelector('.window-pane:not([hidden]) .off-reasons')!.textContent).toContain('sifarişi dəyişdirmək olmur: Yadda saxla')
    expect(document.querySelector('.state-locked')).toBeNull()
    const lines = screen.getAllByRole('table')[0]
    expect(within(lines).getByRole('columnheader', { name: 'Göndərilib' })).toBeTruthy()
    const figures = (label: string) => [...lines.querySelectorAll(`tbody td[data-label="${label}"]`)].map((cell) => cell.textContent)
    expect(figures('Göndərilib')).toEqual(['4', '0'])
    expect(figures('Yolda')).toEqual(['2', '0'])

    const sent = screen.getByRole('table', { name: 'Sifarişin yerdəyişmələri' })
    expect(await within(sent).findByText('Əsas anbar')).toBeTruthy()
    expect(within(sent).getByText('Yolda', { selector: '.state span' })).toBeTruthy()
    fireEvent.click(within(sent).getByRole('button', { name: 'YR/2026/0014' }))
    expect(openItem).toHaveBeenCalledWith('warehouse', 'warehouse.transfer', 't-1')
  })

  it('says why it is locked to a member who has no Save button', async () => {
    signedIn.permissions = ['sales.read', 'inventory.read', 'catalog.read']
    api(() => sentOnce())
    await openOrder()

    expect(screen.queryByRole('button', { name: 'Yadda saxla' })).toBeNull()
    expect(screen.getByText('Bu sifariş üzrə mal göndərilib; sifarişi dəyişdirmək olmur.', { selector: '.state-locked, .state-locked *' })).toBeTruthy()
  })

  it('cannot be marked while goods are on the way', async () => {
    api(() => sentOnce())
    await openOrder()
    const mark = screen.getByRole('button', { name: 'Silinməyə işarələ' })
    expect(mark.getAttribute('aria-disabled')).toBe('true')
    expect(mark.getAttribute('title')).toBe('Sifarişin yolda olan malı var: əvvəlcə onu qəbul edin.')
    fireEvent.click(mark)
    expect(screen.queryByRole('dialog')).toBeNull()
  })

  it('still offers the transfer of an invoiced order that has goods left, and only that', async () => {
    api(() => sentOnce({ status: 'invoiced' }))
    await openOrder()
    fireEvent.click(screen.getByRole('button', { name: 'Əsasında yarat ▾' }))
    expect(await screen.findByRole('menuitem', { name: 'Anbarlar arası yerdəyişmə' })).toBeTruthy()
    expect(screen.queryByRole('menuitem', { name: 'Satış qaiməsi' })).toBeNull()
  })

  it('lists its transfers where nothing is left to send', async () => {
    signedIn.permissions = [...signedIn.permissions, 'inventory.write']
    api(() => sentOnce({ toSend: [goods(1, '10', '10', '0', '0'), goods(2, '3', '3', '0', '0')] }))
    await openOrder(vi.fn())
    const dialog = await sendWindow()
    expect(within(dialog).getByText('Bu sifarişdə göndəriləcək mal qalmayıb.')).toBeTruthy()
    expect(within(dialog).getByRole('button', { name: 'YR/2026/0014' })).toBeTruthy()
    expect(within(dialog).queryByRole('textbox')).toBeNull()
  })
})
