import { cleanup, fireEvent, render, renderHook, screen, waitFor, within } from '@testing-library/react'
import type { ReactNode } from 'react'
import { IntlProvider } from 'react-intl'
import { afterEach, describe, expect, it, vi } from 'vitest'
import { json, refusal, TODAY } from '../expenses/testing'
import { useMoneyDocuments } from '../journal/useMoneyDocuments'
import az from '../locales/az.json'
import { CustomerDebts } from './CustomerDebts'
import { OpeningMoney } from './OpeningMoney'
import { debt, serveTills } from './testing'

vi.setConfig({ testTimeout: 15_000 })
const session = vi.hoisted(() => ({ permissions: [] as string[], limited: false }))
vi.mock('../auth/AuthProvider', () => ({
  useAuth: () => ({
    user: { userId: 'u-me', permissions: session.permissions, restrictLocations: session.limited, warehouseIds: ['w-1'] },
  }),
}))

afterEach(() => {
  cleanup()
  vi.unstubAllGlobals()
  session.limited = false
})

const Wrapper = ({ children }: { children: ReactNode }) => (
  <IntlProvider locale="az" messages={az} defaultLocale="en">
    {children}
  </IntlProvider>
)
const openings = () => ({ startDate: '2026-12-01', currency: 'AZN', rows: [] })
const partly = debt('d-2', { number: 'FS-61', documentDate: '2026-11-28', amount: '320.00', paid: '100.00', remaining: '220.00' })
const settled = debt('d-3', { number: 'FS-39', amount: '90.00', paid: '90.00', remaining: '0.00' })

function openScreen(...permissions: string[]) {
  session.permissions = ['payments.out', ...permissions]
  render(<OpeningMoney />, { wrapper: Wrapper })
}
function openCard(...permissions: string[]) {
  session.permissions = permissions
  render(<CustomerDebts customerId="c-1" />, { wrapper: Wrapper })
}
const payButton = (number: string) => `${az['opening.debt.pay']}: Sahil Market, ${number}`
const dialog = () => screen.findByRole('dialog', { name: az['payment.title'] })
const submit = (window: HTMLElement) => fireEvent.submit(window.querySelector('form')!)
const amountBox = (window: HTMLElement) => within(window).getByLabelText(az['payment.amount']) as HTMLInputElement

