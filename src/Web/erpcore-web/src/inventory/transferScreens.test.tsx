import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react'
import { IntlProvider } from 'react-intl'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { InWindows } from '../documents/testingWindows'
import { isEmployeeList, OWN_EMPLOYEES } from '../employees/testing'
import az from '../locales/az.json'
import type { RecordSummary } from '../metadata/references'
import { resetUnsavedChanges } from '../unsaved'
import type { StockDocument } from './api'
import { CountForm } from './CountForm'
import { GoodsOnTheWay } from './GoodsOnTheWay'
import { StockDocumentView } from './StockDocumentView'

/* Decisions 55 and 57: a transfer is sent, then received; what is on the way is listed and a count is warned of it. */

vi.setConfig({ testTimeout: 15_000 })

const loadRecords = vi.hoisted(() => vi.fn())
const phone = vi.hoisted(() => ({ on: false }))
const member = vi.hoisted(() => ({
  permissions: ['*'],
  restrictLocations: undefined as boolean | undefined,
  warehouseIds: undefined as string[] | undefined,
}))

vi.mock('../auth/AuthProvider', () => ({
  useAuth: () => ({ user: { userId: 'u-1', email: 'a@example.com', tenantId: 't-a', ...member } }),
}))
vi.mock('../metadata/references', () => ({ loadRecords }))
vi.mock('../documents/ReferenceSelect', () => ({ ReferenceSelect: () => null }))
vi.mock('../documents/WarehouseSelect', () => ({ WarehouseSelect: () => null }))
vi.mock('../components/usePhone', () => ({ usePhone: () => phone.on }))

const records: Record<string, Record<string, RecordSummary>> = {
  product: {
    'p-pipe': { name: 'Boru 20 mm', code: null, unit: 'C62' },
    'p-valve': { name: 'Ventil', code: null, unit: 'C62' },
  },
  customer: {},
}
const warehouses = [
  { id: 'w-main', code: '1', name: 'Mərkəzi', isActive: true },
  { id: 'w-shop', code: '2', name: 'Mağaza', isActive: true },
]
const line = (lineNo: number, productId: string, quantity: string) => ({
  lineNo,
  productId,
  quantity,
  unitCost: null,
  totalCost: null,
  open: quantity,
  goingBack: '0',
})
const sent = (): StockDocument => ({
  id: 'd-1',
  kind: 'transfer',
  status: 'posted',
  number: 'TR-7',
  documentDate: '2026-12-24',
  warehouseId: 'w-main',
  targetWarehouseId: 'w-shop',
  lines: [line(1, 'p-pipe', '12'), line(2, 'p-valve', '3')],
  transitState: 'open',
  receipts: [],
  employeeName: 'Aysel',
})

const json = (body: unknown, status = 200) =>
  new Response(JSON.stringify(body), { status, headers: { 'Content-Type': 'application/json' } })

const receive = vi.fn<(body: { lines: unknown[] }, key: string) => Response | Promise<Response>>()
const open = vi.fn<(url: string) => Response>()
let current: StockDocument
let countedProducts: string[]

beforeEach(() => {
  resetUnsavedChanges()
  phone.on = false
  member.permissions = ['*']
  member.restrictLocations = undefined
  member.warehouseIds = undefined
  current = sent()
  countedProducts = ['p-pipe']
  open.mockImplementation(() => json([]))
  receive.mockImplementation(() => json({ ...sent(), transitState: 'closed' }))
  loadRecords.mockImplementation(async (_tenant: string, entity: string) => records[entity])
  vi.stubGlobal(
    'fetch',
    vi.fn(async (input: RequestInfo | URL, init?: RequestInit) => {
      const url = String(input)
      if (isEmployeeList(input)) return json(OWN_EMPLOYEES)
      if (url.endsWith('/receipts')) {
        return receive(JSON.parse(String(init?.body)), new Headers(init?.headers).get('Idempotency-Key') ?? '')
      }
      if (url.includes('/open-transfers')) return open(url)
      // The question before a count is posted reads the warehouse (ERPCO-805): it holds nothing here.
      if (url.includes('/api/metadata/records/product?')) return json({ items: [], nextCursor: null })
      if (url.includes('/api/inventory/stock?')) return json([])
      if (url.includes('/unposted-documents')) return json({ total: 0, documents: [] })
      if (url.includes('/warehouses')) return json(warehouses)
      if (url.includes('onTheWay=true')) {
        return json({ items: [{ ...current, lineCount: 2, open: [{ productId: 'p-pipe', quantity: '12', goingBack: '0' }] }] })
      }
      if (url.includes('/documents/d-1')) return json(current)
      if (url.includes('/counts/')) {
        return json({
          id: 'c-1',
          warehouseId: 'w-shop',
          status: 'draft',
          documentId: null,
          lines: countedProducts.map((productId, index) => ({
            id: `l-${index + 1}`,
            productId,
            countedQuantity: '8',
            expectedQuantity: null,
            difference: null,
          })),
        })
      }
      return json([])
    }),
  )
})

