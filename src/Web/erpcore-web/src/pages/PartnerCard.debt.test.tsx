import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react'
import { IntlProvider } from 'react-intl'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { InWindows } from '../documents/testingWindows'
import az from '../locales/az.json'
import { EntityPage } from './EntityPage'

// ERPCO-942: the card of a customer who owes, on a phone, opens on the debt and the money button, not on the form.
vi.mock('../auth/AuthProvider', () => ({
  useAuth: () => ({
    user: { userId: 'u-1', email: 'a@example.com', tenantId: 't-a', permissions: ['parties.read', 'parties.write', 'payments.read', 'payments.write'] },
  }),
}))

const definition = {
  name: 'customer',
  label: { en: 'Customer' },
  fields: [
    { name: 'name', type: 'string', label: { en: 'Name', az: 'Ad' } },
    { name: 'phone', type: 'string', label: { en: 'Phone', az: 'Telefon' } },
  ],
}
const party = { isCustomer: true, isSupplier: false, addresses: [], contacts: [] }
const owing = {
  customerId: 'p-1',
  customerName: 'Sahil Market',
  currency: 'AZN',
  total: '354.00',
  here: '354.00',
  retailBuyer: false,
  rows: [{ kind: 'invoice', id: 'i-3', number: 'FV/2026/0003', date: '2026-11-06', remaining: '354.00' }],
}
const nothing = { ...owing, total: '0.00', here: '0.00', rows: [] }

const json = (body: unknown) => new Response(JSON.stringify(body), { status: 200, headers: { 'Content-Type': 'application/json' } })
const asked: string[] = []

function show({ phone = true, debt = owing, number = '+994 50 123-45-67' } = {}) {
  asked.length = 0
  vi.stubGlobal('matchMedia', (query: string) => ({
    matches: phone && query === 'screen and (max-width: 600px)',
    addEventListener: () => undefined,
    removeEventListener: () => undefined,
  }))
  vi.stubGlobal(
    'fetch',
    vi.fn(async (input: RequestInfo | URL) => {
      const path = new URL(String(input), 'http://localhost').pathname
      asked.push(path)
      if (path.endsWith('/company/calendar')) return json({ timeZone: 'Asia/Baku', today: '2026-12-30' })
      if (path === '/api/metadata/entities/customer') return json(definition)
      if (path === '/api/metadata/records/customer/p-1') return json({ id: 'p-1', version: 1, data: { name: 'Sahil Market', phone: number } })
      if (path === '/api/parties/p-1') return json(party)
      if (path === '/api/parties/groups') return json([])
      if (path === '/api/payments/customers/p-1/debt') return json(debt)
      if (path === '/api/payments/opening-debts') return json({ rows: [] })
      return json({ items: [], nextCursor: null })
    }),
  )
  render(
    <IntlProvider locale="az" messages={az} defaultLocale="en">
      <InWindows first={{ type: 'customer', id: 'p-1' }}>
        <EntityPage entity="customer" />
      </InWindows>
    </IntlProvider>,
  )
}

const name = () => screen.queryByRole('textbox', { name: 'Ad' })
const call = () => screen.queryByRole('link', { name: az['partner.call'] })
const take = () => screen.queryAllByRole('button', { name: az['debt.pay.title'] })
const fold = (key: 'partner.details' | 'partner.lists') => screen.queryByRole('button', { name: az[key] })
const debtBlock = () => screen.findByRole('region', { name: az['debt.card.sum'] })
const plain = (element: Element) => element.textContent!.replace(/\s/g, ' ')

beforeEach(() => localStorage.clear())
afterEach(() => {
  cleanup()
  vi.unstubAllGlobals()
})

describe('the card of a customer who owes, on a phone', () => {
  it('opens on the debt and its documents, with the call and the money at hand', async () => {
    show()

    const block = await debtBlock()
    await waitFor(() => expect(fold('partner.details')).not.toBeNull())
    expect(plain(block)).toContain('354,00 ₼')
    expect(plain(within(block).getByRole('listitem'))).toBe('FV/2026/000306.11.2026354,00 ₼')
    expect(call()?.getAttribute('href')).toBe('tel:+994501234567')
    expect(name()).toBeNull()
    expect(fold('partner.details')!.getAttribute('aria-expanded')).toBe('false')
    expect(fold('partner.lists')!.getAttribute('aria-expanded')).toBe('false')
    expect(take()).toHaveLength(1)
    expect(take()[0].closest('.customer-debt-bar')).not.toBeNull()
  })

  it('calls the first of two numbers typed into the one field', async () => {
    show({ number: '050 111 11 11, 055 222 22 22' })
    await waitFor(() => expect(call()).not.toBeNull())

    expect(call()!.getAttribute('href')).toBe('tel:0501111111')
    expect(screen.getByText('050 111 11 11, 055 222 22 22')).toBeTruthy()
  })

  it('opens the fields on demand and keeps what was typed in them when they are folded again', async () => {
    show()
    await waitFor(() => expect(fold('partner.details')).not.toBeNull())

    fireEvent.click(fold('partner.details')!)
    fireEvent.change(name()!, { target: { value: 'Sahil Market 2' } })

    // The save button has the foot of the screen now; the money button goes back beside the sum.
    expect(document.querySelector('.customer-debt-bar')).toBeNull()
    expect(take()).toHaveLength(1)
    fireEvent.click(fold('partner.details')!)
    expect(name()).toBeNull()
    fireEvent.click(fold('partner.details')!)
    expect((name() as HTMLInputElement).value).toBe('Sahil Market 2')
  })

  it('has no call without a number', async () => {
    show({ number: '' })

    await waitFor(() => expect(fold('partner.details')).not.toBeNull())
    expect(call()).toBeNull()
  })

  it.each([
    ['who owes nothing', { debt: nothing }],
    ['on the office screen', { phone: false }],
  ])('leaves the card as it was for a customer %s', async (_, how) => {
    show(how)

    await debtBlock()
    await waitFor(() => expect(name()).not.toBeNull())
    expect(fold('partner.details')).toBeNull()
    expect(fold('partner.lists')).toBeNull()
    expect(call()).toBeNull()
    expect(document.querySelector('.customer-debt-bar')).toBeNull()
  })
})
