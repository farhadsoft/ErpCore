import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react'
import { IntlProvider } from 'react-intl'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { InWindows } from '../documents/testingWindows'
import en from '../locales/en.json'
import type { DifferencePage, DifferenceRow } from './differences'
import { TransferDifferences } from './TransferDifferences'

/* Decision 57, transfer plan 3.11: the report of transfer differences and losses. */

vi.setConfig({ testTimeout: 15_000 })

const loadRecords = vi.hoisted(() => vi.fn())
const phone = vi.hoisted(() => ({ on: false }))
const member = vi.hoisted(() => ({ permissions: ['*'] }))

vi.mock('../auth/AuthProvider', () => ({
  useAuth: () => ({ user: { userId: 'u-1', email: 'a@example.com', tenantId: 't-a', ...member } }),
}))
vi.mock('../metadata/references', () => ({ loadRecords }))
vi.mock('../documents/ReferenceSelect', () => ({ ReferenceSelect: () => null }))
vi.mock('../components/usePhone', () => ({ usePhone: () => phone.on }))

const warehouses = [
  { id: 'w-main', code: '1', name: 'Main', isActive: true },
  { id: 'w-shop', code: '2', name: 'Shop', isActive: true },
]
const azn = (amount: string) => ({ amount, currency: 'AZN' })

/** 10 sent, 6 good, 4 short, and the sender took the 4 back without anyone sending them (test 15 c). */
const takenBack = (cost: boolean): DifferenceRow => ({
  id: 'r-1',
  documentId: 'd-1',
  number: 'TR-7',
  sentDate: '2026-12-24',
  fromWarehouseId: 'w-main',
  toWarehouseId: 'w-shop',
  lineNo: 1,
  productId: 'p-pipe',
  reasons: ['short'],
  note: 'box was open',
  short: '4',
  damaged: '0',
  takenIn: '0',
  sentBack: '4',
  neverArrived: '4',
  writtenOff: '0',
  stillOpen: '0',
  goingBack: '0',
  ...(cost && { writtenOffCost: azn('0'), stillOpenCost: azn('0') }),
  recorded: { action: 'received', date: '2026-12-24', at: '2026-12-24T09:00:00Z', by: 'Aysel' },
  last: { action: 'returned', date: '2026-12-25', at: '2026-12-25T09:00:00Z', by: 'Rashad' },
})

const writtenOff = (cost: boolean): DifferenceRow => ({
  ...takenBack(cost),
  id: 'r-2',
  number: 'TR-8',
  note: null,
  short: '2',
  sentBack: '0',
  neverArrived: '0',
  writtenOff: '2',
  writtenOffOn: '2026-12-25',
  ...(cost && { writtenOffCost: azn('27.60'), stillOpenCost: azn('0') }),
  last: { action: 'written_off', date: '2026-12-25', at: '2026-12-25T10:00:00Z', by: 'Rashad' },
})

const page = (cost: boolean): DifferencePage => ({
  items: [takenBack(cost), writtenOff(cost)],
  nextCursor: null,
  count: 2,
  ...(cost && { currency: 'AZN', writtenOffCost: azn('27.60'), stillOpenCost: azn('0') }),
})

const json = (body: unknown) => new Response(JSON.stringify(body), { headers: { 'Content-Type': 'application/json' } })

const report = vi.fn<(url: URL) => DifferencePage>()
const asked = () => report.mock.calls.at(-1)![0].searchParams

beforeEach(() => {
  phone.on = false
  member.permissions = ['*']
  report.mockImplementation(() => page(true))
  loadRecords.mockImplementation(async () => ({ 'p-pipe': { name: 'Pipe 20 mm', code: null, unit: 'C62' } }))
  vi.stubGlobal(
    'fetch',
    vi.fn(async (input: RequestInfo | URL) => {
      const url = new URL(String(input), 'http://localhost')
      if (url.pathname === '/api/identity/company/calendar') return json({ today: '2026-12-26' })
      if (url.pathname === '/api/inventory/warehouses') return json(warehouses)
      if (url.pathname === '/api/inventory/transfer-differences') return json(report(url))
      if (url.pathname.startsWith('/api/inventory/documents/')) {
        const document = { id: 'd-1', kind: 'transfer', number: 'TR-7', documentDate: '2026-12-20', status: 'posted', comment: null }
        return json({ ...document, warehouseId: 'w-main', targetWarehouseId: 'w-shop', lines: [] })
      }
      return json([])
    }),
  )
})

afterEach(() => {
  cleanup()
  vi.unstubAllGlobals()
  loadRecords.mockReset()
  report.mockReset()
})

const show = () =>
  render(
    <IntlProvider locale="en" messages={en}>
      <InWindows>
        <TransferDifferences />
      </InWindows>
    </IntlProvider>,
  )

const rowOf = async (number: string) => (await screen.findByRole('button', { name: number })).closest('tr')!
const heading = (name: string) => screen.queryByRole('columnheader', { name })

