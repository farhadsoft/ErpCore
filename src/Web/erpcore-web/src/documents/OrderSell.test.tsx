import { act, cleanup, fireEvent, screen, waitFor, within } from '@testing-library/react'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { useDocuments } from '../components/documentWindows'
import az from '../locales/az.json'
import { resetUnsavedChanges } from '../unsaved'
import { SalesOrders } from './SalesOrders'
import { json, preview, stored, stubApi, wrap } from './testing'
import { InWindows } from './testingWindows'

/* Selling an order in parts (plan H, H2w): the "Sell" window, the order's invoices and what an order with an invoice locks. */

const signedIn = vi.hoisted(() => ({ scope: {} as object }))
vi.mock('../auth/AuthProvider', () => ({
  useAuth: () => ({ user: { userId: 'u-1', permissions: ['sales.write'], ...signedIn.scope } }),
}))
vi.mock('./ReferenceSelect', async () => await import('./testingSelect'))
vi.mock('../metadata/useRecordNames', () => ({
  useRecordNames: () => ({}),
  useRecordSummaries: () => ({ 'p-1': { name: 'Mal 1', code: 'K-001' } }),
}))

beforeEach(() => resetUnsavedChanges())
afterEach(() => {
  cleanup()
  vi.unstubAllGlobals()
  signedIn.scope = {}
})

const ORDER = '/api/sales/orders/o-1'
const line = (no: number, quantity: string, openQuantity: string) => ({
  id: `ol-${no}`,
  lineNo: no,
  productId: `p-${no}`,
  productName: `Mal ${no}`,
  unitCode: 'PCE',
  quantity,
  openQuantity,
  unitPrice: '10.00',
  discountPercent: '0',
})
const invoice = (id: string, patch: object = {}) => ({
  id,
  number: null as string | null,
  status: 'draft',
  issueDate: '2026-12-20',
  warehouseId: 'w-1',
  markedForDeletion: false,
  ...patch,
})
const posted = (id: string, number: string) => invoice(id, { status: 'posted', number })
const order = (patch: object = {}) => ({
  id: 'o-1',
  customerId: 'c-1',
  customerName: 'Demo Müştəri MMC',
  orderDate: '2026-12-05',
  warehouseId: 'w-1',
  status: 'draft',
  invoiceId: null as string | null,
  invoices: [] as ReturnType<typeof invoice>[],
  markedForDeletion: false,
  version: 2,
  lines: [line(1, '10', '10'), line(2, '3', '3')],
  ...patch,
})
const partSold = (patch: object = {}) =>
  order({ invoiceId: 'i-1', invoices: [invoice('i-1')], lines: [line(1, '10', '6'), line(2, '3', '0')], ...patch })

function api(current: () => object, answers: Record<string, () => Response | Promise<Response>> = {}) {
  return stubApi({
    'GET /api/sales/orders': () => json(200, [current()]),
    [`GET ${ORDER}`]: () => json(200, current()),
    'GET /api/identity/company': () => json(200, { baseCurrency: 'AZN' }),
    'POST /api/sales/invoices/preview': () => json(200, preview),
    'GET /api/sales/invoices/i-1': () => json(200, stored({ orderId: 'o-1' })),
    ...answers,
  })
}

async function openOrder() {
  wrap(<InWindows><SalesOrders /></InWindows>)
  fireEvent.doubleClick((await screen.findByText('Demo Müştəri MMC')).closest('tr')!)
  await screen.findByRole('heading', { name: /^Sifariş/ })
}

async function sellWindow() {
  fireEvent.click(screen.getByRole('button', { name: 'Əsasında yarat ▾' }))
  fireEvent.click(await screen.findByRole('menuitem', { name: 'Satış qaiməsi' }))
  const dialog = await screen.findByRole('dialog', { name: 'Satış qaiməsi' })
  // The wider window (UI Designer's look of 26 Dec).
  expect(dialog.closest('.modal-frame')!.classList.contains('order-lines-window')).toBe(true)
  await waitFor(() => expect(dialog.querySelector<HTMLInputElement>('input[type="date"]')!.value).not.toBe(''))
  return dialog
}

