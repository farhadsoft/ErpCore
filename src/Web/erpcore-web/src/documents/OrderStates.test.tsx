import { cleanup, fireEvent, render, renderHook, screen, waitFor, within } from '@testing-library/react'
import type { ReactNode } from 'react'
import { IntlProvider } from 'react-intl'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { WindowContext } from '../components/windowContext'
import az from '../locales/az.json'
import type { OrderDetail } from '../sales/orders'
import { resetUnsavedChanges } from '../unsaved'
import { SalesOrders } from './SalesOrders'
import { json, preview, stubApi, wrap } from './testing'
import { useOrderStates } from './useOrderStates'
import { InWindows } from './testingWindows'
import { DocumentWindowContext } from '../components/documentWindows'
import { DocumentScreen } from './DocumentScreen'

/* Paid, moved and sold of a customer order (plan 60, H5b): the list's columns and the line under the order's heading. */

const signedIn = vi.hoisted(() => ({ permissions: [] as string[] }))
vi.mock('../auth/AuthProvider', () => ({
  useAuth: () => ({ user: { userId: 'u-1', permissions: signedIn.permissions } }),
}))
vi.mock('./ReferenceSelect', async () => await import('./testingSelect'))
vi.mock('../metadata/useRecordNames', () => ({ useRecordNames: () => ({}), useRecordSummaries: () => ({}) }))

beforeEach(() => {
  resetUnsavedChanges()
  signedIn.permissions = ['sales.write', 'payments.read']
})
afterEach(() => {
  cleanup()
  localStorage.clear()
  vi.unstubAllGlobals()
})

const ORDER = '/api/sales/orders/o-1'
const order = (patch: object = {}) => ({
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
  lines: [{ id: 'ol-1', lineNo: 1, productId: 'p-1', productName: 'Mal 1', quantity: '10', openQuantity: '6', unitPrice: '10.00', discountPercent: '0' }],
  ...patch,
})
const partly = { sold: 'part', moved: 'part', paid: { state: 'part', amount: '180.00', total: '405.00' } }

function api(current: () => object, answers: Record<string, () => Response> = {}) {
  return stubApi({
    'GET /api/sales/orders': () => json(200, [current()]),
    [`GET ${ORDER}`]: () => json(200, current()),
    'GET /api/identity/company': () => json(200, { baseCurrency: 'AZN' }),
    'POST /api/sales/invoices/preview': () => json(200, preview),
    ...answers,
  })
}

async function list() {
  wrap(<InWindows><SalesOrders /></InWindows>)
  return (await screen.findByText('Demo Müştəri MMC')).closest('tr')!
}

async function openOrder() {
  fireEvent.doubleClick(await list())
  await screen.findByRole('heading', { name: /^Sifariş/ })
}

const cell = (row: HTMLElement, column: keyof typeof az) => row.querySelector(`td[data-label="${az[column]}"]`)
/** What a state shows in a table column, and what it says in full. */
const shown = (row: HTMLElement, column: keyof typeof az) => [
  cell(row, column)!.querySelector('.order-state-short')!.textContent,
  cell(row, column)!.querySelector('.order-state-long')!.textContent,
]
// An amount keeps its currency sign with a space that does not break.
const plain = (text: string) => text.replace(/\u00a0/g, ' ')
const stateLine = () => {
  const found = document.querySelector('.order-states')
  return found && plain(found.textContent!)
}