afterEach(() => {
  cleanup()
  vi.unstubAllGlobals()
  loadRecords.mockReset()
  receive.mockReset()
  open.mockReset()
})

const show = (node: React.ReactNode) =>
  render(
    <IntlProvider locale="az" messages={az} defaultLocale="en">
      {node}
    </IntlProvider>,
  )

const view = () => show(<StockDocumentView kind="transfer" id="d-1" onClose={() => {}} />)
const button = (name: string) => screen.getByRole<HTMLButtonElement>('button', { name: new RegExp(`^${name}`) })
const fill = (label: string, value: string) => fireEvent.change(screen.getByLabelText(label), { target: { value } })
const arrived = (product: string) => `${az['transit.arrived']}: ${product}`

/** The member of the receiving warehouse alone gets the form at once. */
function asShopKeeper() {
  member.permissions = ['inventory.read', 'inventory.transfer.receive']
  member.restrictLocations = true
  member.warehouseIds = ['w-shop']
}

describe('receiving a transfer (decisions 55, 57)', () => {
  it('records everything as sent with one press on a phone, with a key', async () => {
    asShopKeeper()
    phone.on = true

    view()
    await screen.findByDisplayValue('12')
    fireEvent.click(button(az['transit.receive']))

    await waitFor(() => expect(receive).toHaveBeenCalledTimes(1))
    expect(receive.mock.calls[0][0]).toEqual({
      lines: [
        { lineNo: 1, good: '12' },
        { lineNo: 2, good: '3' },
      ],
    })
    expect(receive.mock.calls[0][1]).toBeTruthy()
    expect((await screen.findByText(az['transit.done.all'].replace('{to}', 'Mağaza'))).getAttribute('role')).toBe('status')
  })

  it('sends the same key when one press is tried again', async () => {
    asShopKeeper()
    receive.mockImplementationOnce(() => Promise.reject(new TypeError('offline')))

    view()
    await screen.findByDisplayValue('12')
    fireEvent.click(button(az['transit.receive']))
    await screen.findByRole('alert')
    fireEvent.click(button(az['transit.receive']))

    await waitFor(() => expect(receive).toHaveBeenCalledTimes(2))
    expect(receive.mock.calls[1][1]).toBe(receive.mock.calls[0][1])
  })

  it('does not go on until a damaged line has its quantity and a choice', async () => {
    asShopKeeper()

    view()
    await screen.findByDisplayValue('12')
    fireEvent.click(screen.getAllByRole('button', { name: new RegExp(`^${az['transit.problem']}`) })[0])
    fill(az['transit.reason'], 'damaged')
    fill(az['transit.damagedQuantity'], '2')
    fireEvent.click(button(az['transit.receiveDiffering']))

    expect(screen.getByText(az['transit.fault.choice'])).toBeTruthy()
    expect(receive).not.toHaveBeenCalled()

    fireEvent.click(screen.getByLabelText(az['transit.sendBack']))
    fireEvent.click(button(az['transit.receiveDiffering']))

    await waitFor(() => expect(receive).toHaveBeenCalledTimes(1))
    expect(receive.mock.calls[0][0].lines[0]).toEqual({ lineNo: 1, good: '10', damagedBack: '2' })
  })

  it('takes short and damaged on one line, and asks a reason for what is missing', async () => {
    asShopKeeper()

    view()
    await screen.findByLabelText(arrived('Boru 20 mm'))
    fill(arrived('Boru 20 mm'), '10')
    fireEvent.click(button(az['transit.receiveDiffering']))

    expect(screen.getByText(az['transit.fault.noReason'].replace('{n}', '1'))).toBeTruthy()
    expect(receive).not.toHaveBeenCalled()

    fill(az['transit.reason'], 'damaged')
    fill(az['transit.damagedQuantity'], '1')
    fireEvent.click(screen.getByLabelText(az['transit.takeIn']))
    fireEvent.click(button(az['transit.receiveDiffering']))

    await waitFor(() => expect(receive).toHaveBeenCalledTimes(1))
    expect(receive.mock.calls[0][0].lines[0]).toEqual({ lineNo: 1, good: '9', damagedIn: '1' })
  })

  it('keeps the hints of the receive form out of the error colour', async () => {
    asShopKeeper()

    view()
    await screen.findByLabelText(arrived('Boru 20 mm'))
    fill(arrived('Boru 20 mm'), '10')
    fill(az['transit.reason'], 'short')
    expect(screen.getByText(az['transit.help.short']).className).toBe('muted')

    fill(az['transit.reason'], 'damaged')
    fireEvent.click(screen.getByLabelText(az['transit.takeIn']))
    expect(screen.getByText(az['transit.allTaken']).className).toBe('muted')
  })

  it('takes no more than was sent: the surplus is noted as extra', async () => {
    asShopKeeper()

    view()
    await screen.findByLabelText(arrived('Boru 20 mm'))
    fill(arrived('Boru 20 mm'), '14')
    fireEvent.click(button(az['transit.receive']))
    expect(receive).not.toHaveBeenCalled()

    fill(az['transit.reason'], 'extra')
    fireEvent.click(button(az['transit.receive']))

    await waitFor(() => expect(receive).toHaveBeenCalledTimes(1))
    expect(receive.mock.calls[0][0].lines[0]).toEqual({ lineNo: 1, good: '12', extra: '2' })
  })

  it('shows the new quantities when someone else received meanwhile', async () => {
    asShopKeeper()
    receive.mockImplementation(() => {
      current = { ...sent(), lines: [line(1, 'p-pipe', '12'), line(2, 'p-valve', '3')].map((row) => ({ ...row, open: '1' })) }
      return json({ code: 'inventory.transfer_more_than_open', title: 'More than is open' }, 409)
    })

    view()
    await screen.findByDisplayValue('12')
    fireEvent.click(button(az['transit.receive']))

    await screen.findByText(az['transit.stale.received'])
    expect(screen.getAllByDisplayValue('1')).toHaveLength(2)
  })

  it.each([false, true])('calls what is left of a partly received line "on the way", not "sent" (phone: %s)', async (onPhone) => {
    asShopKeeper()
    phone.on = onPhone
    current = { ...sent(), lines: [{ ...line(1, 'p-pipe', '10'), open: '2' }] }

    view()
    await screen.findByLabelText(arrived('Boru 20 mm'))
    const form = document.querySelector<HTMLElement>('.transfer-receive')!

    expect(form.textContent).toContain(az['transit.column.onTheWay'])
    expect(form.textContent).not.toContain(az['transit.column.sent'])
    fill(arrived('Boru 20 mm'), '3')
    expect(form.textContent).toContain(az['transit.fault.tooManyOnWay'].replace('{q}', '2 Ədəd'))
  })

  it.each([false, true])('calls a line with a part going back "on the way" (phone: %s)', async (onPhone) => {
    asShopKeeper()
    phone.on = onPhone
    current = { ...sent(), lines: [{ ...line(1, 'p-pipe', '10.0000'), open: '10', goingBack: '4' }] }

    view()
    await screen.findByDisplayValue('6')

    expect(document.querySelector('.transfer-receive')!.textContent).not.toContain(az['transit.column.sent'])
  })

  it.each([false, true])('calls it "sent" while all of it is still expected (phone: %s)', async (onPhone) => {
    asShopKeeper()
    phone.on = onPhone
    current = { ...sent(), lines: [{ ...line(1, 'p-pipe', '10.0000'), open: '10' }] }

    view()
    await screen.findByDisplayValue('10')

    expect(document.querySelector('.transfer-receive')!.textContent).toContain(az['transit.column.sent'])
  })

  it('shows the sender where the goods are and a button, with no cost column', async () => {
    view()
    await screen.findByText(az['transit.senderNotice'].replace('{to}', 'Mağaza'))

    expect(screen.queryByLabelText(arrived('Boru 20 mm'))).toBeNull()
    expect(screen.queryByText(az['journal.column.totalCost'])).toBeNull()
    fireEvent.click(button(az['transit.receive']))
    expect(screen.getByLabelText(arrived('Boru 20 mm'))).toBeTruthy()
  })
})