const quantityName = (no: number) => `Mal ${no}: indi satılan miqdar`
const quantity = (dialog: HTMLElement, no: number) => within(dialog).getByRole<HTMLInputElement>('textbox', { name: quantityName(no) })
const enter = (dialog: HTMLElement, no: number, value: string) => fireEvent.change(quantity(dialog, no), { target: { value } })
const tick = (dialog: HTMLElement, no: number) => within(dialog).getByRole<HTMLInputElement>('checkbox', { name: `Sat: Mal ${no}` })
const all = (dialog: HTMLElement) => within(dialog).getByRole<HTMLInputElement>('checkbox', { name: az['order.sell.all'] })
/** What the line of `Mal no` and the note under it say. */
const row = (dialog: HTMLElement, no: number) => within(dialog).getByText(`Mal ${no}`).closest('tbody')!
const cell = (dialog: HTMLElement, no: number, column: keyof typeof az) =>
  row(dialog, no).querySelector(`td[data-label="${az[column]}"]`)!.textContent
const createButton = (dialog: HTMLElement) => within(dialog).getByRole<HTMLButtonElement>('button', { name: 'Yarat' })
const create = (dialog: HTMLElement) => fireEvent.click(createButton(dialog))
const sent = (server: ReturnType<typeof api>) => server.sent('POST', `${ORDER}/invoice`)
const lines = (server: ReturnType<typeof api>, at = 0) => (sent(server)[at].body as { lines: unknown }).lines
const made = { [`POST ${ORDER}/invoice`]: () => json(201, stored({ orderId: 'o-1' })) }
const invoiceOpened = () => screen.findByRole('heading', { name: 'Qaimə (qaralama)' })
/** A refused request: the first press gets `body`, the next one the invoice. `onRefused` changes what the server holds. */
function refusedOnce(body: object, onRefused: () => void = () => {}) {
  let refused = false
  return {
    [`POST ${ORDER}/invoice`]: () => {
      if (refused) return json(201, stored({ orderId: 'o-1' }))
      refused = true
      onRefused()
      return json(409, { title: 'Refused.', ...body })
    },
  }
}

