import { cleanup, fireEvent, screen, waitFor, within } from '@testing-library/react'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { InvoiceForm } from '../documents/InvoiceForm'
import { OrderForm } from '../documents/OrderForm'
import { json, line, preview, stored, stubApi, wrap } from '../documents/testing'
import az from '../locales/az.json'
import { resetUnsavedChanges } from '../unsaved'
import { SERIES, STOCK, VOILE } from './testing'

vi.setConfig({ testTimeout: 15_000 })

vi.mock('../auth/AuthProvider', () => ({
  useAuth: () => ({
    user: { userId: 'u-1', permissions: ['sales.write', 'sales.post', 'sales.credit', 'catalog.read', 'inventory.read'] },
  }),
}))
vi.mock('../documents/ReferenceSelect', async () => (await import('./testing')).referenceSelectMock)
vi.mock('../documents/WarehouseSelect', async () => (await import('./testing')).warehouseSelectMock)
vi.mock('../metadata/useRecordNames', () => ({
  useRecordNames: () => ({}),
  useRecordSummaries: () => ({ [VOILE]: { name: 'Voile VL-280', code: 'VL' } }),
}))

beforeEach(() => resetUnsavedChanges())
afterEach(() => {
  cleanup()
  vi.unstubAllGlobals()
})

const INVOICE = '/api/sales/invoices/i-1'
const ORDER = '/api/sales/orders/o-1'

const voile = (patch: object = {}) => ({ ...line, productId: VOILE, productName: 'Voile VL-280', unitCode: 'MTR', ...patch })
const series = (id: string) => ({ characteristicId: id, characteristic: SERIES.find((one) => one.id === id)!.value })

const order = (lines: object[]) => ({
  id: 'o-1',
  customerId: 'c-1',
  customerName: 'Demo Müştəri MMC',
  orderDate: '2026-12-05',
  warehouseId: 'w-1',
  status: 'draft',
  invoiceId: null,
  invoices: [],
  markedForDeletion: false,
  version: 2,
  lines,
})
const orderLine = (patch: object = {}) => ({
  id: 'ol-1',
  lineNo: 1,
  productId: VOILE,
  productName: 'Voile VL-280',
  unitCode: 'MTR',
  quantity: '2',
  openQuantity: '2',
  unitPrice: '10.00',
  discountPercent: '0',
  ...patch,
})

function api(answers: Record<string, () => Response | Promise<Response>> = {}) {
  return stubApi({
    [`GET /api/catalog/products/${VOILE}/characteristic-tracking`]: () => json(200, { isTracked: true, isSwitchedOn: true }),
    'GET /api/catalog/products/p-plain/characteristic-tracking': () => json(200, { isTracked: false, isSwitchedOn: true }),
    [`GET /api/catalog/products/${VOILE}/characteristics`]: () => json(200, SERIES),
    'GET /api/inventory/stock/characteristics': () => json(200, STOCK),
    'GET /api/identity/company': () => json(200, { baseCurrency: 'AZN' }),
    'POST /api/sales/invoices/preview': () => json(200, preview),
    ...answers,
  })
}

const invoice = (lines: object[], patch: object = {}, answers: Record<string, () => Response> = {}) => {
  const detail = stored({ lines: lines as never, ...patch })
  const server = api({
    [`GET ${INVOICE}`]: () => json(200, detail),
    [`PUT ${INVOICE}`]: () => json(200, detail),
    ...answers,
  })
  wrap(<InvoiceForm id="i-1" onClose={() => {}} />)
  return server
}

const picker = (at = 1) => screen.findByRole('combobox', { name: `${az['series.label']} (sətir ${at})` })
const options = () => within(screen.getByRole('listbox')).getAllByRole('option')
const save = () => fireEvent.click(screen.getByRole('button', { name: /^Yadda saxla/ }))
const sentLines = (server: ReturnType<typeof stubApi>, method: string, path: string) =>
  (server.sent(method, path)[0].body as { lines: Record<string, unknown>[] }).lines

