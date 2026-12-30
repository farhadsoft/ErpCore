import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react'
import { IntlProvider } from 'react-intl'
import { afterEach, describe, expect, it, vi } from 'vitest'
import { json, TODAY } from '../expenses/testing'
import az from '../locales/az.json'
import { TILLS, ownerMoney, serveTills, till, transfer } from './testing'
import { Tills } from './Tills'

vi.setConfig({ testTimeout: 15_000 })
const session = vi.hoisted(() => ({ permissions: [] as string[], warehouseIds: null as string[] | null }))
vi.mock('../auth/AuthProvider', () => ({
  useAuth: () => ({
    user: {
      userId: 'u-me',
      permissions: session.permissions,
      restrictLocations: session.warehouseIds !== null,
      warehouseIds: session.warehouseIds ?? undefined,
    },
  }),
}))

afterEach(() => {
  cleanup()
  vi.unstubAllGlobals()
  session.warehouseIds = null
})

const open = (...permissions: string[]) => openOn(undefined, ...permissions)
function openOn(day: string | undefined, ...permissions: string[]) {
  session.permissions = ['payments.out', ...permissions]
  render(
    <IntlProvider locale="az" messages={az} defaultLocale="en">
      <Tills initialDate={day} />
    </IntlProvider>,
  )
}
const plain = (node: Element | null | undefined) => node?.textContent?.replace(/\s/g, ' ') ?? ''
const sum = (text: string) => new RegExp(text.replace('-', '[-−]'))
const press = (name: string | RegExp) => fireEvent.click(screen.getByRole('button', { name }))

/** Opens one of the two windows from the till screen and waits until it has the shops. */
async function openWindow(title: string, shop?: string) {
  await screen.findByText(az['till.day.now'])
  if (shop) {
    press(shop)
    await screen.findByText(az['till.out.none'])
  }
  press(title)
  const dialog = await screen.findByRole('dialog')
  await waitFor(() => expect(within(dialog).queryAllByRole('option').length).toBeGreaterThan(0))
  return dialog
}
const field = (dialog: HTMLElement, label: string) => within(dialog).getByLabelText<HTMLSelectElement>(label)
const options = (select: HTMLSelectElement) => [...select.options].map((option) => option.textContent)
const type = (dialog: HTMLElement, amount: string) =>
  fireEvent.change(within(dialog).getByLabelText(az['payment.amount']), { target: { value: amount } })
const lines = (dialog: HTMLElement) => [...dialog.querySelectorAll('.till-after')].map(plain)
const submit = (dialog: HTMLElement) => fireEvent.submit(dialog.querySelector('form')!)
const dated = (dialog: HTMLElement) =>
  waitFor(() => expect(within(dialog).getByLabelText<HTMLInputElement>(az['payment.date']).value).toBe(TODAY))

