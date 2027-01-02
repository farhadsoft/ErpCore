import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react'
import type { ReactNode } from 'react'
import { IntlProvider } from 'react-intl'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { json, refusal } from '../expenses/testing'
import az from '../locales/az.json'
import type { CustomerDebt } from './customerDebt'
import { CustomerDebtSum } from './CustomerDebtSum'
import { serveTills } from './testing'

vi.setConfig({ testTimeout: 15_000 })
const session = vi.hoisted(() => ({ permissions: [] as string[], limited: false }))
vi.mock('../auth/AuthProvider', () => ({
  useAuth: () => ({
    user: { userId: 'u-me', permissions: session.permissions, restrictLocations: session.limited, warehouseIds: ['w-1'] },
  }),
}))

beforeEach(() => {
  localStorage.clear()
  session.permissions = ['payments.read', 'payments.write']
  session.limited = false
})
afterEach(() => {
  cleanup()
  vi.unstubAllGlobals()
})

const Wrapper = ({ children }: { children: ReactNode }) => (
  <IntlProvider locale="az" messages={az} defaultLocale="en">
    {children}
  </IntlProvider>
)

const owes = (patch: Partial<CustomerDebt> = {}): CustomerDebt => ({
  customerId: 'c-1',
  customerName: 'Sahil Market',
  currency: 'AZN',
  total: '500.00',
  here: '300.00',
  retailBuyer: false,
  rows: [
    { kind: 'opening_debt', id: 'd-1', number: 'KB-12', date: '2026-11-20', remaining: '100.00' },
    { kind: 'invoice', id: 'i-7', number: 'INV/2026/000007', date: '2026-12-03', remaining: '200.00' },
  ],
  oldAdvance: null,
  ...patch,
})

function open(debt: () => CustomerDebt, answer?: () => Response, receipt?: () => object) {
  const server = serveTills({ customer: debt, answer, take: receipt, warehouses: [{ id: 'w-1', name: 'Gənclik', isActive: true }] })
  render(<CustomerDebtSum customerId="c-1" />, { wrapper: Wrapper })
  return server
}

const card = () => screen.findByRole('region', { name: az['debt.card.sum'] })
const take = () => screen.queryByRole('button', { name: az['debt.pay.title'] })
const plain = (element: Element) => element.textContent!.replace(/\s/g, ' ')

async function openWindow() {
  fireEvent.click(await screen.findByRole('button', { name: az['debt.pay.title'] }))
  const window_ = await screen.findByRole('dialog', { name: az['debt.pay.title'] })
  const amount = (await within(window_).findByLabelText(az['payment.amount'])) as HTMLInputElement
  return { window_, amount, submit: () => fireEvent.submit(window_.querySelector('form')!) }
}
const taken = (window_: HTMLElement) =>
  within(window_)
    .getAllByRole('row')
    .slice(1)
    .map((row) => plain(row.querySelectorAll('td')[2]))

describe('the whole-debt window without a figure (decision 174)', () => {
  it('asks only for the amount, and says why a figure will not do', async () => {
    const { sent } = open(() => owes())
    const { window_, amount, submit } = await openWindow()
    await waitFor(() => expect(amount.value).not.toBe(''))

    // This window takes today's date itself: it is never asked for.
    fireEvent.change(amount, { target: { value: '' } })
    submit()
    await within(window_).findByText(az['payment.incomplete.amount'])
    expect(document.activeElement).toBe(amount)

    fireEvent.change(amount, { target: { value: '0' } })
    submit()
    await within(window_).findByText(az['refusal.payments.amount_invalid'])
    expect(sent).toHaveLength(0)
  })
})

