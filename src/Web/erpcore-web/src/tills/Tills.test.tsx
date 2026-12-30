import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react'
import { IntlProvider } from 'react-intl'
import { afterEach, describe, expect, it, vi } from 'vitest'
import { expense } from '../expenses/testing'
import az from '../locales/az.json'
import { TILLS, serveTills, till } from './testing'
import { Tills } from './Tills'

vi.setConfig({ testTimeout: 15_000 })
const session = vi.hoisted(() => ({ permissions: [] as string[] }))
vi.mock('../auth/AuthProvider', () => ({ useAuth: () => ({ user: { userId: 'u-me', permissions: session.permissions } }) }))

afterEach(() => {
  cleanup()
  vi.unstubAllGlobals()
})

const open = (...permissions: string[]) => {
  session.permissions = ['payments.out', ...permissions]
  render(
    <IntlProvider locale="az" messages={az} defaultLocale="en">
      <Tills />
    </IntlProvider>,
  )
}
const plain = (node: Element | null | undefined) => node?.textContent?.replace(/\s/g, ' ')
const figure = (name: string) => plain(screen.getByText(name, { selector: 'dt' }).parentElement?.querySelector('dd'))
const big = () => plain(document.querySelector('.till-now strong'))
const shop = () => screen.findByLabelText<HTMLSelectElement>(az['expense.shop'])

