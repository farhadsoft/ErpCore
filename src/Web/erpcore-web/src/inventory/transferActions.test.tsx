import { cleanup, fireEvent, render, screen, waitFor } from '@testing-library/react'
import { IntlProvider } from 'react-intl'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { isEmployeeList, OWN_EMPLOYEES } from '../employees/testing'
import { shareAndRound } from '../journal/decimal'
import az from '../locales/az.json'
import type { RecordSummary } from '../metadata/references'
import { resetUnsavedChanges } from '../unsaved'
import type { StockDocument, TransferReceipt } from './api'
import { StockDocumentView } from './StockDocumentView'

/* Decisions 55 and 57: what the sending side does about goods on the way, and the loss the Admin books. */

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

const money = (amount: string) => ({ amount, currency: 'AZN' })

/** 12 pipes of which 10 arrived and 2 are short; 3 valves of which 1 arrived and 2 are going back. */
const differing = (): StockDocument => ({
  id: 'd-1',
  kind: 'transfer',
  status: 'posted',
  number: 'TR-7',
  documentDate: '2026-12-24',
  warehouseId: 'w-main',
  targetWarehouseId: 'w-shop',
  transitState: 'open',
  employeeName: 'Aysel',
  lines: [
    { lineNo: 1, productId: 'p-pipe', quantity: '12', unitCost: '2.00', totalCost: money('24.00'), open: '2', goingBack: '0' },
    { lineNo: 2, productId: 'p-valve', quantity: '3', unitCost: '3.34', totalCost: money('10.01'), open: '2', goingBack: '2' },
  ],
  receipts: [
    {
      id: 'r-1',
      kind: 'received',
      date: '2026-12-25',
      recordedAt: '2026-12-25T08:00:00Z',
      employeeName: 'Orxan',
      lines: [
        { lineNo: 1, productId: 'p-pipe', outcome: 'good', quantity: '10' },
        { lineNo: 1, productId: 'p-pipe', outcome: 'short', quantity: '2', reason: 'short' },
        { lineNo: 2, productId: 'p-valve', outcome: 'good', quantity: '1' },
        { lineNo: 2, productId: 'p-valve', outcome: 'damaged_back', quantity: '2', reason: 'damaged' },
      ],
    } as TransferReceipt,
  ],
})

const json = (body: unknown, status = 200) =>
  new Response(JSON.stringify(body), { status, headers: { 'Content-Type': 'application/json' } })

const post = vi.fn<(route: string, body: unknown, key: string) => Response | Promise<Response>>()
let current: StockDocument

beforeEach(() => {
  resetUnsavedChanges()
  phone.on = false
  member.permissions = ['*']
  member.restrictLocations = undefined
  member.warehouseIds = undefined
  current = differing()
  post.mockImplementation(() => json({ ...differing(), transitState: 'closed' }))
  loadRecords.mockImplementation(async (_tenant: string, entity: string) => records[entity])
  vi.stubGlobal(
    'fetch',
    vi.fn(async (input: RequestInfo | URL, init?: RequestInit) => {
      const url = String(input)
      if (isEmployeeList(input)) return json(OWN_EMPLOYEES)
      if (init?.method === 'POST') {
        return post(url.split('/').at(-1)!, JSON.parse(String(init.body)), new Headers(init.headers).get('Idempotency-Key') ?? '')
      }
      if (url.includes('/warehouses')) return json(warehouses)
      if (url.endsWith('/api/identity/company')) return json({ name: 'Demo MMC' })
      if (url.includes('/documents/d-1')) return json(current)
      return json([])
    }),
  )
})

afterEach(() => {
  cleanup()
  vi.unstubAllGlobals()
  loadRecords.mockReset()
  post.mockReset()
})

const view = () =>
  render(
    <IntlProvider locale="az" messages={az} defaultLocale="en">
      <StockDocumentView kind="transfer" id="d-1" onClose={() => {}} />
    </IntlProvider>,
  )

const exact = (name: string) => new RegExp(`^${name}(Esc|Enter|Ctrl\\+Enter)?$`)
const button = (name: string) => screen.getByRole<HTMLButtonElement>('button', { name: exact(name) })
const absent = (name: string) => expect(screen.queryByRole('button', { name: exact(name) })).toBeNull()
const fill = (label: string, value: string) => fireEvent.change(screen.getByLabelText(label), { target: { value } })
/** The buttons are on screen before the product names are, and what follows a press reads the names. */
const press = async (name: string) => {
  await screen.findAllByText('Boru 20 mm')
  fireEvent.click(await screen.findByRole('button', { name: exact(name) }))
}

