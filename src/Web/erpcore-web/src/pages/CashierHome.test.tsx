import { readFileSync } from 'node:fs'
import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { DocumentsContext } from '../components/documentWindows'
import { json } from '../expenses/testing'
import { LocaleProvider } from '../i18n/LocaleProvider'
import az from '../locales/az.json'
import en from '../locales/en.json'
import type { Pinned } from '../documents/ReferenceSelect'
import { serveTills } from '../tills/testing'
import { HomePage } from './HomePage'

/* The cashier's first screen (GH #1640): a member with `sales.write` and no `reporting.sales`. */

vi.setConfig({ testTimeout: 15_000 })

const CASHIER = [
  'metadata.definitions.read',
  'parties.read',
  'parties.add_customer',
  'catalog.read',
  'inventory.read',
  'sales.read',
  'sales.write',
  'sales.post',
  'payments.read',
  'payments.write',
  'payments.refund',
]

const session = vi.hoisted(() => ({ permissions: [] as string[], warehouses: [] as string[] | null }))
vi.mock('../auth/AuthProvider', () => ({
  useAuth: () => ({
    user: {
      userId: 'u-1',
      email: 'kassir@example.com',
      tenantId: 't-a',
      permissions: session.permissions,
      restrictLocations: session.warehouses !== null,
      warehouseIds: session.warehouses ?? [],
    },
  }),
}))

const offered = vi.hoisted(() => ({ hidden: [] as string[] }))
vi.mock('../documents/ReferenceSelect', () => ({
  ReferenceSelect: ({
    ariaLabel,
    arrange,
    onChange,
  }: {
    ariaLabel: string
    arrange?: Pinned
    onChange: (id: string, label: string) => void
  }) => {
    offered.hidden = [...(arrange?.hidden ?? [])]
    return <input aria-label={ariaLabel} onChange={() => onChange('c-1', 'Sahil Market')} />
  },
}))
vi.mock('../documents/useRetailBuyers', () => ({
  useRetailBuyers: () => ({ buyers: [{ id: 'c-walk-in' }], reload: async () => [], read: true }),
}))

const messages = { ...en, ...az }
const say = (key: keyof typeof az) => az[key]

const debt = {
  customerId: 'c-1',
  customerName: 'Sahil Market',
  currency: 'AZN',
  total: '200.00',
  here: '200.00',
  retailBuyer: false,
  rows: [{ kind: 'invoice', id: 'i-7', number: 'INV/2026/000007', date: '2026-12-03', remaining: '200.00' }],
}

function renderHome() {
  const onOpen = vi.fn()
  const openDocument = vi.fn()
  render(
    <LocaleProvider initialLocale="az" initialMessages={messages}>
      <DocumentsContext.Provider value={{ open: openDocument, holdsBack: () => false, gone: () => {} }}>
        <HomePage userId="u-1" tenantId="t-a" onOpen={onOpen} />
      </DocumentsContext.Provider>
    </LocaleProvider>,
  )
  return { onOpen, openDocument }
}

const actions = () => screen.getAllByRole('button').filter((button) => button.classList.contains('home-cashier-action'))
const sell = () => screen.getByRole('button', { name: new RegExp(`^${say('home.cashier.sell')}\\s?${say('home.cashier.sell.note')}$`) })