describe('the order list', () => {
  it('says how far each order is paid, moved and sold, with the amount paid', async () => {
    api(() => order(partly))
    const row = await list()
    expect(shown(row, 'order.paid.column')).toEqual([az['order.state.short.part'], az['payment.state.partial']])
    expect(shown(row, 'order.moved.column')).toEqual([az['order.state.short.part'], az['order.moved.part']])
    expect(shown(row, 'order.sold.column')).toEqual([az['order.state.short.part'], az['order.sold.part']])
    await waitFor(() => expect(plain(cell(row, 'order.paid.column')!.textContent!)).toContain('180,00 ₼'))
  })

  it('shows no amount for an order not paid, and a dash where "moved" does not arise', async () => {
    api(() => order({ sold: 'full', paid: { state: 'none', amount: '0.00', total: '405.00' } }))
    const row = await list()
    expect(cell(row, 'order.paid.column')!.querySelector('.paid-figure')).toBeNull()
    expect(cell(row, 'order.moved.column')!.textContent).toBe(az['sales.missing'])
    // A phone card drops a cell marked empty; this dash is said there too.
    expect(cell(row, 'order.moved.column')!.hasAttribute('data-empty')).toBe(false)
  })

  it('has no "paid" column, nor a choice of it, without payments.read', async () => {
    signedIn.permissions = ['sales.write']
    api(() => order({ sold: 'none', moved: 'none' }))
    const row = await list()
    expect(cell(row, 'order.paid.column')).toBeNull()
    expect(shown(row, 'order.moved.column')[1]).toBe(az['order.moved.none'])
    expect(screen.queryByRole('checkbox', { name: az['order.paid.column'] })).toBeNull()
    expect(screen.queryByRole('columnheader', { name: az['order.paid.column'] })).toBeNull()
  })
})

describe('the line under the order heading', () => {
  it('says paid with its amounts, moved and sold, while the badge stays "draft"', async () => {
    api(() => order(partly))
    await openOrder()
    expect(document.querySelector('.document-status')!.textContent).toBe(az['sales.status.draft'])
    await waitFor(() =>
      expect(stateLine()).toBe(
        `${az['payment.state.partial']}180,00 ₼ / 405,00 ₼${az['order.moved.part']}${az['order.sold.part']}`,
      ),
    )
  })

  it('says "Moved: —" where nothing was ever to be sent, and nothing of money without payments.read', async () => {
    signedIn.permissions = ['sales.write']
    api(() => order({ sold: 'full' }))
    await openOrder()
    expect(stateLine()).toBe(`${az['order.moved.column']}: ${az['sales.missing']}${az['order.sold.full']}`)
  })

  it('reads the order again after a save, whose answer says no states', async () => {
    let stored: object = order({ sold: 'none', moved: 'none', lines: [{ ...order().lines[0], openQuantity: '10' }] })
    const server = api(() => stored, {
      [`PUT ${ORDER}`]: () => {
        const answer = order({ version: 3, comment: 'x', lines: [{ ...order().lines[0], openQuantity: '10' }] })
        stored = { ...answer, sold: 'none', moved: 'part' }
        return json(200, answer)
      },
    })
    await openOrder()
    expect(stateLine()).toContain(az['order.moved.none'])
    fireEvent.change(screen.getByRole('textbox', { name: az['form.field.comment'] }), { target: { value: 'x' } })
    fireEvent.click(screen.getByRole('button', { name: /^Yadda saxla/ }))
    await waitFor(() => expect(stateLine()).toContain(az['order.moved.part']))
    expect(server.sent('GET', ORDER)).toHaveLength(2)
  })
  it('reads the states again after money is taken on the order', async () => {
    signedIn.permissions = ['sales.write', 'payments.read', 'payments.write']
    let taken = false
    const unsold = { sold: 'none', moved: 'none', lines: [{ ...order().lines[0], openQuantity: '10' }] }
    const advances = () => ({
      currency: 'AZN',
      held: taken ? '50.00' : '0',
      canTake: '100.00',
      rows: taken
        ? [{ id: 'a-1', kind: 'received', date: '2026-12-20', method: 'cash', amount: '50.00', currency: 'AZN', reversesId: null, reversedById: null }]
        : [],
      applications: [],
    })
    const state = () => ({ state: taken ? 'part' : 'none', amount: taken ? '50.00' : '0.00', total: '405.00' })
    api(() => order({ ...unsold, paid: state() }), {
      'GET /api/payments/orders/o-1/advances': () => json(200, advances()),
      'POST /api/payments/orders/o-1/advances': () => {
        taken = true
        return json(201, advances())
      },
    })
    await openOrder()
    expect(stateLine()).toContain(az['payment.state.unpaid'])
    const create = screen.getByRole('button', { name: 'Əsasında yarat ▾' })
    await waitFor(() => expect(create.getAttribute('aria-disabled')).not.toBe('true'))
    fireEvent.click(create)
    fireEvent.click(await screen.findByRole('menuitem', { name: az['payment.title'] }))
    const dialog = await screen.findByRole('dialog', { name: az['payment.title'] })
    fireEvent.change(within(dialog).getByRole('textbox', { name: 'Məbləğ' }), { target: { value: '50' } })
    fireEvent.click(within(dialog).getByRole('button', { name: 'Yadda saxla' }))

    await waitFor(() => expect(stateLine()).toContain('50,00 ₼ / 405,00 ₼'))
  })

  it.each([
    ['with payments.read', ['sales.write', 'payments.read'], ''],
    ['without payments.read', ['sales.write'], ''],
    ['with a typed quantity kept', ['sales.write'], '3'],
  ])('reads them once when the window is shown again, %s', async (_, permissions, typed) => {
    signedIn.permissions = permissions
    let moved = 'none'
    const server = api(() => order({ sold: 'none', moved }), {
      'GET /api/payments/orders/o-1/advances': () => json(200, { currency: 'AZN', held: '0', canTake: '0', rows: [], applications: [] }),
    })
    const shownTimes = (visit: number): ReactNode => (
      <IntlProvider locale="az" messages={az} defaultLocale="en">
        <WindowContext.Provider value={{ key: 'document:1', shown: true, visit }}>
          <DocumentWindowContext.Provider value={{ open: () => {}, close: () => {}, named: () => {} }}>
            <DocumentScreen opening={{ type: 'order', id: 'o-1' }} openItem={() => {}} />
          </DocumentWindowContext.Provider>
        </WindowContext.Provider>
      </IntlProvider>
    )
    const view = render(shownTimes(0))
    await screen.findByRole('heading', { name: /^Sifariş/ })
    expect(stateLine()).toContain(az['order.moved.none'])
    // With something typed the form keeps it and does not read the order; the line under the heading is still read.
    if (typed) fireEvent.change(screen.getByRole('textbox', { name: 'Miqdar 1' }), { target: { value: typed } })
    const before = server.sent('GET', ORDER).length

    // Stock moved in another window: nothing here says so until this one is shown again.
    moved = 'part'
    view.rerender(shownTimes(1))
    await waitFor(() => expect(stateLine()).toContain(az['order.moved.part']))
    expect(server.sent('GET', ORDER)).toHaveLength(before + 1)
    if (!typed) return
    const quantity = screen.getByRole<HTMLInputElement>('textbox', { name: 'Miqdar 1' })
    expect(quantity.value).toBe(typed)
    // Put back as saved, the form is clean again; the figures read for this showing stay.
    fireEvent.change(quantity, { target: { value: '10' } })
    expect(stateLine()).toContain(az['order.moved.part'])
  })
})