describe('goods on the way', () => {
  it('lists an open transfer with what is on the way and opens it', async () => {
    show(<InWindows><GoodsOnTheWay /></InWindows>)

    const number = await screen.findByRole('button', { name: 'TR-7' })
    await waitFor(() => expect(document.body.textContent).toContain('12 Ədəd'))
    expect(within(screen.getByRole('table')).getByText(az['transit.mark.way'], { selector: '.state span' })).toBeTruthy()
    fireEvent.click(number)

    await screen.findByText(az['transit.senderNotice'].replace('{to}', 'Mağaza'))
  })
})

describe('a count while a transfer is on the way (decision 57)', () => {
  const coming = {
    documentId: 'd-1',
    number: 'TR-7',
    direction: 'to_warehouse',
    otherWarehouseId: 'w-main',
    productId: 'p-pipe',
    quantity: '12',
    goingBack: '2',
  }

  it('warns of a count with more products than the server takes by name', async () => {
    countedProducts = ['p-pipe', ...Array.from({ length: 100 }, (_, index) => `p-${index}`)]
    // As the server does: at most 100 products by name, none named lists all.
    open.mockImplementation((url) =>
      new URLSearchParams(url.split('?')[1]).getAll('productId').length > 100
        ? json({ code: 'inventory.stock_too_many_products' }, 400)
        : json([coming, { ...coming, documentId: 'd-2', number: 'TR-8', productId: 'p-not-counted' }]),
    )

    show(<CountForm id="c-1" onClose={() => {}} />)
    // 101 lines take longer to draw than the default second.
    const title = await screen.findByText(az['count.transit.title'], undefined, { timeout: 10_000 })
    const box = title.closest<HTMLElement>('.count-warn')!

    await waitFor(() => expect(box.textContent).toContain('Boru 20 mm'))
    expect(box.textContent).toContain('TR-7')
    expect(box.textContent).not.toContain('TR-8')
    expect(screen.queryByText(az['count.transit.failed'])).toBeNull()
  }, 20_000)

  it('names it on the form and asks once before posting, without refusing', async () => {
    open.mockImplementation(() => json([coming]))

    show(<CountForm id="c-1" onClose={() => {}} />)
    const title = await screen.findByText(az['count.transit.title'])
    const box = title.closest<HTMLElement>('.count-warn')!

    await waitFor(() => expect(box.textContent).toContain('Boru 20 mm'))
    await waitFor(() => expect(box.textContent).toContain('Mərkəzi → Mağaza'))
    expect(box.textContent).toContain(az['count.transit.advice.receive'])
    expect(box.textContent).toContain(az['count.transit.advice.goingBack'])
    fireEvent.click(within(screen.getByRole('toolbar')).getByRole('button', { name: az['journal.action.post'] }))

    const yes = () => screen.getByRole<HTMLButtonElement>('button', { name: az['journal.confirm.yes'] })
    await waitFor(() => expect(yes().disabled).toBe(false))
    expect(within(screen.getByRole('alertdialog')).getByRole('alert').textContent).toBe(
      `${az['count.transit.sentence'].replace('{list}', 'TR-7')} ${az['count.postAnyway']}`,
    )
  })
})