describe('moving money', () => {
  it('starts at the till on screen, shows what it will hold and sends the move', async () => {
    const { sent } = serveTills({ answer: () => json(transfer('1', { fromWarehouseId: 'w-2', fromWarehouseName: 'Nərimanov' }), 201) })
    open()
    const dialog = await openWindow(az['move.title'], 'Nərimanov')

    expect(field(dialog, az['move.from']).value).toBe('cash:w-2')
    expect(field(dialog, az['move.to']).value).toBe('bank')
    await dated(dialog)
    type(dialog, '100')
    expect(lines(dialog)).toHaveLength(1)
    expect(lines(dialog)[0]).toMatch(/495,00.*→.*395,00/)
    expect(within(dialog).queryByRole('status')).toBeNull()

    press(/Köçür: 100,00/)

    expect(await within(dialog).findByText(az['move.recorded'])).toBeTruthy()
    expect(sent).toHaveLength(1)
    expect(sent[0].path).toBe('/api/payments/transfers')
    expect(sent[0].key).toBeTruthy()
    expect(sent[0].body).toEqual({ date: TODAY, fromMethod: 'cash', fromWarehouseId: 'w-2', toMethod: 'bank', amount: '100' })
  })

  it('warns before a till goes below zero, and still records it', async () => {
    const { sent } = serveTills({ answer: () => json(transfer('1'), 201) })
    open()
    const dialog = await openWindow(az['move.title'], 'Nərimanov')
    fireEvent.change(field(dialog, az['move.to']), { target: { value: 'cash:w-1' } })
    await dated(dialog)
    type(dialog, '500')

    expect(lines(dialog)).toHaveLength(2)
    expect(lines(dialog)[0]).toMatch(sum('495,00.*→.*-5,00'))
    expect(lines(dialog)[1]).toMatch(/615,00.*→.*1 115,00/)
    expect(plain(within(dialog).getByRole('status'))).toBe(az['move.below'].replace('{name}', 'Kassa · Nərimanov'))

    submit(dialog)
    await within(dialog).findByText(az['move.recorded'])
    expect(sent[0].body).toMatchObject({ fromWarehouseId: 'w-2', toMethod: 'cash', toWarehouseId: 'w-1', amount: '500' })
  })

  it('sends nothing when both places are the same', async () => {
    const { sent } = serveTills()
    open()
    const dialog = await openWindow(az['move.title'])
    fireEvent.change(field(dialog, az['move.from']), { target: { value: 'bank' } })
    fireEvent.change(field(dialog, az['move.to']), { target: { value: 'bank' } })
    await dated(dialog)
    type(dialog, '5')
    submit(dialog)

    expect(within(dialog).getByRole('alert').textContent).toContain(az['refusal.payments.transfer_same_place'])
    expect(sent).toHaveLength(0)
  })

  it('names the one field left empty, the amount or the date, and sends nothing', async () => {
    const { sent } = serveTills()
    open()
    const dialog = await openWindow(az['move.title'])
    await dated(dialog)
    submit(dialog)
    expect(within(dialog).getByRole('alert').textContent).toContain(az['move.incomplete.amount'])

    type(dialog, '5')
    fireEvent.change(within(dialog).getByLabelText(az['payment.date']), { target: { value: '' } })
    submit(dialog)
    expect(within(dialog).getByRole('alert').textContent).toContain(az['move.incomplete.date'])
    expect(sent).toHaveLength(0)
  })

  it('takes money out of a closed shop and of the cash without a shop, and puts none into them', async () => {
    const { sent } = serveTills({
      tills: () => ({ ...TILLS, rows: [...TILLS.rows, till('w-9', 'Köhnə', { active: false }), till(null, null)] }),
      warehouses: [
        { id: 'w-1', name: 'Gənclik', isActive: true },
        { id: 'w-2', name: 'Nərimanov', isActive: true },
        { id: 'w-9', name: 'Köhnə', isActive: false },
      ],
      answer: () => json(transfer('1', { fromWarehouseId: null, fromWarehouseName: null }), 201),
    })
    open()
    const dialog = await openWindow(az['move.title'])

    expect(options(field(dialog, az['move.from']))).toEqual(['Kassa · Gənclik', 'Kassa · Nərimanov', 'Kassa · Köhnə', az['move.noShop'], az['expense.from.bank']])
    expect(options(field(dialog, az['move.to']))).toEqual(['Kassa · Gənclik', 'Kassa · Nərimanov', az['expense.from.bank']])

    fireEvent.change(field(dialog, az['move.from']), { target: { value: 'cash:' } })
    await dated(dialog)
    type(dialog, '7,50')
    submit(dialog)
    await within(dialog).findByText(az['move.recorded'])
    expect(sent[0].body).toEqual({ date: TODAY, fromMethod: 'cash', fromNoShop: true, toMethod: 'bank', amount: '7.50' })
  })

  it('lets a member limited to a shop give from it to any till, and offers no bank', async () => {
    session.warehouseIds = ['w-1']
    serveTills({ tills: () => ({ rows: [TILLS.rows[0]], total: null, bookBalance: null, currency: 'AZN' }) })
    open()
    const dialog = await openWindow(az['move.title'])

    expect(options(field(dialog, az['move.from']))).toEqual(['Kassa · Gənclik'])
    expect(options(field(dialog, az['move.to']))).toEqual(['Kassa · Gənclik', 'Kassa · Nərimanov'])
    expect(field(dialog, az['move.to']).value).toBe('cash:w-2')
    expect(within(dialog).getByLabelText<HTMLInputElement>(az['payment.date']).min).toBe(TODAY)
  })

  it('repeats a move whose answer was lost with the same key', async () => {
    const { sent } = serveTills({ answer: (_, attempt) => (attempt === 1 ? json({}, 500) : json(transfer('1'), 201)) })
    open()
    const dialog = await openWindow(az['move.title'])
    await dated(dialog)
    type(dialog, '10')
    expect(lines(dialog)[0]).toContain('→')
    submit(dialog)
    expect(await within(dialog).findByText(az['lost.unknown'], { exact: false })).toBeTruthy()

    // The balance may hold the move already: no "after" for the same move, one again for another.
    expect(lines(dialog)[0]).not.toContain('→')
    type(dialog, '11')
    expect(lines(dialog)[0]).toContain('→')
    type(dialog, '10')
    expect(lines(dialog)[0]).not.toContain('→')
    submit(dialog)
    await within(dialog).findByText(az['move.recorded'])

    expect(sent).toHaveLength(2)
    expect(sent[1].key).toBe(sent[0].key)
  })
})