describe('the sending side of a transfer (decisions 55, 57)', () => {
  it('confirms what came back, filled in as all of it, with a note and a key', async () => {
    view()
    await press(az['transit.confirmReturn'])
    fill(`${az['transit.arrived']}: Ventil`, '1')
    fill(az['transit.note'], ' qutu əzilib ')
    fireEvent.click(button(az['transit.confirmReturn']))

    await waitFor(() => expect(post).toHaveBeenCalledTimes(1))
    expect(post.mock.calls[0].slice(0, 2)).toEqual(['return-confirmations', { lines: [{ lineNo: 2, quantity: '1' }], note: 'qutu əzilib' }])
    expect(post.mock.calls[0][2]).toBeTruthy()
    expect((await screen.findByRole('status')).textContent).toContain(az['transit.done.confirmed'].replace('{from}', 'Mərkəzi'))
    expect(screen.getByRole('status').textContent).toContain('hələ geri qayıdır')
  })

  it('takes back only what never arrived: goods going back are not asked', async () => {
    view()
    await press(az['transit.return'])
    const question = await screen.findByRole('alertdialog')
    expect(question.textContent).toContain(az['transit.return.backApart'])
    expect(question.textContent).not.toContain(az['transit.return.nothingReceived'])
    expect(screen.queryByLabelText(`${az['transit.return.quantity']}: Ventil`)).toBeNull()

    fill(`${az['transit.return.quantity']}: Boru 20 mm`, '3')
    expect(button(az['transit.return']).disabled).toBe(true)
    fill(`${az['transit.return.quantity']}: Boru 20 mm`, '2')
    fireEvent.click(screen.getAllByRole('button', { name: exact(az['transit.return']) }).at(-1)!)

    await waitFor(() => expect(post).toHaveBeenCalledTimes(1))
    expect(post.mock.calls[0].slice(0, 2)).toEqual(['returns', { lines: [{ lineNo: 1, quantity: '2' }] }])
    expect(post.mock.calls[0][2]).toBeTruthy()
  })

  it('keeps the key when a question is closed after a lost answer and asked again', async () => {
    post.mockImplementationOnce(() => Promise.reject(new TypeError('offline')))
    view()
    await press(az['transit.return'])
    const confirm = () => screen.getAllByRole('button', { name: exact(az['transit.return']) }).at(-1)!
    fireEvent.click(confirm())
    await screen.findByRole('alert')
    fireEvent.click(button(az['journal.confirm.no']))
    await press(az['transit.return'])
    fireEvent.click(confirm())

    await waitFor(() => expect(post).toHaveBeenCalledTimes(2))
    expect(post.mock.calls[1][2]).toBe(post.mock.calls[0][2])
  })

  it('writes off what never arrived, leaves goods going back at 0, and says the loss at the server rounding', async () => {
    view()
    await press(az['transit.writeOff'])
    const question = await screen.findByRole('alertdialog')
    const goingBack = `${az['transit.column.writtenOff']}: Ventil, ${az['transit.mark.back']}`
    expect(screen.getByLabelText<HTMLInputElement>(goingBack).value).toBe('0')
    // 2 of 12 pipes at 24.00.
    expect(question.textContent).toContain('4,00')

    fill(goingBack, '1')
    // And 1 of 3 valves after 1 was closed: round(10.01 x 2/3) - round(10.01 x 1/3) = 6.67 - 3.34 = 3.33.
    expect(question.textContent).toContain('7,33')
    fireEvent.click(screen.getAllByRole('button', { name: exact(az['transit.writeOff']) }).at(-1)!)

    await waitFor(() => expect(post).toHaveBeenCalledTimes(1))
    expect(post.mock.calls[0].slice(0, 2)).toEqual([
      'write-offs',
      {
        lines: [
          { lineNo: 1, neverArrived: '2' },
          { lineNo: 2, goingBack: '1' },
        ],
      },
    ])
    expect(post.mock.calls[0][2]).toBeTruthy()
  })

  it('shows the document as it is now when someone else acted first', async () => {
    post.mockImplementation(() => {
      current = {
        ...differing(),
        transitState: 'closed',
        lines: differing().lines.map((line) => ({ ...line, open: '0', goingBack: '0' })),
        receipts: [...differing().receipts!, { id: 'r-2', kind: 'written_off', date: '2026-12-26', recordedAt: '2026-12-26T08:00:00Z', employeeName: 'Admin', lines: [] }],
      }
      return json({ code: 'inventory.transfer_closed', title: 'closed', status: 409 }, 409)
    })
    view()
    await press(az['transit.writeOff'])
    fireEvent.click(screen.getAllByRole('button', { name: exact(az['transit.writeOff']) }).at(-1)!)

    expect((await screen.findByRole('status')).textContent).toBe(az['transit.stale.other'])
    expect(screen.queryByRole('alertdialog')).toBeNull()
    absent(az['transit.writeOff'])
  })

  it('gives each member only what the server would let them do', async () => {
    // The receiving shop's keeper: nothing of the sender's.
    member.permissions = ['inventory.read', 'inventory.write', 'inventory.transfer.receive']
    member.restrictLocations = true
    member.warehouseIds = ['w-shop']
    view()
    await screen.findByDisplayValue('2')
    absent(az['transit.return'])
    absent(az['transit.confirmReturn'])
    absent(az['transit.writeOff'])
    cleanup()

    member.warehouseIds = ['w-main']
    view()
    await screen.findByRole('button', { name: exact(az['transit.confirmReturn']) })
    button(az['transit.return'])
    absent(az['transit.writeOff'])
    absent(az['transit.receive'])
  })
})