describe('the series of a sales invoice line', () => {
  it('offers only what the warehouse holds and saves the chosen series', async () => {
    const server = invoice([voile()])

    fireEvent.focus(await picker())
    // A switched-off series that still holds stock is sold; one held in another warehouse only is not offered.
    expect(options().map((option) => option.textContent)).toEqual(['L-2301 · qalıq 4\u00a0Metr', 'L-2409 · qalıq 6\u00a0Metr'])
    fireEvent.click(options()[1])
    save()

    await waitFor(() => expect(server.sent('PUT', INVOICE)).toHaveLength(1))
    expect(sentLines(server, 'PUT', INVOICE)[0].characteristicId).toBe('s-2409')
  })

  it('names the line that already takes a series and dims what is then short (ERPCO-1133)', async () => {
    invoice([voile({ ...series('s-2409'), quantity: '5' }), voile({ id: 'l-2', lineNo: 2, quantity: '2' })])

    fireEvent.focus(await picker(2))

    const [, second] = options()
    // Line 1 takes 5 of the 6, so 1 is left for a line that asks for 2.
    expect(second.textContent).toContain(az['series.taken'].replace('{line}', '1'))
    expect(second.hasAttribute('data-short')).toBe(true)
  })

  it('names the line that lacks its series and sends nothing', async () => {
    const server = invoice([voile()])
    await picker()

    fireEvent.change(screen.getByRole('textbox', { name: 'Miqdar 1' }), { target: { value: '3' } })
    save()

    const box = await screen.findByRole('alert')
    expect(box.textContent).toContain(`${az['series.label']} (sətir 1)`)
    await waitFor(() => expect(document.activeElement).toBe(screen.getByRole('combobox', { name: new RegExp(`^${az['series.label']}`) })))
    expect(server.sent('PUT', INVOICE)).toHaveLength(0)
  })

  it('shows the series of a saved line and keeps it in a save', async () => {
    const server = invoice([voile(series('s-2409'))])

    expect(((await picker()) as HTMLInputElement).value).toBe('L-2409')
    fireEvent.change(screen.getByRole('textbox', { name: 'Miqdar 1' }), { target: { value: '3' } })
    save()

    await waitFor(() => expect(server.sent('PUT', INVOICE)).toHaveLength(1))
    expect(sentLines(server, 'PUT', INVOICE)[0].characteristicId).toBe('s-2409')
  })

  it('says the series of a posted invoice as text', async () => {
    invoice([voile(series('s-2409'))], { status: 'posted', number: 'INV/1' })

    expect((await screen.findByText(az['series.value'].replace('{series}', 'L-2409'))).closest('td')).not.toBeNull()
    expect(screen.queryByRole('combobox', { name: new RegExp(`^${az['series.label']}`) })).toBeNull()
  })

  it('forgets the series when another product is put on the line', async () => {
    const server = invoice([voile(series('s-2409'))])
    await picker()

    fireEvent.change(screen.getByRole('combobox', { name: 'Məhsul 1' }), { target: { value: 'p-plain' } })
    await waitFor(() => expect(screen.queryByRole('combobox', { name: new RegExp(`^${az['series.label']}`) })).toBeNull())
    save()

    await waitFor(() => expect(server.sent('PUT', INVOICE)).toHaveLength(1))
    expect(sentLines(server, 'PUT', INVOICE)[0]).not.toHaveProperty('characteristicId')
  })

  it('warns of a short series by its name, a row a series', async () => {
    const shortage = (id: string, requested: string, onHand: string) => ({
      productId: VOILE,
      productName: 'Voile VL-280',
      requested,
      onHand,
      reservedByOthers: '0',
      free: onHand,
      short: true,
      ...series(id),
    })
    invoice([voile(series('s-2409')), voile({ id: 'l-2', lineNo: 2, ...series('s-2301') })], {}, {
      [`GET ${INVOICE}/availability`]: () =>
        json(200, { lines: [shortage('s-2409', '8', '6'), shortage('s-2301', '5', '4')] }),
    })

    const items = await screen.findAllByRole('listitem')
    expect(items.map((item) => item.textContent?.replace(/\s/g, ' '))).toEqual([
      'Voile VL-280, seriya L-2409: anbarda 6 Metr var, bu sənəddə 8 Metr tələb olunur.',
      'Voile VL-280, seriya L-2301: anbarda 4 Metr var, bu sənəddə 5 Metr tələb olunur.',
    ])
    expect(items[0].closest('.availability-warning')!.textContent).toContain(az['series.shortAdvice'])
  })

  it('says a short series under its line when the post is refused, with no window', async () => {
    invoice([voile(series('s-2301')), voile({ id: 'l-2', lineNo: 2, ...series('s-2409') })], {}, {
      [`POST ${INVOICE}/post`]: () =>
        json(409, {
          title: 'Not enough',
          code: 'inventory.insufficient_stock',
          productId: VOILE,
          productCode: 'VL',
          productName: 'Voile VL-280',
          available: '6',
          requested: '8',
          characteristicId: 's-2409',
          characteristic: 'L-2409',
        }),
    })
    await picker()

    fireEvent.click(screen.getByRole('button', { name: az['journal.action.post'] }))
    fireEvent.click(within(await screen.findByRole('alertdialog')).getByRole('button', { name: az['journal.confirm.yes'] }))

    // Under the line of that series, not under the other's (ERPCO-993).
    await waitFor(() => expect(document.querySelectorAll('.line-short')).toHaveLength(1))
    expect(screen.queryByRole('alertdialog')).toBeNull()
    const short = document.querySelector('.line-short')!
    expect(short.querySelector('p')!.textContent).toContain(az['series.shortAdvice'])
    // The series has its own advice: only the draft is said after it.
    expect(short.querySelector('p + p')!.textContent).toBe(az['form.keptAsDraft'])
    expect(short.closest('tr')).toBe(document.querySelectorAll('.document-lines tbody tr')[1])
  })
})