describe("the owner's money", () => {
  it('asks which way it went before it records anything', async () => {
    const { sent } = serveTills()
    open()
    const dialog = await openWindow(az['ownerMoney.title'], 'Nərimanov')
    await dated(dialog)
    type(dialog, '20')
    submit(dialog)

    expect(within(dialog).getByRole('alert').textContent).toContain(az['refusal.payments.direction_invalid'])
    expect(sent).toHaveLength(0)
  })

  it('records what the owner took out of the till on screen', async () => {
    const { sent } = serveTills({ answer: () => json(ownerMoney('1', { direction: 'out', amount: '500.00' }), 201) })
    open()
    const dialog = await openWindow(az['ownerMoney.title'], 'Nərimanov')
    fireEvent.click(within(dialog).getByRole('radio', { name: az['ownerMoney.out'] }))
    await dated(dialog)
    type(dialog, '500')

    expect(field(dialog, az['expense.shop']).value).toBe('w-2')
    expect(lines(dialog)[0]).toMatch(sum('495,00.*→.*-5,00'))
    expect(within(dialog).getByRole('status')).toBeTruthy()
    submit(dialog)

    await within(dialog).findByText(az['move.recorded'])
    expect(sent[0].path).toBe('/api/payments/owner-money')
    expect(sent[0].body).toEqual({ date: TODAY, direction: 'out', method: 'cash', amount: '500', warehouseId: 'w-2' })
  })

  it('shows no "after" for a record whose answer was lost', async () => {
    serveTills({ answer: () => json({}, 500) })
    open()
    const dialog = await openWindow(az['ownerMoney.title'], 'Nərimanov')
    fireEvent.click(within(dialog).getByRole('radio', { name: az['ownerMoney.out'] }))
    await dated(dialog)
    type(dialog, '500')
    submit(dialog)

    expect(await within(dialog).findByText(az['lost.unknown'], { exact: false })).toBeTruthy()
    expect(lines(dialog)[0]).not.toContain('→')
    expect(within(dialog).queryByRole('status')).toBeNull()
  })

  it.each([
    ['a closed shop', 'Köhnə'],
    ['the cash without a shop', az['till.noShop']],
  ])("offers no owner's money on the till of %s", async (_, name) => {
    serveTills({ tills: () => ({ ...TILLS, rows: [...TILLS.rows, till('w-9', 'Köhnə', { active: false }), till(null, null)] }) })
    open()
    await screen.findByText(az['till.day.now'])
    expect(screen.getByRole('button', { name: az['ownerMoney.title'] })).toBeTruthy()

    press(name)
    await screen.findByText(az['till.out.none'])

    expect(screen.queryByRole('button', { name: az['ownerMoney.title'] })).toBeNull()
    expect(screen.getByRole('button', { name: az['move.title'] })).toBeTruthy()
  })

  it('names no shop for the bank', async () => {
    const { sent } = serveTills({ answer: () => json(ownerMoney('1', { method: 'bank', warehouseId: null }), 201) })
    open()
    const dialog = await openWindow(az['ownerMoney.title'])
    fireEvent.click(within(dialog).getByRole('radio', { name: az['ownerMoney.in'] }))
    fireEvent.change(field(dialog, az['ownerMoney.into']), { target: { value: 'bank' } })
    await dated(dialog)
    type(dialog, '30')

    expect(within(dialog).queryByLabelText(az['expense.shop'])).toBeNull()
    expect(lines(dialog)).toHaveLength(0)
    submit(dialog)
    await within(dialog).findByText(az['move.recorded'])
    expect(sent[0].body).toEqual({ date: TODAY, direction: 'in', method: 'bank', amount: '30' })
  })
})