describe('reading the states again', () => {
  const read = { ...order(partly) } as unknown as OrderDetail
  const paid = { ...order({ sold: 'part', moved: 'part', paid: { state: 'full', amount: '405.00', total: '405.00' } }) }

  it('does so when the money on the order moves, and not when it is first read', async () => {
    const server = api(() => paid)
    const hook = renderHook(({ money }) => useOrderStates(read, money), { initialProps: { money: null as string | null } })
    hook.rerender({ money: '50.00 1' })
    expect(hook.result.current).toBe(read)
    expect(server.sent('GET', ORDER)).toHaveLength(0)
    // While the money is being read again nothing is known of a movement.
    hook.rerender({ money: null })
    hook.rerender({ money: '50.00 1' })
    expect(server.sent('GET', ORDER)).toHaveLength(0)
    hook.rerender({ money: '405.00 2' })
    // The old figure is not shown in the meantime.
    expect(hook.result.current).toBeNull()
    await waitFor(() => expect(hook.result.current?.paid?.state).toBe('full'))
    expect(server.sent('GET', ORDER)).toHaveLength(1)
  })

  it('shows nothing when that read fails', async () => {
    const server = api(() => paid, { [`GET ${ORDER}`]: () => json(500, { title: 'No.' }) })
    const hook = renderHook(({ money }) => useOrderStates(read, money), { initialProps: { money: '50.00 1' } })
    hook.rerender({ money: '405.00 2' })
    await waitFor(() => expect(server.sent('GET', ORDER)).toHaveLength(1))
    expect(hook.result.current).toBeNull()
  })
})