describe('the series of an order line', () => {
  it('is chosen on the order and saved with it', async () => {
    const server = api({
      [`GET ${ORDER}`]: () => json(200, order([orderLine()])),
      [`PUT ${ORDER}`]: () => json(200, order([orderLine(series('s-2409'))])),
    })
    wrap(<OrderForm id="o-1" onClose={() => {}} onOpenInvoice={() => {}} />)

    fireEvent.focus(await picker())
    fireEvent.click(options()[1])
    save()

    await waitFor(() => expect(server.sent('PUT', ORDER)).toHaveLength(1))
    expect(sentLines(server, 'PUT', ORDER)[0].characteristicId).toBe('s-2409')
  })

  it('is asked for when an order made before the mark is sold', async () => {
    const server = api({
      [`GET ${ORDER}`]: () => json(200, order([orderLine()])),
      [`POST ${ORDER}/invoice`]: () => json(201, stored()),
    })
    wrap(<OrderForm id="o-1" onClose={() => {}} onOpenInvoice={() => {}} />)
    fireEvent.click(await screen.findByRole('button', { name: 'Əsasında yarat ▾' }))
    fireEvent.click(await screen.findByRole('menuitem', { name: 'Satış qaiməsi' }))
    const dialog = await screen.findByRole('dialog', { name: 'Satış qaiməsi' })
    await waitFor(() => expect(dialog.querySelector<HTMLInputElement>('input[type="date"]')!.value).not.toBe(''))
    const field = await within(dialog).findByRole('combobox', { name: `${az['series.label']}: Voile VL-280` })

    const create = () => fireEvent.click(within(dialog).getByRole('button', { name: az['order.invoice.create'] }))
    create()
    expect(within(dialog).getByText(az['series.missing'])).toBeTruthy()
    expect(server.sent('POST', `${ORDER}/invoice`)).toHaveLength(0)

    fireEvent.focus(field)
    fireEvent.click(within(within(dialog).getByRole('listbox')).getAllByRole('option')[1])
    create()

    await waitFor(() => expect(server.sent('POST', `${ORDER}/invoice`)).toHaveLength(1))
    expect(sentLines(server, 'POST', `${ORDER}/invoice`)).toEqual([
      { orderLineId: 'ol-1', quantity: '2', characteristicId: 's-2409' },
    ])
  })

  it('is taken from the order when it has one', async () => {
    const server = api({
      [`GET ${ORDER}`]: () => json(200, order([orderLine(series('s-2301'))])),
      [`POST ${ORDER}/invoice`]: () => json(201, stored()),
    })
    wrap(<OrderForm id="o-1" onClose={() => {}} onOpenInvoice={() => {}} />)
    fireEvent.click(await screen.findByRole('button', { name: 'Əsasında yarat ▾' }))
    fireEvent.click(await screen.findByRole('menuitem', { name: 'Satış qaiməsi' }))
    const dialog = await screen.findByRole('dialog', { name: 'Satış qaiməsi' })
    await waitFor(() => expect(dialog.querySelector<HTMLInputElement>('input[type="date"]')!.value).not.toBe(''))
    const field = await within(dialog).findByRole('combobox', { name: `${az['series.label']}: Voile VL-280` })
    expect((field as HTMLInputElement).value).toBe('L-2301')

    fireEvent.click(within(dialog).getByRole('button', { name: az['order.invoice.create'] }))

    await waitFor(() => expect(server.sent('POST', `${ORDER}/invoice`)).toHaveLength(1))
    expect(sentLines(server, 'POST', `${ORDER}/invoice`)).toEqual([
      { orderLineId: 'ol-1', quantity: '2', characteristicId: 's-2301' },
    ])
  })
})