describe('paying an old debt', () => {
  it('takes the payment from the saved list: the summary of the debt, what is left offered, and the debt named in the request', async () => {
    const { sent, reads } = serveTills({ openings, debts: () => [partly], answer: () => json({ id: 'p-1' }, 201) })
    openScreen('payments.read', 'payments.write')

    fireEvent.click(await screen.findByRole('button', { name: payButton('FS-61') }))
    const window = await dialog()
    await waitFor(() => expect(amountBox(window).value).toBe('220,00'))
    const summary = window.querySelector('.dialog-summary')!.textContent
    expect(summary).toContain('Sahil Market')
    expect(summary).toContain('FS-61 · 28.11.2026')
    expect(summary).toMatch(/320,00.*100,00.*220,00/)
    const date = within(window).getByLabelText(az['payment.date']) as HTMLInputElement
    await waitFor(() => expect(date.value).toBe(TODAY))
    expect(date.min).toBe('2026-12-01')

    const before = reads.filter((path) => path === '/api/payments/opening-debts').length
    submit(window)

    await screen.findByText(az['payment.saved'])
    expect(sent.map(({ method, path, body }) => [method, path, body])).toEqual([
      ['POST', '/api/payments/payments', { openingDebtId: 'd-2', paymentDate: TODAY, method: 'cash', amount: '220.00' }],
    ])
    expect(sent[0].key).toBeTruthy()
    expect(screen.queryByRole('dialog')).toBeNull()
    await waitFor(() => expect(reads.filter((path) => path === '/api/payments/opening-debts').length).toBeGreaterThan(before))
  })

  it('offers the receipt of the money just taken, with the old document on it', async () => {
    const printed = vi.fn()
    vi.stubGlobal('print', printed)
    const taken = {
      id: 'p-1', invoiceId: null, openingDebtId: 'd-2', customerId: 'c-1', paymentDate: TODAY, method: 'cash', amount: '220.00', currency: 'AZN',
    }
    serveTills({ openings, debts: () => [partly], answer: () => json(taken, 201) })
    openCard('payments.read', 'payments.write')
    fireEvent.click(await screen.findByRole('button', { name: payButton('FS-61') }))
    const window = await dialog()
    await waitFor(() => expect(amountBox(window).value).toBe('220,00'))
    submit(window)

    fireEvent.click(await screen.findByRole('button', { name: az['print.receipt.action'] }))
    await waitFor(() => expect(printed).toHaveBeenCalledTimes(1))
    const copy = document.querySelector('.print-copy')!.textContent
    expect(copy).toContain('Sahil Market')
    expect(copy).toMatch(/FS-61 · 28\.11\.2026 · 320,00/)

    fireEvent(globalThis.window, new Event('afterprint'))
    fireEvent.click(screen.getByRole('button', { name: az['print.receipt.close'] }))
    expect(screen.queryByText(az['payment.saved'])).toBeNull()
  })

  it('names only the empty box, the amount or the date, and puts the cursor in it (decision 174)', async () => {
    const { sent } = serveTills({ openings, debts: () => [partly], answer: () => json({ id: 'p-1' }, 201) })
    openScreen('payments.read', 'payments.write')
    fireEvent.click(await screen.findByRole('button', { name: payButton('FS-61') }))
    const window = await dialog()
    await waitFor(() => expect(amountBox(window).value).toBe('220,00'))
    const date = within(window).getByLabelText(az['payment.date']) as HTMLInputElement
    await waitFor(() => expect(date.value).toBe(TODAY))

    fireEvent.change(amountBox(window), { target: { value: '' } })
    submit(window)
    await within(window).findByText(az['payment.incomplete.amount'])
    expect(document.activeElement).toBe(amountBox(window))

    fireEvent.change(amountBox(window), { target: { value: '10' } })
    fireEvent.change(date, { target: { value: '' } })
    submit(window)
    await within(window).findByText(az['payment.incomplete.date'])
    expect(document.activeElement).toBe(date)
    expect(sent).toHaveLength(0)
  })

  it('says more than what is left in the words of a debt and reads what is left again', async () => {
    let left = '220.00'
    serveTills({
      openings,
      debts: () => [{ ...partly, remaining: left }],
      answer: () => {
        left = '20.00'
        return refusal('payments.exceeds_outstanding', 409)
      },
    })
    openScreen('payments.read', 'payments.write')
    fireEvent.click(await screen.findByRole('button', { name: payButton('FS-61') }))
    const window = await dialog()
    await waitFor(() => expect(amountBox(window).value).toBe('220,00'))
    submit(window)

    // Decision 174: the old document, what is left of it and what was typed.
    expect((await within(window).findByRole('alert')).textContent?.replace(/\s/g, ' ')).toContain('FS-61: ödənilməli qalıq 20,00 ₼, siz 220,00 ₼ yazmısınız.')
    await waitFor(() => expect(window.querySelector('.dialog-summary-total')!.textContent).toContain('20,00'))
    expect(window.querySelector('.dialog-summary-total')!.textContent).not.toContain('220,00')
  })

  it('says that a debt is no longer listed', async () => {
    let listed = [partly]
    serveTills({ openings, debts: () => listed })
    openScreen('payments.read', 'payments.write')
    const button = await screen.findByRole('button', { name: payButton('FS-61') })
    listed = []
    fireEvent.click(button)

    const window = await dialog()
    expect((await within(window).findByRole('alert')).textContent).toContain(az['refusal.payments.opening_debt_not_found'])
  })

  it('offers payment only for a booked debt with something left, to a member who may record payments', async () => {
    serveTills({ openings, debts: () => [partly, settled, debt('d-4', { number: 'FS-70', books: 'pending' })] })
    openScreen('payments.read', 'payments.write')
    await screen.findByRole('button', { name: payButton('FS-61') })
    expect(screen.queryByRole('button', { name: payButton('FS-39') })).toBeNull()
    expect(screen.queryByRole('button', { name: payButton('FS-70') })).toBeNull()

    cleanup()
    openScreen('payments.read', 'payments.opening')
    await screen.findByRole('table', { name: az['opening.debt.title'] })
    expect(screen.queryByRole('button', { name: payButton('FS-61') })).toBeNull()
  })
})