describe('the cashier’s first screen (GH #1640)', () => {
  beforeEach(() => {
    session.permissions = CASHIER
    session.warehouses = ['w-1']
    serveTills({
      customer: () => debt,
      answer: () =>
        json(
          {
            paymentDate: '2026-12-28',
            method: 'cash',
            amount: '200.00',
            currency: 'AZN',
            warehouseId: 'w-1',
            rows: [
              { id: 'p-1', kind: 'invoice', documentId: 'i-7', number: 'PAY-1', amount: '100.00' },
              { id: 'p-2', kind: 'invoice', documentId: 'i-8', number: 'PAY-2', amount: '100.00' },
            ],
          },
          201,
        ),
    })
  })
  afterEach(() => {
    cleanup()
    localStorage.clear()
    vi.unstubAllGlobals()
  })

  // A button that leads to a window the member may not use is not shown (GH #1636).
  it.each([
    ['sales.read', 'home.cashier.sell'],
    ['payments.read', 'debt.pay.title'],
    ['parties.read', 'debt.pay.title'],
  ] as const)('without %s has no button "%s"', (right, button) => {
    session.permissions = CASHIER.filter((held) => held !== right)
    renderHome()

    expect(actions().map((action) => action.textContent).join()).not.toContain(say(button))
  })

  it('has three large buttons, the focus on Sell, and no section cards or most-used list', () => {
    renderHome()

    expect(actions().map((button) => button.textContent)).toEqual([
      `${say('home.cashier.sell')}${say('home.cashier.sell.note')}`,
      `${say('debt.pay.title')}${say('home.cashier.pay.note')}`,
      `${say('dayTotal.tab')}${say('home.cashier.day.note')}`,
    ])
    expect(document.activeElement).toBe(sell())
    expect(screen.queryByRole('article')).toBeNull()
    expect(screen.queryByRole('complementary')).toBeNull()
  })

  it('names the shop of a cashier who works in one', async () => {
    renderHome()

    expect(await screen.findByText('Gənclik')).toBeTruthy()
  })

  it.each([
    ['limited to two shops', ['w-1', 'w-2']],
    ['not limited, in a company of two warehouses', null],
  ])('names no shop when the member is %s', async (_, warehouses) => {
    session.warehouses = warehouses
    renderHome()

    await waitFor(() => expect(vi.mocked(fetch)).toHaveBeenCalled())
    await new Promise((resolve) => setTimeout(resolve))
    expect(screen.queryByText('Gənclik')).toBeNull()
    expect(screen.queryByText('Nərimanov')).toBeNull()
  })

  it('starts a new sale from Sell', () => {
    const { openDocument } = renderHome()

    fireEvent.click(sell())

    expect(openDocument).toHaveBeenCalledWith({ type: 'invoice', id: null })
  })

  it('opens the day total', () => {
    const { onOpen } = renderHome()

    fireEvent.click(screen.getByRole('button', { name: new RegExp(`^${say('dayTotal.tab')}${say('home.cashier.day.note')}`) }))

    expect(onOpen).toHaveBeenCalledWith('sales', 'sales.dayTotal')
  })

  it('asks for the customer, never a walk-in buyer, then takes their payment and says so', async () => {
    renderHome()

    fireEvent.click(screen.getByRole('button', { name: new RegExp(`^${say('debt.pay.title')}`) }))
    const choice = await screen.findByRole('dialog', { name: say('debt.pay.title') })
    const customer = within(choice).getByLabelText(say('form.field.customer'))
    expect(document.activeElement).toBe(customer)
    expect(offered.hidden).toEqual(['c-walk-in'])
    // The window holds one field, so the list of names must pass its edge. jsdom lays nothing out: the rule is read from the sheet.
    expect(choice.closest('.modal')?.classList.contains('take-payment')).toBe(true)
    const sheet = readFileSync(`${process.cwd()}/src/styles/dialog.css`, 'utf8')
    // Both the frame and its body clip, so both are named.
    const rule = sheet.split('\n.modal.modal-frame.take-payment,\n.modal.take-payment .dialog-body {')[1]?.split('\n}')[0]
    expect(rule).toContain('overflow: visible')
    fireEvent.change(customer, { target: { value: 'sah' } })

    const amount = await screen.findByLabelText(say('payment.amount'))
    expect((amount as HTMLInputElement).value).toBe('200,00')
    expect(screen.getByRole('dialog').textContent).toContain('Sahil Market')
    fireEvent.submit(amount.closest('form')!)

    // Two documents were paid, so there is no one receipt: the banner says where they are.
    expect(await screen.findByText(say('payment.saved'), { exact: false })).toBeTruthy()
    expect(screen.queryByRole('dialog')).toBeNull()
  })

  it('gives the keyboard back to Take payment when its window is closed', async () => {
    renderHome()
    const pay = screen.getByRole('button', { name: new RegExp(`^${say('debt.pay.title')}`) })

    fireEvent.click(pay)
    const choice = await screen.findByRole('dialog', { name: say('debt.pay.title') })
    fireEvent.keyDown(within(choice).getByLabelText(say('form.field.customer')), { key: 'Escape' })

    await waitFor(() => expect(document.activeElement).toBe(pay))
  })

  it('after a payment puts the cursor on the notice’s close, then back on Take payment (ERPCO-882)', async () => {
    renderHome()
    const pay = screen.getByRole('button', { name: new RegExp(`^${say('debt.pay.title')}`) })

    fireEvent.click(pay)
    const choice = await screen.findByRole('dialog', { name: say('debt.pay.title') })
    fireEvent.change(within(choice).getByLabelText(say('form.field.customer')), { target: { value: 'sah' } })
    fireEvent.submit((await screen.findByLabelText(say('payment.amount'))).closest('form')!)

    await screen.findByText(say('payment.saved'), { exact: false })
    const close = screen.getByRole('button', { name: say('print.receipt.close') })
    await waitFor(() => expect(document.activeElement).toBe(close))

    fireEvent.click(close)

    await waitFor(() => expect(document.activeElement).toBe(pay))
  })

  it('shows only the buttons the member has the right for', () => {
    session.permissions = CASHIER.filter((permission) => !permission.startsWith('payments.'))
    renderHome()

    expect(actions().map((button) => button.textContent)).toEqual([`${say('home.cashier.sell')}${say('home.cashier.sell.note')}`])
  })

  it('lists the member’s menu under the buttons, a repeated name once', () => {
    const { onOpen } = renderHome()

    const links = screen.getAllByRole('button').filter((button) => button.classList.contains('home-link'))
    const names = links.map((link) => link.textContent)
    expect(names).toContain(say('nav.item.salesDocuments'))
    expect(names.filter((name) => name === say('nav.item.products'))).toHaveLength(1)
    expect(new Set(names).size).toBe(names.length)
    // The day total is one of the large buttons, so it is not listed again.
    expect(names).not.toContain(say('dayTotal.tab'))

    fireEvent.click(screen.getByRole('button', { name: say('nav.item.salesDocuments') }))
    expect(onOpen).toHaveBeenCalledWith('sales', 'sales.documents')
  })

  it('leaves the owner’s Home as it was', () => {
    session.permissions = ['*']
    session.warehouses = null
    renderHome()

    expect(actions()).toEqual([])
    expect(screen.getAllByRole('article').length).toBeGreaterThan(0)
  })
})