describe('what a customer owes, on the card', () => {
  it('asks for the till every time on a wide screen, whatever a phone remembered', async () => {
    localStorage.setItem('erpcore.till.u-me.', 'w-1')
    serveTills({
      customer: () => owes(),
      warehouses: [
        { id: 'w-1', name: 'Gənclik', isActive: true },
        { id: 'w-2', name: 'Nərimanov', isActive: true },
      ],
    })
    render(<CustomerDebtSum customerId="c-1" />, { wrapper: Wrapper })

    const { window_ } = await openWindow()

    const till = (await within(window_).findByLabelText(az['payment.till'])) as HTMLSelectElement
    expect(till.value).toBe('')
  })

  it('says one sum, what it covers, and offers to take money', async () => {
    open(() => owes())

    const block = await card()
    expect(plain(block)).toContain('500,00 ₼')
    expect(block.textContent).toContain(az['debt.card.covers'])
    expect(take()).not.toBeNull()
  })

  it('says that there is no debt, with nothing to press', async () => {
    open(() => owes({ total: '0.00', here: '0.00', rows: [] }))

    expect((await card()).textContent).toBe(az['debt.card.none'])
    expect(take()).toBeNull()
  })

  it('takes nothing here when none of it can be taken here', async () => {
    open(() => owes({ here: '0.00', rows: [] }))

    expect((await card()).textContent).toContain(az['debt.pay.elsewhere'])
    expect(take()).toBeNull()
  })

  it('shows the sum without the button to a member who only reads payments', async () => {
    session.permissions = ['payments.read']
    open(() => owes())

    await card()
    expect(take()).toBeNull()
  })

  it('shows no sum, and leaves the card around it standing, when the answer names none', async () => {
    const { reads } = serveTills({ customer: () => ({}) as CustomerDebt })
    render(
      <>
        <p>the rest of the card</p>
        <CustomerDebtSum customerId="c-1" />
      </>,
      { wrapper: Wrapper },
    )

    await waitFor(() => expect(reads).toContain('/api/payments/customers/c-1/debt'))
    await new Promise((resolve) => setTimeout(resolve, 50))
    expect(screen.getByText('the rest of the card')).toBeTruthy()
    expect(screen.queryByRole('region', { name: az['debt.card.sum'] })).toBeNull()
  })

  it('shows nothing of a shop’s retail buyer', async () => {
    const { reads } = open(() => owes({ retailBuyer: true, here: '0.00', rows: [] }))

    await waitFor(() => expect(reads).toContain('/api/payments/customers/c-1/debt'))
    await new Promise((resolve) => setTimeout(resolve, 50))
    expect(screen.queryByRole('region', { name: az['debt.card.sum'] })).toBeNull()
  })
})

describe('taking a customer’s debt', () => {
  it('offers all that can be taken here, and stops more with the reason and what to type', async () => {
    session.limited = true
    const { sent } = open(() => owes())
    const { window_, amount, submit } = await openWindow()

    await waitFor(() => expect(amount.value).toBe('300,00'))
    expect(plain(window_.querySelector('.dialog-summary')!)).toContain(`${az['debt.pay.elsewhere']}200,00 ₼`)
    expect(within(window_).queryByRole('option', { name: az['journal.method.bank'] })).toBeNull()
    expect(taken(window_)).toEqual(['100,00 ₼', '200,00 ₼'])

    fireEvent.change(amount, { target: { value: '400' } })

    const said = plain(await within(window_).findByRole('alert'))
    expect(said).toContain('300,00 ₼')
    expect(said).toContain('400,00 ₼')
    expect(said).toContain('200,00 ₼')
    submit()
    expect(sent).toHaveLength(0)
  })

  it('spreads a part oldest first, sends one payment and offers one receipt for all of it', async () => {
    const printed = vi.fn()
    vi.stubGlobal('print', printed)
    let paid = false
    const document_ = (paymentId: string, number: string, amount: string) => ({ paymentId, kind: 'invoice', documentId: paymentId, number, amount })
    const { sent, reads } = open(
      () => (paid ? owes({ total: '350.00', here: '150.00' }) : owes()),
      () => {
        paid = true
        const row = (id: string, number: string, amount: string) => ({ id, kind: 'invoice', documentId: id, number, amount })
        return json(
          { paymentDate: '2026-12-28', method: 'cash', amount: '150.00', currency: 'AZN', warehouseId: 'w-1', rows: [row('p-1', 'KB-12', '100.00'), row('p-2', 'INV/2026/000007', '50.00')] },
          201,
        )
      },
      () => ({
        customerName: 'Sahil Market',
        amount: '150.00',
        stillOwed: '350.00',
        documents: [document_('p-1', 'KB-12', '100.00'), document_('p-2', 'INV/2026/000007', '50.00')],
      }),
    )
    const { window_, amount, submit } = await openWindow()
    await waitFor(() => expect(amount.value).toBe('300,00'))

    fireEvent.change(amount, { target: { value: '150' } })
    await waitFor(() => expect(taken(window_)).toEqual(['100,00 ₼', '50,00 ₼']))
    expect(plain(window_.querySelector('.dialog-note.under')!)).toContain('350,00 ₼')
    submit()

    const receipt = await screen.findByRole('button', { name: az['print.receipt.action'] })
    expect(sent.map(({ path, body }) => [path, body])).toEqual([
      ['/api/payments/customers/c-1/payment', expect.objectContaining({ method: 'cash', amount: '150' })],
    ])
    expect(sent[0].key).toBeTruthy()
    expect(screen.queryByRole('dialog')).toBeNull()
    await waitFor(async () => expect(plain(await card())).toContain('350,00 ₼'))

    fireEvent.click(receipt)
    await waitFor(() => expect(printed).toHaveBeenCalledTimes(1))
    expect(reads).toContain('/api/payments/payments/p-1/take')
    const copy = plain(document.querySelector('.print-copy')!)
    expect(copy).toContain('150,00 ₼')
    expect(copy).toContain('INV/2026/000007')
  })

  it('offers the receipt when the money paid one document', async () => {
    open(
      () => owes(),
      () =>
        json(
          {
            paymentDate: '2026-12-28',
            method: 'cash',
            amount: '40.00',
            currency: 'AZN',
            warehouseId: 'w-1',
            rows: [{ id: 'p-1', kind: 'opening_debt', documentId: 'd-1', number: 'KB-12', amount: '40.00' }],
          },
          201,
        ),
    )
    const { amount, submit } = await openWindow()
    await waitFor(() => expect(amount.value).toBe('300,00'))
    fireEvent.change(amount, { target: { value: '40' } })
    submit()

    expect(await screen.findByRole('button', { name: az['print.receipt.action'] })).toBeTruthy()
  })

  it('reads the debt again when someone else took money meanwhile, and says how much is left', async () => {
    let left = '300.00'
    open(
      () => owes({ total: left, here: left }),
      () => {
        left = '50.00'
        return refusal('payments.exceeds_customer_debt', 409)
      },
    )
    const { window_, amount, submit } = await openWindow()
    await waitFor(() => expect(amount.value).toBe('300,00'))
    submit()

    const said = plain(await within(window_).findByRole('alert'))
    expect(said).toContain('50,00 ₼')
    expect(said).toContain('300,00 ₼')
  })

  it('takes no amount once someone else has taken the whole share, and says where the rest is paid', async () => {
    let left = '300.00'
    open(
      () => owes({ total: left === '0.00' ? '40.00' : left, here: left }),
      () => {
        left = '0.00'
        return refusal('payments.exceeds_customer_debt', 409)
      },
    )
    const { window_, amount, submit } = await openWindow()
    await waitFor(() => expect(amount.value).toBe('300,00'))
    submit()

    await waitFor(() => expect(plain(within(window_).getByRole('alert'))).toContain('40,00 ₼'))
    expect(within(window_).getAllByRole('alert')).toHaveLength(1)
    expect(within(window_).queryByRole('textbox')).toBeNull()
    expect((window_.querySelector('button[type="submit"]') as HTMLButtonElement).disabled).toBe(true)
  })
})