describe('the printed transfer (decision 55)', () => {
  const sheet = () => document.querySelector<HTMLElement>('.transfer-print')!
  const headings = () => [...sheet().querySelectorAll('th')].map((cell) => cell.textContent)
  const cells = (line: number) => [...sheet().querySelectorAll('tbody tr')[line].children].map((cell) => cell.textContent)
  const print = async () => {
    const printed = vi.fn()
    vi.stubGlobal('print', printed)
    view()
    await press(az['reports.print'])
    expect(printed).toHaveBeenCalledTimes(1)
  }

  it('travels with the goods: a column to fill in, two signatures and no cost', async () => {
    current = {
      ...differing(),
      receipts: [],
      lines: differing().lines.map((line) => ({ ...line, open: line.quantity, goingBack: '0' })),
    }
    await print()

    expect(headings()).toEqual(['№', az['form.line.product'], az['form.line.unit'], az['transit.column.sent'], az['transit.print.arrived']])
    expect(cells(0)).toEqual(['1', 'Boru 20 mm', 'Ədəd', '12', ''])
    expect(sheet().textContent).toContain('Demo MMC')
    expect(sheet().textContent).toContain(`${az['transit.print.sentBy']}:`)
    expect(sheet().textContent).toContain(`${az['transit.print.receivedBy']}:`)
    expect(sheet().textContent).not.toContain('AZN')
    expect(sheet().textContent).not.toContain('24,00')
  })

  it('leaves the page once printed, so a later print of something else does not give it', async () => {
    await print()
    expect(sheet()).not.toBeNull()

    fireEvent(window, new Event('afterprint'))

    expect(sheet()).toBeNull()
  })

  it('says where each quantity went once something is recorded, with the reasons and the history', async () => {
    await print()

    expect(headings()).toEqual([
      '№',
      az['form.line.product'],
      az['form.line.unit'],
      az['transit.column.sent'],
      az['transit.column.received'],
      az['transit.column.onTheWay'],
      az['transit.mark.back'],
    ])
    expect(cells(0).slice(3)).toEqual(['12', '10', '2', '—'])
    expect(cells(1).slice(3)).toEqual(['3', '1', '—', '2'])
    expect(sheet().textContent).toContain(`1. Boru 20 mm — ${az['transit.reason.short']}`)
    expect(sheet().textContent).toContain(`2. Ventil — ${az['transit.reason.damaged']}`)
    expect(sheet().textContent).toContain(`${az['transit.history.receivedDiffering']} — `)
    expect(sheet().textContent).not.toContain(az['transit.print.sentBy'])
    expect(sheet().textContent).not.toContain('AZN')
  })
})

describe('the share of a sent cost', () => {
  it('rounds half away from zero, as the server does', () => {
    expect(shareAndRound('10.01', '1', '3', 2)).toBe('3.34')
    expect(shareAndRound('0.02', '1', '4', 2)).toBe('0.01')
    expect(shareAndRound('24.0000', '2.5', '12', 2)).toBe('5.00')
    expect(shareAndRound('1', '1', '0', 2)).toBeNull()
  })
})