describe('the series of an invoice made from an order (ERPCO-1133)', () => {
  it('names the other line that takes a series and dims what is then short', async () => {
    const lines = [
      orderLine({ ...series('s-2409'), quantity: '5', openQuantity: '5' }),
      orderLine({ id: 'ol-2', lineNo: 2, quantity: '2', openQuantity: '2' }),
    ]
    api({ [`GET ${ORDER}`]: () => json(200, order(lines)) })
    wrap(<OrderForm id="o-1" onClose={() => {}} onOpenInvoice={() => {}} />)
    fireEvent.click(await screen.findByRole('button', { name: 'Əsasında yarat ▾' }))
    fireEvent.click(await screen.findByRole('menuitem', { name: 'Satış qaiməsi' }))
    const dialog = await screen.findByRole('dialog', { name: 'Satış qaiməsi' })
    const name = `${az['series.label']}: Voile VL-280`
    await waitFor(() => expect(within(dialog).getAllByRole('combobox', { name })).toHaveLength(2))
    // "Line 1" below is a number the window shows.
    expect([...dialog.querySelectorAll('.sell-number')].map((number) => number.textContent)).toEqual(['1.', '2.'])

    fireEvent.focus(within(dialog).getAllByRole('combobox', { name })[1])

    const [, second] = within(within(dialog).getByRole('listbox')).getAllByRole('option')
    expect(second.textContent).toContain(az['series.taken'].replace('{line}', '1'))
    expect(second.hasAttribute('data-short')).toBe(true)
  })
})

describe('the series of a credit note', () => {
  it('is shown from the invoice line and cannot be changed', async () => {
    const posted = stored({ status: 'posted', number: 'INV/1', lines: [voile({ ...series('s-2409'), creditableQuantity: '2' })] as never })
    api({ [`GET ${INVOICE}`]: () => json(200, posted) })
    wrap(<InvoiceForm id="i-1" startPanel="creditNote" onClose={() => {}} />)

    expect((await screen.findByText(az['series.value'].replace('{series}', 'L-2409'))).closest('td')).not.toBeNull()
    expect(screen.queryByRole('combobox', { name: new RegExp(`^${az['series.label']}`) })).toBeNull()
  })
})