describe('the tills', () => {
  it('starts with all shops: the total, and each till money was ever recorded in', async () => {
    const { reads } = serveTills()
    open()

    expect((await shop()).value).toBe('all')
    expect(big()).toContain('1 110,00')
    expect([...document.querySelectorAll('tbody tr')].map((row) => plain(row.querySelector('td')))).toEqual(['Gənclik', 'Nərimanov'])
    await screen.findByText(az['till.day.now'])
    expect(reads.filter((read) => read.includes('/today'))).toEqual(['/api/payments/tills/today'])
    expect(reads.some((read) => read.startsWith('/api/payments/expenses'))).toBe(false)
  })

  it('asks for the day and the expenses of the shop that is chosen', async () => {
    const { reads } = serveTills()
    open()
    await shop()
    fireEvent.click(screen.getByRole('button', { name: 'Nərimanov' }))

    await screen.findByText(az['till.out.none'])
    expect((await shop()).value).toBe('w-2')
    expect(big()).toContain('495,00')
    expect(reads).toContain('/api/payments/tills/today?warehouseId=w-2')
    expect(reads).toContain('/api/payments/expenses?from=2026-12-01&to=2026-12-25&warehouseId=w-2&method=cash')
  })

  it('shows what went out with a minus, the advances too, and what was moved with its own sign', async () => {
    serveTills({ day: { expenses: '0.00' } })
    open()
    await screen.findByText(az['till.day.now'])

    expect(figure(az['till.day.sales'])).toMatch(/^370,00/)
    expect(figure(az['till.day.advancesIn'])).toMatch(/^50,00/)
    expect(figure(az['till.day.returned'])).toMatch(/^[-−]20,00/)
    expect(figure(az['till.day.advancesBack'])).toMatch(/^[-−]10,00/)
    expect(figure(az['till.day.expenses'])).toMatch(/^0,00/)
    expect(figure(az['till.day.supplierPayments'])).toMatch(/^[-−]25,00/)
    expect(figure(az['till.day.transfers'])).toMatch(/^[-−]200,00/)
    expect(figure(az['till.day.ownerMoney'])).toMatch(/^300,00/)
    expect(figure(az['till.day.now'])).toMatch(/^1 530,00/)
  })

  it('warns of a till below zero, one without opening cash, and what the books lack', async () => {
    serveTills({
      tills: () => ({ ...TILLS, rows: [till('w-1', 'Gənclik', { balance: '-5.00', startDate: null })], total: '-5.00' }),
      day: { waiting: { count: 2, amount: '-7.00' } },
    })
    open()

    expect(await screen.findByText(az['till.below'])).toBeTruthy()
    expect(screen.getByText(az['till.notStarted'])).toBeTruthy()
    expect(plain(await screen.findByText(/^Hələ jurnalda olmayan/))).toMatch(/2 yazılış, [-−]7,00/)
    // One till: there is nothing to choose.
    expect(screen.queryByLabelText(az['expense.shop'])).toBeNull()
  })

  it('names the cash account only while it differs from the tills', async () => {
    serveTills({ tills: () => ({ ...TILLS, bookBalance: '1000.00' }) })
    open()
    expect(plain(await screen.findByText(/^Mühasibatda nağd pul/))).toContain('1 000,00')
    cleanup()

    serveTills()
    open()
    await screen.findByText(az['till.day.now'])
    expect(screen.queryByText(/^Mühasibatda nağd pul/)).toBeNull()
  })

  it('gives a member limited to some shops their own tills and no total', async () => {
    const { reads } = serveTills({ tills: () => ({ ...TILLS, rows: TILLS.rows.slice(0, 2), total: null, bookBalance: null }) })
    open()

    const choice = await shop()
    expect([...choice.options].map((option) => option.value)).toEqual(['w-1', 'w-2'])
    await screen.findByText(az['till.day.now'])
    expect(reads).toContain('/api/payments/tills/today?warehouseId=w-1')
    expect(reads).not.toContain('/api/payments/tills/today')
  })

  it('shows the cash of no shop apart, without another shop\'s expenses, and takes none there', async () => {
    const { reads } = serveTills({
      tills: () => ({ ...TILLS, rows: [...TILLS.rows, till(null, null, { balance: '7.00' })] }),
      expenses: [expense('1'), expense('2', { warehouseId: null, warehouseName: null, amount: '3.00' })],
    })
    open()
    fireEvent.change(await shop(), { target: { value: 'none' } })

    await waitFor(() => expect(document.querySelectorAll('tbody tr')).toHaveLength(1))
    expect(plain(document.querySelector('tbody tr'))).toMatch(/[-−]3,00/)
    expect(reads).toContain('/api/payments/tills/today?noShop=true')
    expect(screen.queryByRole('button', { name: az['expense.create'] })).toBeNull()
  })

  it('keeps a closed shop in the list and records nothing new in it', async () => {
    serveTills({ tills: () => ({ ...TILLS, rows: [TILLS.rows[0], till('w-9', 'Köhnə', { active: false, startDate: null })] }) })
    open()
    const choice = await shop()
    expect(choice.options[2].textContent).toBe('Köhnə (bağlıdır)')
    expect(screen.getByRole('button', { name: az['expense.create'] })).toBeTruthy()
    fireEvent.change(choice, { target: { value: 'w-9' } })

    await screen.findByText(az['till.day.now'])
    // Nobody can enter its opening cash any more.
    expect(screen.queryByText(az['till.notStarted'])).toBeNull()
    expect(screen.queryByRole('button', { name: az['expense.create'] })).toBeNull()
  })

  it('records an expense from the chosen till and reads the figures again', async () => {
    const { sent, reads } = serveTills()
    open()
    fireEvent.change(await shop(), { target: { value: 'w-2' } })
    fireEvent.click(screen.getByRole('button', { name: az['expense.create'] }))
    const dialog = await screen.findByRole('dialog')
    fireEvent.click(await within(dialog).findByRole('radio', { name: az['expense.article.transport'] }))
    const amount = within(dialog).getByLabelText(az['payment.amount'])
    fireEvent.change(amount, { target: { value: '35' } })
    fireEvent.blur(amount)
    await waitFor(() => expect(within(dialog).getByLabelText<HTMLSelectElement>(az['expense.shop']).value).toBe('w-2'))
    const before = reads.filter((read) => read === '/api/payments/tills').length
    fireEvent.submit(dialog.querySelector('form')!)

    await screen.findByText(az['expense.recorded'])
    expect(sent[0].body).toMatchObject({ warehouseId: 'w-2', method: 'cash', amount: '35' })
    await waitFor(() => expect(reads.filter((read) => read === '/api/payments/tills').length).toBeGreaterThan(before))
  })

  it('takes an expense back only with the right, and only one that is booked and not yet taken back', async () => {
    const expenses = [
      expense('1'),
      expense('2', { reversedById: '3' }),
      expense('3', { reversesId: '2', amount: '-35.00' }),
      expense('4', { books: 'pending' }),
    ]
    const { sent } = serveTills({ expenses })
    open('payments.reverse')
    fireEvent.change(await shop(), { target: { value: 'w-1' } })
    const buttons = await screen.findAllByRole('button', { name: new RegExp(`^${az['journal.action.cancelRecord']}`) })
    expect(buttons.map((button) => button.getAttribute('aria-label'))).toEqual([`${az['journal.action.cancelRecord']}: XM/2026/1`])

    fireEvent.click(buttons[0])
    const dialog = await screen.findByRole('dialog')
    fireEvent.change(within(dialog).getByLabelText(az['journal.reverse.reason']), { target: { value: 'səhv' } })
    await waitFor(() => expect(within(dialog).getByLabelText<HTMLInputElement>(az['journal.reverse.date']).value).toBe('2026-12-25'))
    fireEvent.submit(dialog.querySelector('form')!)
    await screen.findByText(az['expense.reverse.done'])
    expect(sent.map(({ path, body }) => [path, body])).toEqual([
      ['/api/payments/expenses/1/reverse', { date: '2026-12-25', reason: 'səhv' }],
    ])
    cleanup()

    serveTills({ expenses })
    open()
    fireEvent.change(await shop(), { target: { value: 'w-1' } })
    await waitFor(() => expect(document.querySelectorAll('tbody tr')).toHaveLength(4))
    expect(screen.queryByRole('button', { name: new RegExp(`^${az['journal.action.cancelRecord']}`) })).toBeNull()
  })
})