describe('the Sell window', () => {
  it('refuses a quantity finer than 4 decimals under its line and sends nothing (ERPCO-971)', async () => {
    const server = api(() => order({ lines: [line(1, '10', '4')] }), made)
    await openOrder()
    const dialog = await sellWindow()
    enter(dialog, 1, '1,00005')
    create(dialog)
    expect(row(dialog, 1).textContent).toContain(az['order.sell.decimals'])
    expect(quantity(dialog, 1).getAttribute('aria-invalid')).toBe('true')
    expect(sent(server)).toHaveLength(0)
  })

  it('opens with every open line ticked and sends them with the version and a key, never a price', async () => {
    const server = api(() => order({ lines: [line(1, '10', '6'), line(2, '3', '3'), line(3, '5', '0')] }), made)
    await openOrder()
    const dialog = await sellWindow()
    expect([quantity(dialog, 1).value, quantity(dialog, 2).value]).toEqual(['6', '3'])
    expect([tick(dialog, 1).checked, tick(dialog, 2).checked, all(dialog).checked]).toEqual([true, true, true])
    expect(row(dialog, 1).textContent).toContain('K-001')
    expect(within(dialog).getByText(az['order.sell.drafts'])).toBeTruthy()
    expect([
      cell(dialog, 1, 'order.sell.col.ordered'),
      cell(dialog, 1, 'order.sell.col.sold'),
      cell(dialog, 1, 'order.sell.col.open'),
    ]).toEqual(['10', '4', '6'])
    // Nothing of the third line is left: it is shown, muted, with no box and nothing to type.
    expect(row(dialog, 3).getAttribute('data-closed')).toBe('true')
    expect(within(row(dialog, 3)).queryByRole('checkbox')).toBeNull()
    expect(within(row(dialog, 3)).queryByRole('textbox')).toBeNull()
    create(dialog)
    await invoiceOpened()
    expect(sent(server)[0].body).toEqual({
      issueDate: expect.any(String),
      warehouseId: 'w-1',
      version: 2,
      lines: [
        { orderLineId: 'ol-1', quantity: '6' },
        { orderLineId: 'ol-2', quantity: '3' },
      ],
    })
    expect(sent(server)[0].key).toBeTruthy()
  })

  it('says that drafts count as sold only once something of the order is sold', async () => {
    api(() => order({ lines: [line(1, '10.0000', '10'), line(2, '3', '3')] }))
    await openOrder()
    const dialog = await sellWindow()
    expect(within(dialog).queryByText(az['order.sell.drafts'])).toBeNull()
  })

  it('sends only the ticked lines, with what was typed', async () => {
    const server = api(() => order(), made)
    await openOrder()
    const dialog = await sellWindow()
    enter(dialog, 1, '2,5')
    // An unticked line says nothing about its quantity.
    enter(dialog, 2, '99')
    fireEvent.click(tick(dialog, 2))
    create(dialog)
    await invoiceOpened()
    expect(lines(server)).toEqual([{ orderLineId: 'ol-1', quantity: '2.5' }])
  })

  it('clears and sets every line with "All lines", and sends nothing while none is chosen', async () => {
    const server = api(() => order(), made)
    await openOrder()
    const dialog = await sellWindow()
    fireEvent.click(all(dialog))
    expect([tick(dialog, 1).checked, tick(dialog, 2).checked]).toEqual([false, false])
    create(dialog)
    expect(within(dialog).getByRole('alert').textContent).toBe(az['order.sell.nothing'])
    expect(sent(server)).toHaveLength(0)
    fireEvent.click(all(dialog))
    expect([tick(dialog, 1).checked, tick(dialog, 2).checked]).toEqual([true, true])
  })

  it('leaves the focus where the user types while a line is corrected', async () => {
    api(() => order({ lines: [line(1, '10', '4'), line(2, '3', '3')] }), made)
    await openOrder()
    const dialog = await sellWindow()
    enter(dialog, 1, '7')
    enter(dialog, 2, '0')
    create(dialog)
    expect(document.activeElement).toBe(quantity(dialog, 1))
    // Its note goes with the first character, and the other line is still wrong: the next character must not land there.
    enter(dialog, 1, '3')
    expect(document.activeElement).toBe(quantity(dialog, 1))
    // The next press goes to what is still wrong.
    create(dialog)
    expect(document.activeElement).toBe(quantity(dialog, 2))
  })

  it('names only the empty box, the date or the warehouse, and puts the cursor in it (decision 174)', async () => {
    const server = api(() => order(), made)
    await openOrder()
    const dialog = await sellWindow()
    const date = dialog.querySelector<HTMLInputElement>('input[type="date"]')!

    fireEvent.change(date, { target: { value: '' } })
    create(dialog)
    await within(dialog).findByText(az['order.invoice.incomplete.date'])
    expect(document.activeElement).toBe(date)
    expect(sent(server)).toHaveLength(0)
  })

  it('asks a member with no warehouse on the order only for the warehouse (decision 174)', async () => {
    const server = api(() => order({ warehouseId: null }), made)
    await openOrder()
    const dialog = await sellWindow()

    create(dialog)
    await within(dialog).findByText(az['order.invoice.incomplete.warehouse'])
    expect(document.activeElement).toBe(dialog.querySelector('.dialog-fields input'))
    expect(sent(server)).toHaveLength(0)
  })

  it('says under each line what is wrong with its quantity and sends nothing', async () => {
    const server = api(() => order({ lines: [line(1, '10', '4'), line(2, '3', '3')] }), made)
    await openOrder()
    const dialog = await sellWindow()
    enter(dialog, 1, '7')
    enter(dialog, 2, '0')
    create(dialog)
    expect(row(dialog, 1).textContent).toContain('Yalnız 4 qalıb.')
    expect(row(dialog, 2).textContent).toContain(az['order.sell.zero'])
    expect(quantity(dialog, 1).getAttribute('aria-invalid')).toBe('true')
    expect(document.activeElement).toBe(quantity(dialog, 1))
    enter(dialog, 2, '')
    create(dialog)
    expect(row(dialog, 2).textContent).toContain(az['order.sell.zero'])
    expect(sent(server)).toHaveLength(0)
  })

  it('takes no second press and no edit while the invoice is being made', async () => {
    let answer!: (response: Response) => void
    const server = api(() => order(), {
      [`POST ${ORDER}/invoice`]: () => new Promise<Response>((resolve) => (answer = resolve)),
    })
    await openOrder()
    const dialog = await sellWindow()
    create(dialog)
    expect(createButton(dialog).disabled).toBe(true)
    expect(quantity(dialog, 1).matches(':disabled')).toBe(true)
    expect(tick(dialog, 1).matches(':disabled')).toBe(true)
    fireEvent.submit(dialog.querySelector('form')!)
    expect(sent(server)).toHaveLength(1)
    await act(async () => answer(json(201, stored({ orderId: 'o-1' }))))
    await invoiceOpened()
  })

  it('reads the order again when less is left, cuts the quantity, says what it was and waits for a new press', async () => {
    let taken = false
    const meanwhile = invoice('i-7')
    const server = api(
      () => (taken ? order({ version: 3, invoices: [meanwhile], lines: [line(1, '10', '4'), line(2, '3', '3')] }) : order()),
      refusedOnce({ code: 'sales.order_quantity_exceeded', errors: { '/lines/0/quantity': ['Only 4 left.'] } }, () => (taken = true)),
    )
    await openOrder()
    const dialog = await sellWindow()
    enter(dialog, 1, '6')
    create(dialog)
    const notice = await within(dialog).findByRole('alert')
    expect(notice.textContent).toContain(az['order.sell.changed'])
    expect(within(notice).getByRole('button', { name: 'Qaimə Qaralama' })).toBeTruthy()
    expect(quantity(dialog, 1).value).toBe('4')
    expect(row(dialog, 1).textContent).toContain('Siz 6 yazmışdınız.')
    expect(quantity(dialog, 1).getAttribute('aria-invalid')).toBeNull()
    expect(sent(server)).toHaveLength(1)
    create(dialog)
    await invoiceOpened()
    expect(sent(server)[1].body).toMatchObject({ version: 3 })
    expect(sent(server)[1].key).not.toBe(sent(server)[0].key)
    expect(lines(server, 1)).toEqual([
      { orderLineId: 'ol-1', quantity: '4' },
      { orderLineId: 'ol-2', quantity: '3' },
    ])
  })

  it('names the goods of the line a refusal points at (decision 174)', async () => {
    api(() => order(), refusedOnce({ code: 'sales.lines_invalid', errors: { '/lines/1/quantity': ['A quantity above 0.'] } }))
    await openOrder()
    const dialog = await sellWindow()
    create(dialog)
    const notice = await within(dialog).findByRole('alert')
    expect(notice.textContent).toContain(`Mal 2: ${az['refusal.sales.lines_invalid']}`)
  })

  it('lets a box nobody typed in follow what is open now, and claims nothing was entered', async () => {
    let taken = false
    const server = api(
      () =>
        taken
          ? order({ version: 3, lines: [line(1, '10', '4'), line(2, '5', '5')] })
          : order({ lines: [line(1, '10', '10'), line(2, '5', '3')] }),
      refusedOnce({ code: 'sales.stale_version' }, () => (taken = true)),
    )
    await openOrder()
    const dialog = await sellWindow()
    create(dialog)
    await within(dialog).findByRole('alert')
    expect([quantity(dialog, 1).value, quantity(dialog, 2).value]).toEqual(['4', '5'])
    expect(dialog.textContent).not.toContain('yazmışdınız')
    create(dialog)
    await invoiceOpened()
    expect(lines(server, 1)).toEqual([
      { orderLineId: 'ol-1', quantity: '4' },
      { orderLineId: 'ol-2', quantity: '5' },
    ])
  })

  it('keeps ticks and typed quantities when the order changed elsewhere', async () => {
    let changed = false
    const server = api(
      () => order({ version: changed ? 3 : 2 }),
      refusedOnce({ code: 'sales.stale_version' }, () => (changed = true)),
    )
    await openOrder()
    const dialog = await sellWindow()
    enter(dialog, 1, '4')
    fireEvent.click(tick(dialog, 2))
    create(dialog)
    await within(dialog).findByRole('alert')
    expect([quantity(dialog, 1).value, tick(dialog, 2).checked]).toEqual(['4', false])
    create(dialog)
    await invoiceOpened()
    expect(sent(server)[1].body).toMatchObject({ version: 3 })
    expect(lines(server, 1)).toEqual([{ orderLineId: 'ol-1', quantity: '4' }])
  })

  it('keeps ticks and typed quantities when the order was saved again and its lines got new ids', async () => {
    let saved = false
    const renamed = (no: number) => ({ ...line(no, '10', '10'), id: `new-${no}` })
    const server = api(
      () => (saved ? order({ version: 3, lines: [renamed(1), renamed(2)] }) : order({ lines: [line(1, '10', '10'), line(2, '10', '10')] })),
      refusedOnce({ code: 'sales.stale_version' }, () => (saved = true)),
    )
    await openOrder()
    const dialog = await sellWindow()
    enter(dialog, 1, '3')
    fireEvent.click(tick(dialog, 2))
    create(dialog)
    const notice = await within(dialog).findByRole('alert')
    expect([quantity(dialog, 1).value, tick(dialog, 1).checked, tick(dialog, 2).checked]).toEqual(['3', true, false])
    expect(notice.textContent).not.toContain(az['order.sell.replaced'])
    create(dialog)
    await invoiceOpened()
    expect(lines(server, 1)).toEqual([{ orderLineId: 'new-1', quantity: '3' }])
  })

  it('matches a re-saved line by product, price and discount, in table order', async () => {
    // One product on every line: only the price, the discount and the order in the table tell them apart.
    const goods = (no: number, unitPrice: string, discountPercent = '0') => ({
      ...line(no, '10', '10'),
      productId: 'p-1',
      unitPrice,
      discountPercent,
    })
    const before = [goods(1, '10.00'), goods(2, '8.00'), goods(3, '8.00', '5'), goods(4, '9.00'), goods(5, '9.00')]
    const after = [2, 0, 1, 3, 4].map((at, index) => ({ ...before[at], id: `new-${at + 1}`, lineNo: index + 1 }))
    let saved = false
    const server = api(
      () => (saved ? order({ version: 3, lines: after }) : order({ lines: before })),
      refusedOnce({ code: 'sales.stale_version' }, () => (saved = true)),
    )
    await openOrder()
    const dialog = await sellWindow()
    enter(dialog, 1, '1')
    enter(dialog, 2, '2')
    fireEvent.click(tick(dialog, 3))
    enter(dialog, 4, '4')
    enter(dialog, 5, '5')
    create(dialog)
    const notice = await within(dialog).findByRole('alert')
    expect([1, 2, 4, 5].map((no) => quantity(dialog, no).value)).toEqual(['1', '2', '4', '5'])
    expect(tick(dialog, 3).checked).toBe(false)
    expect(notice.textContent).not.toContain(az['order.sell.replaced'])
    create(dialog)
    await invoiceOpened()
    expect(lines(server, 1)).toEqual([
      { orderLineId: 'new-1', quantity: '1' },
      { orderLineId: 'new-2', quantity: '2' },
      { orderLineId: 'new-4', quantity: '4' },
      { orderLineId: 'new-5', quantity: '5' },
    ])
  })

  it('starts a line with no match as on opening and says the lines changed', async () => {
    let saved = false
    const server = api(
      () =>
        saved
          ? order({
              version: 3,
              lines: [{ ...line(1, '10', '10'), id: 'new-1' }, { ...line(2, '3', '3'), id: 'new-2', unitPrice: '12.00' }, line(3, '5', '5')],
            })
          : order({ lines: [line(1, '10', '10'), line(2, '3', '3')] }),
      refusedOnce({ code: 'sales.stale_version' }, () => (saved = true)),
    )
    await openOrder()
    const dialog = await sellWindow()
    enter(dialog, 1, '3')
    enter(dialog, 2, '1')
    fireEvent.click(tick(dialog, 2))
    create(dialog)
    const notice = await within(dialog).findByRole('alert')
    expect(notice.textContent).toContain(az['order.sell.replaced'])
    expect([1, 2, 3].map((no) => [tick(dialog, no).checked, quantity(dialog, no).value])).toEqual([
      [true, '3'],
      [true, '3'],
      [true, '5'],
    ])
    create(dialog)
    await invoiceOpened()
    expect(lines(server, 1)).toEqual([
      { orderLineId: 'new-1', quantity: '3' },
      { orderLineId: 'new-2', quantity: '3' },
      { orderLineId: 'ol-3', quantity: '5' },
    ])
  })

  it('says the lines changed when a line was added, though no choice was lost', async () => {
    let saved = false
    api(
      () =>
        saved
          ? order({ version: 3, lines: [{ ...line(1, '10', '10'), id: 'new-1' }, line(3, '5', '5')] })
          : order({ lines: [line(1, '10', '10')] }),
      refusedOnce({ code: 'sales.stale_version' }, () => (saved = true)),
    )
    await openOrder()
    const dialog = await sellWindow()
    create(dialog)
    const notice = await within(dialog).findByRole('alert')
    expect(notice.textContent).toContain(az['order.sell.replaced'])
    expect([tick(dialog, 3).checked, quantity(dialog, 3).value]).toEqual([true, '5'])
  })

  it('sends the same key again when the answer was lost', async () => {
    let lost = false
    const server = api(() => order(), {
      [`POST ${ORDER}/invoice`]: () => {
        if (lost) return json(201, stored({ orderId: 'o-1' }))
        lost = true
        return Promise.reject(new TypeError('Failed to fetch'))
      },
    })
    await openOrder()
    const dialog = await sellWindow()
    create(dialog)
    await within(dialog).findByRole('alert')
    create(dialog)
    await invoiceOpened()
    expect(sent(server)[1].key).toBe(sent(server)[0].key)
  })

  it('offers the only warehouse of a member limited to one when the order names none', async () => {
    signedIn.scope = { restrictLocations: true, warehouseIds: ['w-1'] }
    const server = api(() => order({ warehouseId: null }), made)
    await openOrder()
    const dialog = await sellWindow()
    create(dialog)
    await invoiceOpened()
    expect(sent(server)[0].body).toMatchObject({ warehouseId: 'w-1' })
  })

  it('shows that nothing is left, with the invoices, and opens none of them by itself', async () => {
    let sold = false
    const server = api(
      () =>
        sold
          ? order({
              status: 'invoiced',
              invoiceId: 'i-1',
              invoices: [posted('i-1', 'INV/2026/000007'), invoice('i-2', { markedForDeletion: true })],
              lines: [line(1, '10', '0'), line(2, '3', '0')],
            })
          : order(),
      refusedOnce({ code: 'sales.order_already_invoiced' }, () => (sold = true)),
    )
    await openOrder()
    const dialog = await sellWindow()
    create(dialog)
    await within(dialog).findByText(az['order.sell.done'])
    expect(within(dialog).getAllByRole('listitem').map((item) => item.textContent)).toEqual([
      'Qaimə INV/2026/000007 · 20.12.2026 · Təsdiqlənib',
    ])
    expect(within(dialog).queryByRole('button', { name: 'Yarat' })).toBeNull()
    expect(screen.queryByRole('heading', { name: /^Qaimə/ })).toBeNull()
    expect(server.sent('GET', '/api/sales/invoices/i-1')).toHaveLength(0)
  })

  it('names the line and the lowest price when a price is under the limit', async () => {
    api(
      () => order(),
      refusedOnce({
        code: 'sales.price_below_minimum',
        productName: 'Mal 2',
        lowestPrice: '12.5',
        errors: { '/lines/0/unitPrice': ['Below.'] },
      }),
    )
    await openOrder()
    const dialog = await sellWindow()
    // The refusal's position counts the lines that were sent, and only the second one is.
    fireEvent.click(tick(dialog, 1))
    create(dialog)
    await within(dialog).findByRole('alert')
    expect(row(dialog, 2).textContent).toMatch(/«Mal 2»: sifarişin qiyməti sizin ən aşağı qiymətinizdən \(12,50.*\) aşağıdır\./)
    expect(row(dialog, 1).textContent).not.toContain('ən aşağı')
    expect(within(dialog).getByRole('alert').textContent).toContain(az['refusal.sales.price_below_minimum'])
    expect(quantity(dialog, 2).getAttribute('aria-invalid')).toBe('true')
  })

  it('names every line whose price is under the limit and goes to the one clicked', async () => {
    const low = (no: number) => ({ line: no - 1, code: 'sales.price_below_minimum', productName: `Mal ${no}`, lowestPrice: '12.5' })
    api(
      () => order(),
      refusedOnce({
        ...low(1),
        priceLines: [low(1), low(2)],
        errors: { '/lines/0/unitPrice': ['Below.'], '/lines/1/unitPrice': ['Below.'] },
      }),
    )
    await openOrder()
    const dialog = await sellWindow()
    create(dialog)
    const alert = await within(dialog).findByRole('alert')
    const items = within(alert).getAllByRole('button')
    expect(items).toHaveLength(2)
    items.forEach((item, index) => {
      expect(item.textContent).toContain(`«Mal ${index + 1}»: sifarişin qiyməti sizin ən aşağı qiymətinizdən (12,50`)
      expect(quantity(dialog, index + 1).getAttribute('aria-invalid')).toBe('true')
    })
    // The window is at the first wrong line as soon as the refusal is on screen, so a click made then is not undone (GH #1555).
    expect(document.activeElement).toBe(quantity(dialog, 1))
    fireEvent.click(items[1])
    expect(document.activeElement).toBe(quantity(dialog, 2))
  })

  it('marks the line another refusal points at', async () => {
    api(() => order(), refusedOnce({ code: 'sales.lines_invalid', errors: { '/lines/1/quantity': ['Wrong.'] } }))
    await openOrder()
    const dialog = await sellWindow()
    create(dialog)
    await within(dialog).findByRole('alert')
    expect(quantity(dialog, 2).getAttribute('aria-invalid')).toBe('true')
    expect(quantity(dialog, 1).getAttribute('aria-invalid')).toBeNull()
  })

  it('marks every short line and goes to the one clicked', async () => {
    const short = (no: number) => ({
      productId: `p-${no}`,
      productCode: `P-${no}`,
      productName: `Mal ${no}`,
      available: '0',
      requested: '3',
      line: no - 1,
    })
    const shortages = [short(2), short(1)]
    api(
      () => order(),
      refusedOnce({
        code: 'inventory.insufficient_stock',
        errors: { '/lines/1/quantity': ['Refused'], '/lines/0/quantity': ['Refused'] },
        ...shortages[0],
        shortages,
      }),
    )
    await openOrder()
    const dialog = await sellWindow()
    create(dialog)
    const alert = await within(dialog).findByRole('alert')
    expect(quantity(dialog, 1).getAttribute('aria-invalid')).toBe('true')
    expect(quantity(dialog, 2).getAttribute('aria-invalid')).toBe('true')
    expect(document.activeElement).toBe(quantity(dialog, 1))

    fireEvent.click(within(alert).getByRole('button', { name: /^Mal 2/ }))
    expect(document.activeElement).toBe(quantity(dialog, 2))
  })
})