describe('transfer differences and losses', () => {
  it('asks from the start of the month to today and shows what became of each line', async () => {
    show()

    const back = await rowOf('TR-7')
    expect(asked().get('from')).toBe('2026-12-01')
    expect(asked().get('to')).toBe('2026-12-26')
    expect(await within(back).findByText('Pipe 20 mm')).toBeTruthy()
    expect(within(back).getByText('Main → Shop')).toBeTruthy()
    expect(within(back).getByText(/^of which never arrived: 4/)).toBeTruthy()
    expect(within(back).getByText(/^Received .*Aysel$/)).toBeTruthy()
    expect(within(back).getByText(/^Returned .*Rashad$/)).toBeTruthy()
    const lost = await rowOf('TR-8')
    expect(within(lost).getByText(/^Wrote off .*Rashad$/)).toBeTruthy()
    expect(within(lost).getByText('27.60')).toBeTruthy()
    expect(within(lost).queryByText(/never arrived/)).toBeNull()
    expect(heading('Loss (cost)')).toBeTruthy()
    expect(within(screen.getByRole('rowheader', { name: 'Total' }).closest('tr')!).getByText('27.60')).toBeTruthy()
    expect(screen.getByRole('link', { name: 'CSV' }).getAttribute('href')).toBe(
      '/api/inventory/transfer-differences/export?from=2026-12-01&to=2026-12-26&format=csv',
    )
  })

  it('has no cost column, total or currency without the cost right, and no file without the export right', async () => {
    member.permissions = ['inventory.read']
    report.mockImplementation(() => page(false))

    show()

    await rowOf('TR-7')
    expect(heading('Loss (cost)')).toBeNull()
    expect(heading('Open (cost)')).toBeNull()
    expect(screen.queryByRole('rowheader', { name: 'Total' })).toBeNull()
    expect(document.body.textContent).not.toContain('AZN')
    expect(screen.queryByRole('link', { name: 'CSV' })).toBeNull()
    expect(screen.queryByRole('link', { name: 'XLSX' })).toBeNull()
  })

  it('draws a card for each row on a phone, with the totals under them', async () => {
    phone.on = true

    show()

    const card = (await screen.findByRole('button', { name: 'TR-8' })).closest('li')!
    expect(screen.queryByRole('table')).toBeNull()
    expect(card.textContent).toContain('Written off 2')
    expect(card.textContent).toMatch(/Loss \(cost\): AZN\s27\.60/)
    expect(card.textContent).not.toContain('Sent back')
    expect(document.querySelector('.differences-totals')!.textContent).toContain('27.60')
  })

  it('sends the chosen warehouses and reason, and says when nothing is found', async () => {
    show()
    await rowOf('TR-7')
    report.mockImplementation(() => ({ items: [], nextCursor: null, count: 0 }))

    fireEvent.change(screen.getByLabelText(en['posting.from']), { target: { value: 'w-main' } })
    fireEvent.change(screen.getByLabelText(en['posting.to']), { target: { value: 'w-shop' } })
    fireEvent.change(screen.getByLabelText(en['transit.reason']), { target: { value: 'damaged' } })

    expect(await screen.findByText('No transfer differences in this period')).toBeTruthy()
    await waitFor(() => expect(asked().get('reason')).toBe('damaged'))
    expect(asked().get('fromWarehouseId')).toBe('w-main')
    expect(asked().get('toWarehouseId')).toBe('w-shop')
  })

  it('reads the next rows after the first page', async () => {
    report.mockImplementation((url) =>
      url.searchParams.get('cursor')
        ? { ...page(true), items: [writtenOff(true)], nextCursor: null }
        : { ...page(true), items: [takenBack(true)], nextCursor: 'r-1' },
    )

    show()
    await rowOf('TR-7')
    fireEvent.click(screen.getByRole('button', { name: /^Show 1 more/ }))

    expect(await rowOf('TR-8')).toBeTruthy()
    expect(asked().get('cursor')).toBe('r-1')
  })

  it('comes back with the rows it had loaded after a transfer opened from it is closed (decision 175)', async () => {
    report.mockImplementation((url) =>
      url.searchParams.get('cursor')
        ? { ...page(true), items: [writtenOff(true)], nextCursor: null }
        : { ...page(true), items: [takenBack(true)], nextCursor: 'r-1' },
    )
    show()
    await rowOf('TR-7')
    fireEvent.click(screen.getByRole('button', { name: /^Show 1 more/ }))
    await rowOf('TR-8')

    fireEvent.click(screen.getByRole('button', { name: 'TR-7' }))
    const asks = report.mock.calls.length
    // The window has its own "Close" while it loads, and another once the transfer is read.
    await screen.findByRole('heading', { name: /TR-7/ })
    fireEvent.click(screen.getByRole('button', { name: new RegExp(`^${en['form.close']}`) }))

    // Read again on return, both pages of it.
    await waitFor(() => expect(report.mock.calls.length).toBe(asks + 2))
    expect(screen.getByRole('button', { name: 'TR-8' })).toBeTruthy()
  })
})