describe('the till of a taken debt', () => {
  const shops = [
    { id: 'w-1', name: 'Gənclik', isActive: true },
    { id: 'w-2', name: 'Nərimanov', isActive: true },
  ]
  const field = (window_: HTMLElement) => within(window_).findByLabelText(az['payment.till']) as Promise<HTMLSelectElement>
  function onPhone() {
    vi.stubGlobal('matchMedia', (query: string) => ({
      matches: query === 'screen and (max-width: 600px)',
      addEventListener: () => undefined,
      removeEventListener: () => undefined,
    }))
    serveTills({ customer: () => owes(), warehouses: shops })
    render(<CustomerDebtSum customerId="c-1" />, { wrapper: Wrapper })
  }

  it('starts empty on a phone that never chose one, and keeps the choice made there', async () => {
    onPhone()
    const { window_, amount } = await openWindow()
    await waitFor(() => expect(amount.value).toBe('300,00'))
    const till = await field(window_)
    expect(till.value).toBe('')

    fireEvent.change(till, { target: { value: 'w-2' } })

    expect(localStorage.getItem('erpcore.till.u-me.')).toBe('w-2')
    expect(window_.textContent).not.toContain(az['dayTotal.lastTill'])
  })

  it('starts with the till last chosen on the phone, says so, and names the sum on the button', async () => {
    localStorage.setItem('erpcore.till.u-me.', 'w-2')
    onPhone()
    const { window_, amount } = await openWindow()
    await waitFor(() => expect(amount.value).toBe('300,00'))

    await waitFor(async () => expect((await field(window_)).value).toBe('w-2'))
    expect(window_.textContent).toContain(az['dayTotal.lastTill'])
    expect(plain(within(window_).getByRole('button', { name: new RegExp(`^${az['debt.pay.title']}`) }))).toContain('300,00 ₼')
  })
})

describe('what is left of the advance from the old program (decision 227)', () => {
  it('stands under the debt and is not taken off it', async () => {
    open(() => owes({ oldAdvance: '80.00' }))
    const text = plain(await card())
    expect(text).toContain('500,00')
    expect(text).toContain(`${az['debt.card.oldAdvance']}: 80,00 ₼ (${az['debt.card.oldAdvance.note']})`)
  })

  it('is said to a customer who owes nothing', async () => {
    open(() => owes({ total: '0.00', here: '0.00', rows: [], oldAdvance: '80.00' }))
    const text = plain(await card())
    expect(text).toContain(az['debt.card.none'])
    expect(text).toContain('80,00 ₼')
    expect(text).not.toContain(az['debt.card.oldAdvance.note'])
  })

  it.each([null, '0.00'])('is not said when the answer is %s', async (oldAdvance) => {
    open(() => owes({ oldAdvance }))
    expect(plain(await card())).not.toContain(az['debt.card.oldAdvance'])
  })
})