describe('an order with an invoice', () => {
  const save = () => screen.getByRole('button', { name: /^Yadda saxla/ })
  const off = (element: HTMLElement) => element.getAttribute('aria-disabled') === 'true'
  const table = () => screen.findByRole('table', { name: 'Sifarişin qaimələri' })
  const status = () => document.querySelector('.document-status')!.textContent
  const markButton = () => screen.getByRole('button', { name: 'Silinməyə işarələ' })
  const orderCells = (column: keyof typeof az) =>
    [...document.querySelectorAll(`.line-panel tbody td[data-label="${az[column]}"]`)].map((found) => found.textContent)

  it('is locked while part of it is still open, shows what is sold and lists every invoice', async () => {
    const server = api(() =>
      partSold({
        invoices: [posted('i-9', 'INV/2026/000007'), invoice('i-1'), invoice('i-2', { markedForDeletion: true, warehouseId: 'w-9' })],
        invoiceId: 'i-9',
        sold: 'part',
      }),
    )
    await openOrder()
    // The badge stays "draft"; the line under the heading says how far it is sold.
    expect(status()).toBe(az['sales.status.draft'])
    expect(screen.getByText(az['order.sold.part'], { selector: '.order-states *' })).toBeTruthy()
    expect(save().getAttribute('title')).toBe(az['order.partlySold'])
    expect(off(save())).toBe(true)
    expect(screen.getByRole<HTMLInputElement>('button', { name: 'Müştəri' }).disabled).toBe(true)
    expect(orderCells('order.line.sold')).toEqual(['4', '3'])
    expect(orderCells('order.line.open')).toEqual(['6', '0'])
    // "The invoice" would name neither of the two.
    expect(screen.queryByRole('button', { name: 'Qaiməni aç' })).toBeNull()
    const rows = within(await table()).getAllByRole('row').slice(1)
    await waitFor(() =>
      expect(rows.map((found) => [...found.querySelectorAll('td')].map((td) => td.textContent))).toEqual([
        ['Qaimə INV/2026/000007', '20.12.2026', 'Əsas anbar', 'Təsdiqlənib'],
        ['Qaimə', '20.12.2026', 'Əsas anbar', 'Qaralama'],
        ['Qaimə', '20.12.2026', az['sales.missing'], 'Silinməyə işarəli'],
      ]),
    )
    expect(rows.map((found) => found.classList.contains('muted'))).toEqual([false, false, true])
    // Today's prices are not this order's: it is not priced again.
    await act(() => new Promise((resolve) => setTimeout(resolve, 450)))
    expect(server.sent('POST', '/api/sales/invoices/preview')).toHaveLength(0)
    fireEvent.click(within(rows[1]).getByRole('button', { name: 'Qaimə' }))
    await invoiceOpened()
    // The order's customer stays on its invoice.
    expect(screen.getByRole<HTMLButtonElement>('button', { name: 'Müştəri' }).disabled).toBe(true)
  })

  it('offers "open the invoice" when one is not marked', async () => {
    api(() => partSold({ invoices: [invoice('i-1'), invoice('i-2', { markedForDeletion: true })] }))
    await openOrder()
    fireEvent.click(screen.getByRole('button', { name: 'Qaiməni aç' }))
    await invoiceOpened()
  })

  it('is locked, with no list and no link, when the invoice is of a shop the member is not shown', async () => {
    api(() => order({ lines: [line(1, '10', '6')], sold: 'part' }))
    await openOrder()
    expect(screen.getByText(az['order.sold.part'], { selector: '.order-states *' })).toBeTruthy()
    expect(off(save())).toBe(true)
    expect(screen.queryByRole('table', { name: 'Sifarişin qaimələri' })).toBeNull()
    expect(screen.queryByRole('button', { name: 'Qaiməni aç' })).toBeNull()
  })

  it('shows sold and open quantities on an invoiced order', async () => {
    api(() =>
      order({
        status: 'invoiced',
        invoiceId: 'i-1',
        invoices: [posted('i-1', 'INV/2026/000001')],
        lines: [line(1, '10', '0')],
      }),
    )
    await openOrder()
    expect(orderCells('order.line.sold')).toEqual(['10'])
    expect(orderCells('order.line.open')).toEqual(['0'])
    expect(status()).toBe(az['journal.status.invoiced'])
  })

  it('is not locked, and has no sold columns, when its only invoice is marked for deletion', async () => {
    api(() => order({ invoices: [invoice('i-2', { markedForDeletion: true })] }))
    await openOrder()
    await table()
    expect(screen.queryByText(az['order.partlySold'])).toBeNull()
    expect(screen.queryByRole('columnheader', { name: az['order.line.sold'] })).toBeNull()
    expect(off(save())).toBe(false)
  })

  it('may not be marked for deletion while an invoice is a draft', async () => {
    api(() => partSold())
    await openOrder()
    expect(off(markButton())).toBe(true)
    expect(document.querySelector('.window-pane:not([hidden]) .off-reasons')!.textContent).toContain(az['order.mark.draft'].replace(/\.$/, ''))
  })

  it('may be marked once its invoices are posted, saying the rest is closed', async () => {
    let marked = false
    api(() => partSold({ invoices: [posted('i-1', 'INV/2026/000001')], markedForDeletion: marked }), {
      [`POST ${ORDER}/mark-for-deletion`]: () => ((marked = true), json(200, {})),
    })
    await openOrder()
    fireEvent.click(markButton())
    const question = await screen.findByRole('alertdialog')
    expect(question.textContent).toContain(az['order.mark.closesRest'])
    fireEvent.click(within(question).getByRole('button', { name: 'Bəli' }))
    await waitFor(() => expect(save().getAttribute('title')).toBe(az['order.closedRest']))
    expect(screen.queryByText(az['order.partlySold'])).toBeNull()
    expect(status()).toBe(az['journal.marked'])
    expect(off(screen.getByRole('button', { name: 'İşarəni götür' }))).toBe(false)
  })

  it('says nothing about a rest when nothing of the order is sold', async () => {
    api(() => order())
    await openOrder()
    fireEvent.click(markButton())
    expect((await screen.findByRole('alertdialog')).textContent).not.toContain(az['order.mark.closesRest'])
  })

  it('names the draft invoice when the server refuses a mark for one the member is not shown', async () => {
    const refused = () => json(409, { title: 'Refused.', code: 'sales.order_has_documents' })
    api(() => order({ lines: [line(1, '10', '6')] }), { [`POST ${ORDER}/mark-for-deletion`]: refused })
    await openOrder()
    fireEvent.click(markButton())
    fireEvent.click(within(await screen.findByRole('alertdialog')).getByRole('button', { name: 'Bəli' }))
    await waitFor(() => expect(screen.getByRole('alert').textContent).toContain(az['order.mark.draft']))
    expect(screen.getByRole('alert').textContent).not.toContain(az['refusal.sales.order_has_documents'])
  })

  it('keeps unsaved changes in the order’s window when a listed invoice is opened', async () => {
    api(() => order({ invoices: [invoice('i-1', { markedForDeletion: true })] }))
    await openOrder()
    fireEvent.change(screen.getByRole('textbox', { name: 'Şərh' }), { target: { value: 'Zəng edin' } })
    fireEvent.click(within(await table()).getByRole('button', { name: 'Qaimə' }))
    await invoiceOpened()
    expect(screen.queryByRole('alertdialog')).toBeNull()

    fireEvent.click(screen.getByRole('button', { name: /^Bağla/ }))
    expect(screen.getByRole<HTMLTextAreaElement>('textbox', { name: 'Şərh' }).value).toBe('Zəng edin')
  })
})

describe('the Sell window of an order that has its own window (decision 175)', () => {
  function OpenOrder() {
    const documents = useDocuments()
    return <button onClick={() => documents.open({ type: 'order', id: 'o-1' })}>open the order</button>
  }

  it('is gone from the order once the invoice it made is closed', async () => {
    api(() => order(), made)
    wrap(
      <InWindows>
        <OpenOrder />
      </InWindows>,
    )
    fireEvent.click(screen.getByRole('button', { name: 'open the order' }))
    await screen.findByRole('heading', { name: /^Sifariş/ })
    create(await sellWindow())
    await invoiceOpened()

    fireEvent.click(screen.getByRole('button', { name: /^Bağla/ }))

    expect(screen.getByRole('heading', { name: /^Sifariş/ })).toBeTruthy()
    expect(screen.queryByRole('dialog')).toBeNull()
  })
})