describe('the old debts on the customer card', () => {
  it('lists the customer’s debts, the unpaid first, with what is left in all', async () => {
    const { reads } = serveTills({ debts: () => [settled, debt('d-1', { dueDate: '2026-12-05' }), partly] })
    openCard('payments.read', 'payments.write')

    const block = await screen.findByRole('region', { name: az['debts.card.title'] })
    expect(reads).toContain('/api/payments/opening-debts?customerId=c-1')
    expect(block.textContent).toContain('(3)')
    expect(block.querySelector('.customer-debts-left')!.textContent).toContain('400,00')
    const rows = within(block).getAllByRole('row')
    expect(rows[1].textContent).toContain('FS-57')
    expect(rows[1].textContent).toContain(az['payment.state.unpaid'])
    await within(rows[1]).findByText(az['opening.debt.overdue'])
    expect(rows[2].textContent).toContain(az['payment.state.partial'])
    expect(rows[3].textContent).toContain(az['payment.state.paid'])
    expect(within(rows[1]).getByRole('button', { name: payButton('FS-57') })).toBeTruthy()
    expect(within(rows[3]).queryByRole('button')).toBeNull()
  })

  it('marks a debt with no due date overdue from its document date, as the dashboard counts it', async () => {
    serveTills({ debts: () => [debt('d-1', { number: 'BEFORE', documentDate: '2026-11-30', dueDate: null })] })
    openCard('payments.read')

    const block = await screen.findByRole('region', { name: az['debts.card.title'] })
    await within(block).findByText(az['opening.debt.overdue'])
  })

  it('takes a payment from the card and reads the debts again', async () => {
    let paid = false
    const { sent } = serveTills({
      debts: () => [paid ? { ...partly, paid: '320.00', remaining: '0.00' } : partly],
      answer: () => {
        paid = true
        return json({ id: 'p-1' }, 201)
      },
    })
    openCard('payments.read', 'payments.write')
    fireEvent.click(await screen.findByRole('button', { name: payButton('FS-61') }))
    const window = await dialog()
    await waitFor(() => expect(amountBox(window).value).toBe('220,00'))
    await waitFor(() => expect((within(window).getByLabelText(az['payment.date']) as HTMLInputElement).value).toBe(TODAY))
    submit(window)

    await screen.findByText(az['payment.saved'])
    expect(sent[0].body).toMatchObject({ openingDebtId: 'd-2', amount: '220.00' })
    await screen.findByText(az['payment.state.paid'])
    expect(screen.queryByRole('button', { name: payButton('FS-61') })).toBeNull()
  })

  it('has no button for a debt that is not in the books yet', async () => {
    serveTills({ debts: () => [partly, debt('d-4', { number: 'FS-70', books: 'pending' })] })
    openCard('payments.read', 'payments.write')
    await screen.findByRole('button', { name: payButton('FS-61') })
    expect(screen.queryByRole('button', { name: payButton('FS-70') })).toBeNull()
  })

  it('has no button for a member who only reads payments', async () => {
    serveTills({ debts: () => [partly] })
    openCard('payments.read')

    await screen.findByRole('region', { name: az['debts.card.title'] })
    expect(screen.queryByRole('button')).toBeNull()
  })

  it('is not there for a customer with no debt', async () => {
    const { reads } = serveTills({ debts: () => [] })
    openCard('payments.read', 'payments.write')

    await waitFor(() => expect(reads).toContain('/api/payments/opening-debts?customerId=c-1'))
    expect(screen.queryByRole('region')).toBeNull()
  })

  it.each([
    ['a member limited to shops', ['payments.read', 'payments.write'], true],
    ['a member who may not read payments', ['parties.read'], false],
  ])('reads nothing for %s', async (_, permissions, limited) => {
    session.limited = limited
    const { reads } = serveTills({ debts: () => [partly] })
    openCard(...permissions)

    await new Promise((done) => setTimeout(done, 50))
    expect(reads).not.toContain('/api/payments/opening-debts?customerId=c-1')
    expect(screen.queryByRole('region')).toBeNull()
  })
})

describe('the money of an old debt in the lists', () => {
  it('names the old debt and its customer where an invoice would stand, and looks neither up', () => {
    const { reads } = serveTills({})
    session.permissions = ['payments.read']
    const row = { invoiceId: null, openingDebtId: 'd-2', oldNumber: 'FS-61', customerId: 'c-1', customerName: 'Sahil Market' }
    const { result } = renderHook(() => useMoneyDocuments([row]), { wrapper: Wrapper })

    expect(result.current(row)).toEqual({ number: 'Köhnə borc FS-61', customer: 'Sahil Market' })
    expect(reads).toEqual([])
  })
})
