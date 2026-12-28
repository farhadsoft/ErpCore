import { act, cleanup, fireEvent, render, screen, waitFor } from '@testing-library/react'
import { IntlProvider } from 'react-intl'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { WindowPane } from '../components/WindowPane'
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
    'p-sand': { name: 'Qum', code: null, unit: 'KGM' },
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
let company: Record<string, string>

beforeEach(() => {
  resetUnsavedChanges()
  phone.on = false
  member.permissions = ['*']
  member.restrictLocations = undefined
  member.warehouseIds = undefined
  current = differing()
  company = { name: 'Demo MMC' }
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
      if (url.endsWith('/api/identity/company')) return json(company)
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
    await waitFor(() => expect(printed).toHaveBeenCalledTimes(1))
  }
  /** Until the names are there the key is stopped; after that it is left to the browser. */
  const ctrlP = (init: KeyboardEventInit = { key: 'p', code: 'KeyP' }) => fireEvent.keyDown(window, { ctrlKey: true, ...init })
  const namesRead = () => waitFor(() => expect(ctrlP({ key: 'p', code: 'KeyP', repeat: true })).toBe(true))
  /** Product names that come when the test says so. */
  const slowProducts = () => {
    let answer!: () => void
    let fail!: () => void
    loadRecords.mockImplementation(
      (_tenant: string, entity: string) =>
        new Promise((resolve, reject) => {
          answer = () => resolve(records[entity])
          fail = () => reject(new Error('offline'))
        }),
    )
    return { answer: () => act(async () => answer()), fail: () => act(async () => fail()) }
  }
  const printButton = () => screen.findByRole('button', { name: exact(az['reports.print']) })

  it('travels with the goods: a column to fill in, two signatures and no cost', async () => {
    current = {
      ...differing(),
      receipts: [],
      lines: differing().lines.map((line) => ({ ...line, open: line.quantity, goingBack: '0' })),
    }
    await print()

    expect(headings()).toEqual(['№', az['form.line.product'], az['form.line.unit'], az['transit.column.sent'], az['transit.print.arrived']])
    expect(cells(0)).toEqual(['1', 'Boru 20 mm', 'ədəd', '12', ''])
    expect(sheet().querySelector('.print-state')!.textContent).toBe(az['transit.mark.way'])
    expect(sheet().textContent).toContain('Demo MMC')
    expect(sheet().textContent).toContain(`${az['transit.print.sentBy']}:`)
    expect(sheet().textContent).toContain(`${az['transit.print.receivedBy']}:`)
    expect(sheet().textContent).not.toContain('AZN')
    expect(sheet().textContent).not.toContain('24,00')
  })

  /** Moved in one step (the receiver confirms nothing): the server gives no state, and a cost to whoever may see it. */
  const oneStep = (): StockDocument => ({
    ...differing(),
    transitState: undefined,
    receipts: undefined,
    lines: differing().lines.map((line) => ({ ...line, open: undefined, goingBack: undefined })),
  })

  it('is the same sheet for a transfer moved in one step, with no cost and nothing to fill in (ERPCO-770)', async () => {
    current = oneStep()
    await print()

    expect(headings()).toEqual(['№', az['form.line.product'], az['form.line.unit'], az['transit.column.sent']])
    expect(cells(1)).toEqual(['2', 'Ventil', 'ədəd', '3'])
    expect(sheet().querySelector('.print-state')).toBeNull()
    expect(sheet().textContent).toContain('Demo MMC')
    expect(sheet().textContent).toContain('Mərkəzi')
    expect(sheet().textContent).toContain('Mağaza')
    expect(sheet().textContent).toContain(`${az['transit.print.sentBy']}:`)
    expect(sheet().textContent).toContain(`${az['transit.print.receivedBy']}:`)
    expect(sheet().textContent).not.toMatch(/AZN|₼|24,00|2,00/)
  })

  it('ends with the last two lines, the count, a quantity per unit and the signatures in one block (ERPCO-773)', async () => {
    current = oneStep()
    current.lines = [...current.lines, { lineNo: 3, productId: 'p-sand', quantity: '37.5' }]
    await print()

    const [first, end] = [...sheet().querySelectorAll('tbody')]
    expect(first.querySelectorAll('tr')).toHaveLength(1)
    expect(end.className).toBe('print-end')
    expect([...end.querySelectorAll('tr')].map((row) => row.firstElementChild!.textContent).slice(0, 3)).toEqual([
      '2',
      '3',
      '3 sətir · 15 ədəd · 37,5 kq',
    ])
    expect(end.querySelectorAll('.print-signatures > div')).toHaveLength(2)
  })

  it('names the shop with its address and phone, and its own number on every page', async () => {
    company = { name: 'Demo MMC', addressLine1: 'Nizami 12', postalCode: 'AZ1000', city: 'Bakı', phone: '+994 12 000 00 00' }
    current = { ...oneStep(), number: 'A"7' }
    await print()

    expect([...sheet().querySelector('.print-company')!.children].map((part) => part.textContent)).toEqual([
      'Demo MMC',
      'Nizami 12, AZ1000 Bakı',
      'Tel.: +994 12 000 00 00',
    ])
    expect(sheet().querySelector('.print-number')!.textContent).toBe('№ A"7 · 24.12.2026')
    expect(sheet().querySelector('style')!.textContent).toContain('content: "A\\22 7 · " counter(page) " / " counter(pages)')
  })

  it.each([
    ['moved in one step', oneStep],
    ['sent and received', differing],
  ])('is what Ctrl+P gives too, for a transfer %s', async (_, document) => {
    current = document()
    view()
    await printButton()
    await namesRead()
    expect(sheet()).toBeNull()

    fireEvent(window, new Event('beforeprint'))
    expect(cells(0).slice(0, 4)).toEqual(['1', 'Boru 20 mm', 'ədəd', '12'])
    expect(sheet().textContent).not.toMatch(/AZN|₼|24,00/)

    fireEvent(window, new Event('afterprint'))
    expect(sheet()).toBeNull()
  })

  it('is what Ctrl+P gives while the receive form is open', async () => {
    view()
    await press(az['transit.confirmReturn'])
    await namesRead()

    fireEvent(window, new Event('beforeprint'))

    expect(sheet()).not.toBeNull()
  })

  it('stays out of the way of Ctrl+P in another window', async () => {
    current = oneStep()
    const pane = (shown: boolean) => (
      <IntlProvider locale="az" messages={az} defaultLocale="en">
        <WindowPane windowKey="document:1" shown={shown}>
          <StockDocumentView kind="transfer" id="d-1" onClose={() => {}} />
        </WindowPane>
      </IntlProvider>
    )
    const { rerender } = render(pane(true))
    await printButton()
    await namesRead()

    rerender(pane(false))
    fireEvent(window, new Event('beforeprint'))
    expect(sheet()).toBeNull()

    rerender(pane(true))
    await namesRead()
    fireEvent(window, new Event('beforeprint'))
    expect(sheet()).not.toBeNull()
  })

  it('leaves the page once printed, so a later print of something else does not give it', async () => {
    await print()
    expect(sheet()).not.toBeNull()

    fireEvent(window, new Event('afterprint'))

    expect(sheet()).toBeNull()
  })

  describe.each([
    ['moved in one step', oneStep],
    ['sent and received', differing],
  ])('while the product names are on their way, for a transfer %s', (_, document) => {
    const printed = vi.fn()
    beforeEach(() => {
      printed.mockReset()
      vi.stubGlobal('print', printed)
      current = document()
    })

    it.each([
      ['the button', async () => fireEvent.click(await printButton())],
      ['Ctrl+P', async () => expect(ctrlP()).toBe(false)],
      ['Ctrl+P on a Ukrainian keyboard', async () => expect(ctrlP({ key: 'з', code: 'KeyP' })).toBe(false)],
    ])('%s waits, says so, and then prints the names', async (_ask, ask) => {
      const { answer } = slowProducts()
      view()
      await printButton()
      await ask()

      expect(await screen.findByText(az['print.waiting'])).toBeTruthy()
      expect(printed).not.toHaveBeenCalled()
      expect(sheet()).toBeNull()

      await answer()
      await waitFor(() => expect(printed).toHaveBeenCalledTimes(1))
      expect(cells(0).slice(0, 4)).toEqual(['1', 'Boru 20 mm', 'ədəd', '12'])
      expect(sheet().textContent).toContain('Mağaza')
      expect(screen.queryByText(az['print.waiting'])).toBeNull()
    })

    it('says that nothing was printed when they cannot be read, and reads them again when asked again', async () => {
      const { fail, answer } = slowProducts()
      view()
      fireEvent.click(await printButton())
      await screen.findByText(az['print.waiting'])
      await fail()

      expect((await screen.findByRole('alert')).textContent).toBe(az['print.namesFailed'])
      expect(printed).not.toHaveBeenCalled()
      expect(sheet()).toBeNull()

      fireEvent.click(button(az['reports.print']))
      await screen.findByText(az['print.waiting'])
      expect(screen.queryByText(az['print.namesFailed'])).toBeNull()
      await answer()
      await waitFor(() => expect(printed).toHaveBeenCalledTimes(1))
      expect(cells(0)[1]).toBe('Boru 20 mm')
    })

    it('gives the browser menu a page that says why, never a sheet with dashes', async () => {
      slowProducts()
      view()
      await printButton()

      fireEvent(window, new Event('beforeprint'))

      expect(sheet()).toBeNull()
      expect(window.document.querySelector('.print-sheet')!.textContent).toBe(az['print.notReady'])
    })
  })

  it('prints nothing without the warehouse names either', async () => {
    const answered = vi.mocked(fetch).getMockImplementation()!
    vi.mocked(fetch).mockImplementation(async (input, init) =>
      String(input).includes('/warehouses') ? json({}, 500) : answered(input, init),
    )
    const printed = vi.fn()
    vi.stubGlobal('print', printed)
    view()
    await press(az['reports.print'])

    expect((await screen.findByText(az['print.namesFailed'])).textContent).toBeTruthy()
    expect(printed).not.toHaveBeenCalled()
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
