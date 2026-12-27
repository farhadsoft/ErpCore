import { cleanup, fireEvent, screen, waitFor } from '@testing-library/react'
import { IntlProvider } from 'react-intl'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { WindowContext } from '../components/windowContext'
import az from '../locales/az.json'
import { resetUnsavedChanges } from '../unsaved'
import { InvoiceForm } from './InvoiceForm'
import { json, preview, stored, stubApi, wrap } from './testing'

/* Money taken on an order, on the invoice made from it (plan H, H3b): what a draft will use, and what a posted one used. */

const auth = vi.hoisted(() => ({ permissions: [] as string[] }))
vi.mock('../auth/AuthProvider', () => ({ useAuth: () => ({ user: { userId: 'u-1', permissions: auth.permissions } }) }))
vi.mock('./ReferenceSelect', async () => await import('./testingSelect'))
vi.mock('../metadata/useRecordNames', () => ({
  useRecordNames: () => ({}),
  useRecordSummaries: () => ({}),
}))

beforeEach(() => {
  resetUnsavedChanges()
  auth.permissions = ['sales.write', 'sales.post', 'payments.read']
})
afterEach(() => {
  cleanup()
  vi.unstubAllGlobals()
})

const INVOICE = '/api/sales/invoices/i-1'
const ADVANCES = '/api/payments/orders/o-1/advances'

const draft = (patch: object = {}) => ({ ...stored(), orderId: 'o-1', ...patch })
const posted = () => draft({ status: 'posted', number: 'SQ-000041' })
const application = (patch: object) => ({ invoiceId: 'i-1', reversesId: null, reversedById: null, createdAt: '2026-12-21T09:00:00+00:00', ...patch })
const uses = (applications: object[]) => ({ currency: 'AZN', held: '0.00', canTake: '0.00', rows: [], applications })

const form = (visit = 0) => (
  <WindowContext.Provider value={{ key: 'k', shown: true, visit }}>
    <InvoiceForm id="i-1" onClose={() => {}} />
  </WindowContext.Provider>
)

const totals = () => document.querySelector('.document-totals')!.textContent!.replace(/\s/g, '')
const words = (key: keyof typeof az) => az[key].replace(/\s/g, '')

describe('money of the order on its invoice', () => {
  it('shows on a draft what will be used and what is left to pay, and reads both again on return', async () => {
    let figures = { advanceToApply: '10.00', toPay: '13.60' }
    stubApi({ [`GET ${INVOICE}`]: () => json(200, draft(figures)) })
    const view = wrap(form())
    await waitFor(() => expect(totals()).toContain(words('order.money.fromHeld')))
    expect(totals()).toMatch(/[-−]\D*10,00/)
    expect(totals()).toContain(words('order.money.toPay'))
    expect(totals()).toContain('13,60')

    figures = { advanceToApply: '0.00', toPay: '23.60' }
    view.rerender(
      <IntlProvider locale="az" messages={az} defaultLocale="en">
        {form(1)}
      </IntlProvider>,
    )
    await waitFor(() => expect(totals()).not.toContain(words('order.money.fromHeld')))
    expect(totals()).not.toContain(words('order.money.toPay'))
  })

  it.each([
    ['the order holds nothing', { advanceToApply: '0.00', toPay: '23.60' }],
    ['the server leaves the figures out', {}],
  ])('adds no line to a draft when %s', async (_, figures) => {
    stubApi({ [`GET ${INVOICE}`]: () => json(200, draft(figures)) })
    wrap(form())
    await waitFor(() => expect(totals()).toContain('23,60'))
    expect(totals()).not.toContain(words('order.money.fromHeld'))
    expect(totals()).not.toContain(words('order.money.toPay'))
  })

  it('shows on a posted invoice what it used of the money, less what was taken back', async () => {
    stubApi({
      [`GET ${INVOICE}`]: () => json(200, posted()),
      [`GET ${ADVANCES}`]: () =>
        json(200, uses([application({ id: 'a', amount: '15.00' }), application({ id: 'b', amount: '-5.00' }), application({ id: 'c', invoiceId: 'i-2', amount: '9.00' })])),
    })
    wrap(form())
    await waitFor(() => expect(totals()).toContain(words('order.money.fromHeld')))
    expect(totals()).toContain('10,00')
    expect(totals()).not.toContain(words('order.money.toPay'))
  })

  it('reads what a posted invoice is owed again when its window is shown again', async () => {
    let receivable = { currency: 'AZN', outstanding: '0.00', paid: '23.60', credited: '0.00' }
    stubApi({
      [`GET ${INVOICE}`]: () => json(200, posted()),
      [`GET ${ADVANCES}`]: () => json(200, uses([])),
      'GET /api/payments/receivables/i-1': () => json(200, receivable),
    })
    const view = wrap(form())
    await waitFor(() => expect(totals()).toContain(words('payment.state.paid')))

    // Taken back in the order's window: the invoice is owed again.
    receivable = { ...receivable, outstanding: '23.60', paid: '0.00' }
    view.rerender(
      <IntlProvider locale="az" messages={az} defaultLocale="en">
        {form(1)}
      </IntlProvider>,
    )
    await waitFor(() => expect(totals()).toContain(words('payment.state.unpaid')))
    expect(totals()).not.toContain(words('payment.state.paid'))
  })

  it('hides the draft lines while there are unsaved changes', async () => {
    stubApi({
      [`GET ${INVOICE}`]: () => json(200, draft({ advanceToApply: '10.00', toPay: '13.60' })),
      'POST /api/sales/invoices/preview': () => json(200, preview),
    })
    wrap(form())
    await waitFor(() => expect(totals()).toContain(words('order.money.toPay')))
    fireEvent.change(screen.getByRole('textbox', { name: `${az['form.line.quantity']} 1` }), { target: { value: '3' } })
    // The new totals are on screen: the lines are not merely waiting for them.
    await waitFor(() => expect(totals()).toContain('133,33'))
    expect(totals()).not.toContain(words('order.money.fromHeld'))
    expect(totals()).not.toContain(words('order.money.toPay'))
  })

  it('says nothing about a use that was taken back whole', async () => {
    const server = stubApi({
      [`GET ${INVOICE}`]: () => json(200, posted()),
      [`GET ${ADVANCES}`]: () => json(200, uses([application({ id: 'a', amount: '15.00' }), application({ id: 'b', amount: '-15.00' })])),
    })
    wrap(form())
    await waitFor(() => expect(server.sent('GET', ADVANCES)).toHaveLength(1))
    await waitFor(() => expect(totals()).toContain('23,60'))
    expect(totals()).not.toContain(words('order.money.fromHeld'))
  })

  it('asks nothing about the order’s money without payments.read', async () => {
    auth.permissions = ['sales.write', 'sales.post']
    const server = stubApi({ [`GET ${INVOICE}`]: () => json(200, posted()) })
    wrap(form())
    await waitFor(() => expect(totals()).toContain('23,60'))
    expect(server.sent('GET', ADVANCES)).toHaveLength(0)
    expect(totals()).not.toContain(words('order.money.fromHeld'))
  })
})