describe('the month of moves', () => {
  const moved = [
    transfer('1'),
    transfer('2', { toMethod: 'cash', toWarehouseId: 'w-2', toWarehouseName: 'Nərimanov', amount: '50.00', books: 'none' }),
    transfer('3', { amount: '8.00', books: 'pending' }),
  ]
  const owners = [ownerMoney('4'), ownerMoney('5', { direction: 'out', method: 'bank', warehouseId: null, amount: '20.00' })]
  const row = (number: string) => plain(screen.getByText(number).closest('tr'))

  it('asks for the owner\u2019s money only after the transfers have come (ERPCO-738)', async () => {
    serveTills({ transfers: moved, owner: owners })
    const served = globalThis.fetch
    const asked: string[] = []
    let release = () => {}
    vi.stubGlobal('fetch', async (input: RequestInfo | URL, init?: RequestInit) => {
      const path = new URL(String(input), window.location.origin).pathname
      asked.push(path)
      if (path === '/api/payments/transfers') {
        await new Promise<void>((resolve) => {
          release = resolve
        })
      }
      return served(input, init)
    })
    open()
    await waitFor(() => expect(asked).toContain('/api/payments/transfers'))
    await new Promise((resolve) => setTimeout(resolve, 20))
    expect(asked).not.toContain('/api/payments/owner-money')

    release()
    await screen.findByText('PK/2026/1')
    expect(asked).toContain('/api/payments/owner-money')
  })

  it('adds up what the records did to the tills and to the bank', async () => {
    const { reads } = serveTills({ transfers: moved, owner: owners })
    open('payments.reverse')
    await screen.findByText('PK/2026/1')

    // Out of the tills 100 and 8, the move between two tills changes nothing, 30 in: -78. Into the bank 108, 20 out: 88.
    expect(plain(screen.getByText(az['move.sum.tills']).nextElementSibling)).toMatch(sum('^-78,00'))
    expect(plain(screen.getByText(az['move.sum.bank']).nextElementSibling)).toMatch(/^88,00/)
    expect(row('SP/2026/5')).toMatch(sum('-20,00'))
    expect(reads).toContain('/api/payments/transfers?from=2026-12-01&to=2026-12-31')

    fireEvent.change(screen.getByLabelText(az['move.period']), { target: { value: 'lastMonth' } })
    await waitFor(() => expect(reads).toContain('/api/payments/owner-money?from=2026-11-01&to=2026-11-30'))
  })

  it('offers to reverse only what is in the books or waits for none, and only with the right', async () => {
    serveTills({ transfers: moved, owner: [ownerMoney('4', { reversedById: 'x' })] })
    open('payments.reverse')
    await screen.findByText('PK/2026/1')

    const offered = () => screen.queryAllByRole('button', { name: new RegExp(`^${az['journal.action.cancelRecord']}: `) })
    expect(offered().map((button) => button.getAttribute('aria-label')!.split(': ')[1]).sort()).toEqual(['PK/2026/1', 'PK/2026/2'])
    cleanup()

    open()
    await screen.findByText('PK/2026/1')
    expect(offered()).toHaveLength(0)
  })

  it('offers a member limited to shops no reverse of a move with an end that is not theirs', async () => {
    session.warehouseIds = ['w-1', 'w-2']
    serveTills({
      tills: () => ({ rows: TILLS.rows.slice(0, 2), total: null, bookBalance: null, currency: 'AZN' }),
      transfers: [
        moved[0],
        moved[1],
        transfer('6', { toMethod: 'cash', toWarehouseId: 'w-3', toWarehouseName: 'Yeni' }),
      ],
      owner: [owners[0]],
    })
    open('payments.reverse')
    await screen.findByText('PK/2026/6')

    const offered = screen.getAllByRole('button', { name: new RegExp(`^${az['journal.action.cancelRecord']}: `) })
    expect(offered.map((button) => button.getAttribute('aria-label')!.split(': ')[1]).sort()).toEqual(['PK/2026/2', 'SP/2026/4'])
  })

  it('asks for the shop that is chosen and signs each sum for it', async () => {
    const { reads } = serveTills({ transfers: [moved[1]] })
    open()
    await screen.findByText(az['till.day.now'])
    press('Nərimanov')
    await screen.findByText('PK/2026/2')

    expect(reads).toContain('/api/payments/transfers?from=2026-12-01&to=2026-12-31&warehouseId=w-2')
    expect(row('PK/2026/2')).toContain('50,00')
    expect(row('PK/2026/2')).not.toMatch(sum('-50,00'))
    expect(screen.queryByText(az['move.sum.bank'])).toBeNull()
  })

  it('keeps the bank in the list of a company with one till', async () => {
    const { reads } = serveTills({
      tills: () => ({ ...TILLS, rows: [TILLS.rows[0]], total: '615.00' }),
      owner: [owners[1]],
    })
    open()

    expect(await screen.findByText('SP/2026/5')).toBeTruthy()
    expect(reads).toContain('/api/payments/transfers?from=2026-12-01&to=2026-12-31')
  })

  it('opens on the one day of a search hit, and reads the whole month when it is chosen', async () => {
    const { reads } = serveTills({ transfers: [moved[0]] })
    openOn('2026-12-01')
    await screen.findByText('PK/2026/1')
    expect(reads).toContain('/api/payments/transfers?from=2026-12-01&to=2026-12-01')

    // The day and the month start on the same date.
    fireEvent.change(screen.getByLabelText(az['move.period']), { target: { value: 'thisMonth' } })
    await waitFor(() => expect(reads).toContain('/api/payments/transfers?from=2026-12-01&to=2026-12-31'))
  })

  it('shows a member of several shops the hit of another till than the first', async () => {
    session.warehouseIds = ['w-1', 'w-2']
    serveTills({
      tills: () => ({ rows: TILLS.rows.slice(0, 2), total: null, bookBalance: null, currency: 'AZN' }),
      owner: [ownerMoney('7', { warehouseId: 'w-2', warehouseName: 'Nərimanov' })],
    })
    openOn(TODAY)

    expect(await screen.findByText('SP/2026/7')).toBeTruthy()
  })

  it.each([
    ['PK/2026/1', '/api/payments/transfers/1/reverse'],
    ['SP/2026/4', '/api/payments/owner-money/4/reverse'],
  ])('takes back %s with a date and a reason', async (number, path) => {
    const { sent } = serveTills({ transfers: moved, owner: owners, answer: () => json(transfer('9', { reversesId: '1' }), 201) })
    open('payments.reverse')
    await screen.findByText(number)
    press(`${az['journal.action.cancelRecord']}: ${number}`)
    const dialog = await screen.findByRole('dialog')
    await waitFor(() => expect(within(dialog).getByLabelText<HTMLInputElement>(az['journal.reverse.date']).value).toBe(TODAY))
    fireEvent.change(within(dialog).getByLabelText(az['journal.reverse.reason']), { target: { value: 'səhv' } })
    submit(dialog)

    expect(await screen.findByText(az['journal.reverse.done'])).toBeTruthy()
    expect(sent[0].path).toBe(path)
    expect(sent[0].body).toEqual({ date: TODAY, reason: 'səhv' })
  })
})
