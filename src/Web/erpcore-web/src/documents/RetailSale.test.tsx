import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react'
import { IntlProvider } from 'react-intl'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import az from '../locales/az.json'
import { hasUnsavedChanges, resetUnsavedChanges } from '../unsaved'
import { InvoiceForm } from './InvoiceForm'
import { json, posted, stored } from './testing'

/* Selling at the counter to a shop's retail buyer (ERPCO-512): the buyer follows the shop, the money is taken as the invoice is posted. */

const signedIn = vi.hoisted(() => ({ permissions: [] as string[] }))
vi.mock('../auth/AuthProvider', () => ({ useAuth: () => ({ user: { userId: 'u-1', tenantId: 't-a', permissions: signedIn.permissions } }) }))
vi.mock('./ReferenceSelect', async () => await import('./testingSelect'))

const NIZAMI = 'Pərakəndə alıcı, Nizami'
const GENCLIK = 'Pərakəndə alıcı, Gənclik'
const buyers = [
  { id: 'r-1', name: NIZAMI, warehouseId: 'w-1', offered: true },
  { id: 'r-2', name: GENCLIK, warehouseId: 'w-2', offered: true },
]
const shops = [
  { id: 'w-1', name: 'Nizami' },
  { id: 'w-2', name: 'Gənclik' },
  { id: 'w-3', name: 'Depo' },
]
const today = () => new Date().toISOString().slice(0, 10)

/** A stored draft of the Nizami shop's buyer. */
const retail = (patch: Parameters<typeof stored>[0] = {}) => stored({ customerId: 'r-1', buyerName: NIZAMI, warehouseId: 'w-1', ...patch })

type Call = { method: string; path: string; init?: RequestInit }

function stubApi(answers: Record<string, () => Response | Promise<Response>>, warehouses = shops) {
  const calls: Call[] = []
  const fetch = vi.fn(async (input: RequestInfo | URL, init?: RequestInit) => {
    if (String(input).endsWith('/company/calendar')) return json(200, { timeZone: 'Asia/Baku', today: today() })
    const url = new URL(String(input), 'http://localhost')
    const method = init?.method ?? 'GET'
    calls.push({ method, path: url.pathname, init })
    const answer = answers[`${method} ${url.pathname}`]
    if (answer) return answer()
    if (url.pathname === '/api/inventory/warehouses') return json(200, warehouses)
    if (url.pathname === '/api/parties/retail-buyers') return json(200, buyers)
    return json(404, { title: 'Not found' })
  })
  vi.stubGlobal('fetch', fetch)
  const posts = () => calls.filter((call) => call.path.endsWith('/post'))
  return { calls, posts }
}

const open = (id: string | null) =>
  render(
    <IntlProvider locale="az" messages={az} defaultLocale="en">
      <InvoiceForm id={id} onClose={() => undefined} />
    </IntlProvider>,
  )

const customer = () => screen.getByRole('button', { name: az['form.field.customer'] })
const bodyOf = (call: Call) => JSON.parse(String(call.init?.body)) as Record<string, unknown>
const keyOf = (call: Call) => new Headers(call.init?.headers).get('Idempotency-Key')

async function chooseWarehouse(name: string) {
  fireEvent.click(screen.getByRole('button', { name: 'Anbar: siyahıdan seç' }))
  const dialog = await screen.findByRole('dialog', { name: 'Anbar: seçim' })
  fireEvent.doubleClick(await within(dialog).findByRole('row', { name: new RegExp(name) }))
}

/** Opens the stored draft `i-1` and presses "Təsdiqlə" once the shop's buyers are read. */
async function pressPost() {
  open('i-1')
  const post = await screen.findByRole('button', { name: az['journal.action.post'] })
  await waitFor(() => expect(document.querySelector('.retail-wide')).not.toBeNull())
  fireEvent.click(post)
}

async function paymentWindow() {
  const window_ = await screen.findByRole('dialog', { name: az['payment.title'] })
  const take = within(window_).getByRole<HTMLButtonElement>('button', { name: new RegExp(az['retail.pay.post']) })
  await waitFor(() => expect(within(window_).getByLabelText<HTMLInputElement>(az['payment.date']).value).toBe(today()))
  const amount = within(window_).getByRole<HTMLInputElement>('textbox', { name: az['payment.amount'] })
  return { window_, take, amount }
}

beforeEach(() => {
  resetUnsavedChanges()
  signedIn.permissions = ['sales.write', 'sales.post', 'parties.read', 'payments.read', 'payments.write']
})
afterEach(() => {
  cleanup()
  localStorage.clear()
  vi.unstubAllGlobals()
})

describe('the buyer of a new invoice', () => {
  it('follows the shop, empties for a warehouse that is no shop, and says when it changed', async () => {
    stubApi({})
    open(null)
    await screen.findByText(az['retail.pickWarehouse'])

    await chooseWarehouse('Nizami')
    await waitFor(() => expect(customer().textContent).toBe(NIZAMI))
    expect(screen.queryByText(az['retail.swapped'])).toBeNull()

    await chooseWarehouse('Gənclik')
    await waitFor(() => expect(customer().textContent).toBe(GENCLIK))
    expect(screen.getByText(az['retail.swapped'])).toBeTruthy()

    await chooseWarehouse('Depo')
    await waitFor(() => expect(customer().textContent).toBe('…'))
  })

  it('keeps a customer chosen by hand when the shop changes', async () => {
    stubApi({})
    open(null)
    await screen.findByText(az['retail.pickWarehouse'])
    fireEvent.click(customer())

    await chooseWarehouse('Nizami')
    expect(customer().textContent).toBe('Demo Müştəri MMC')
  })

  it('starts with the only warehouse and its buyer, without counting as a change', async () => {
    stubApi({}, [shops[0]])
    open(null)

    await waitFor(() => expect(customer().textContent).toBe(NIZAMI))
    expect(hasUnsavedChanges()).toBe(false)
  })
})

describe('posting a retail invoice', () => {
  it('takes the money in the same request; plain Enter does nothing, Ctrl+Enter posts', async () => {
    const api = stubApi({
      'GET /api/sales/invoices/i-1': () => json(200, retail()),
      'POST /api/sales/invoices/i-1/post': () => json(200, {}),
    })
    await pressPost()
    const { window_, amount } = await paymentWindow()
    expect(amount.value).toBe('23,60')

    fireEvent.keyDown(amount, { key: 'Enter' })
    expect(api.posts()).toHaveLength(0)

    fireEvent.keyDown(amount, { key: 'Enter', ctrlKey: true })
    await waitFor(() => expect(api.posts()).toHaveLength(1))
    expect(bodyOf(api.posts()[0])).toEqual({ version: 3, payment: { method: 'cash', amount: '23.60', date: today() } })
    expect(window_).toBeTruthy()
  })

  it('takes only the whole amount, and says what was typed and what is to pay', async () => {
    stubApi({ 'GET /api/sales/invoices/i-1': () => json(200, retail()) })
    await pressPost()
    const { window_, take, amount } = await paymentWindow()

    fireEvent.change(amount, { target: { value: '20' } })

    expect(take.disabled).toBe(true)
    expect(within(window_).getByRole('alert').textContent).toMatch(/^20,00\s₼ ödənilməli 23,60.* məbləğindən azdır\./)

    fireEvent.change(amount, { target: { value: '30' } })

    expect(take.disabled).toBe(true)
    expect(within(window_).getByRole('alert').textContent).toMatch(/^30,00\s₼ ödənilməli 23,60.* məbləğindən çoxdur\. Düz 23,60.* alın\.$/)
  })

  it('asks a named customer’s ordinary question', async () => {
    stubApi({ 'GET /api/sales/invoices/i-1': () => json(200, stored()) })
    await pressPost()

    expect(screen.getByRole('alertdialog')).toBeTruthy()
    expect(screen.queryByRole('dialog', { name: az['payment.title'] })).toBeNull()
  })

  it('takes what the server says is to pay on an invoice made from an order', async () => {
    const api = stubApi({
      'GET /api/sales/invoices/i-1': () => json(200, retail({ orderId: 'o-1', advanceToApply: '20.00', toPay: '3.60' })),
      'POST /api/sales/invoices/i-1/post': () => json(200, {}),
    })
    await pressPost()
    const { take, amount } = await paymentWindow()
    expect(amount.value).toBe('3,60')

    fireEvent.click(take)
    await waitFor(() => expect(api.posts()).toHaveLength(1))
    expect(bodyOf(api.posts()[0]).payment).toMatchObject({ amount: '3.60' })
  })

  it('keeps the window and shows the new figure when the amount to pay changed', async () => {
    stubApi({
      'GET /api/sales/invoices/i-1': () => json(200, retail()),
      'POST /api/sales/invoices/i-1/post': () => json(409, { title: 'Refused.', code: 'sales.retail_payment_must_equal_total', toPay: '30.00' }),
    })
    await pressPost()
    const { take, amount } = await paymentWindow()

    fireEvent.click(take)

    await waitFor(() => expect(amount.value).toBe('30,00'))
    expect(document.body.textContent).not.toContain('Refused.')
  })

  it('stays open while the money is on its way, so a refusal is said in it', async () => {
    let answer: (response: Response) => void = () => undefined
    const api = stubApi({
      'GET /api/sales/invoices/i-1': () => json(200, retail()),
      'POST /api/sales/invoices/i-1/post': () => new Promise<Response>((resolve) => (answer = resolve)) as unknown as Response,
    })
    await pressPost()
    const { window_, take } = await paymentWindow()
    const cancel = within(window_).getByRole<HTMLButtonElement>('button', { name: new RegExp(az['journal.confirm.cancel']) })

    fireEvent.click(take)
    await waitFor(() => expect(api.posts()).toHaveLength(1))
    fireEvent.keyDown(take, { key: 'Escape' })
    fireEvent.click(within(window_).getByRole('button', { name: az['dialog.close'] }))

    expect(cancel.disabled).toBe(true)
    expect(screen.queryByRole('dialog', { name: az['payment.title'] })).not.toBeNull()

    answer(json(400, { title: 'Refused.', code: 'identity.period_closed' }))
    await waitFor(() => expect(within(window_).getByRole('alert').textContent).toContain(az['refusal.identity.period_closed']))

    fireEvent.keyDown(take, { key: 'Escape' })
    await waitFor(() => expect(screen.queryByRole('dialog', { name: az['payment.title'] })).toBeNull())
  })

  it('takes a new request key for the next try after a refusal', async () => {
    const api = stubApi({
      'GET /api/sales/invoices/i-1': () => json(200, retail()),
      'POST /api/sales/invoices/i-1/post': () => json(409, { title: 'Refused.', code: 'identity.period_closed' }),
    })
    await pressPost()
    const { take } = await paymentWindow()

    fireEvent.click(take)
    await waitFor(() => expect(api.posts()).toHaveLength(1))
    await waitFor(() => expect(take.disabled).toBe(false))
    fireEvent.click(take)
    await waitFor(() => expect(api.posts()).toHaveLength(2))

    expect(keyOf(api.posts()[1])).not.toBe(keyOf(api.posts()[0]))
  })

  it('sends another choice as another request after a lost answer, and reloads an invoice already posted', async () => {
    let answers = 0
    let reads = 0
    const api = stubApi({
      'GET /api/sales/invoices/i-1': () => {
        reads += 1
        return json(200, retail())
      },
      'POST /api/sales/invoices/i-1/post': () => {
        answers += 1
        if (answers < 3) throw new TypeError('Failed to fetch')
        return json(409, { title: 'Refused.', code: 'sales.payment_not_allowed_on_posted' })
      },
    })
    await pressPost()
    const { window_, take } = await paymentWindow()
    const again = async (count: number) => {
      await waitFor(() => expect(take.disabled).toBe(false))
      fireEvent.click(take)
      await waitFor(() => expect(api.posts()).toHaveLength(count))
    }

    await again(1)
    await again(2)
    expect(keyOf(api.posts()[1])).toBe(keyOf(api.posts()[0]))
    const before = reads

    await waitFor(() => expect(take.disabled).toBe(false))
    fireEvent.change(within(window_).getByLabelText(az['payment.method']), { target: { value: 'card' } })
    await again(3)

    expect(keyOf(api.posts()[2])).not.toBe(keyOf(api.posts()[0]))
    await waitFor(() => expect(document.body.textContent).toContain(az['refusal.sales.payment_not_allowed_on_posted']))
    expect(reads).toBeGreaterThan(before)
  })

  it('says why to a member who may not record payments', async () => {
    signedIn.permissions = ['sales.write', 'sales.post', 'parties.read']
    const api = stubApi({
      'GET /api/sales/invoices/i-1': () => json(200, retail()),
      'POST /api/sales/invoices/i-1/post': () => json(409, { title: 'Refused.', code: 'sales.retail_buyer_full_payment_required' }),
    })
    await pressPost()
    fireEvent.click(within(screen.getByRole('alertdialog')).getByRole('button', { name: az['journal.confirm.yes'] }))

    await waitFor(() => expect(document.body.textContent).toContain(az['retail.noPaymentRight']))
    expect(bodyOf(api.posts()[0])).toEqual({ version: 3 })
  })

  it('offers this shop’s buyer in one button when the server refuses another shop’s', async () => {
    stubApi({
      'GET /api/sales/invoices/i-1': () => json(200, retail({ customerId: 'r-2', buyerName: GENCLIK })),
      'POST /api/sales/invoices/i-1/post': () => json(409, { title: 'Refused.', code: 'sales.retail_buyer_other_shop' }),
    })
    await pressPost()
    fireEvent.click(within(screen.getByRole('alertdialog')).getByRole('button', { name: az['journal.confirm.yes'] }))

    fireEvent.click(await screen.findByRole('button', { name: az['retail.use'].replace('{name}', NIZAMI) }))

    expect(customer().textContent).toBe(NIZAMI)
  })
})

describe('a retail invoice whose payment was taken back', () => {
  const owing = (outstanding: string) => () =>
    json(200, { outstanding, paid: '0.00', credited: '0.00', gross: '23.60', currency: 'AZN' })
  const sold = (patch: Parameters<typeof posted>[0] = {}) => () =>
    json(200, posted({ customerId: 'r-1', buyerName: NIZAMI, warehouseId: 'w-1', ...patch }))

  it('says so above the document and takes the money from there', async () => {
    stubApi({ 'GET /api/sales/invoices/i-1': sold(), 'GET /api/payments/receivables/i-1': owing('23.60') })
    open('i-1')

    const banner = (await screen.findByText(az['retail.unpaid.banner'])).parentElement!
    fireEvent.click(within(banner).getByRole('button', { name: az['retail.unpaid.take'] }))
    expect(await screen.findByRole('dialog', { name: az['payment.title'] })).toBeTruthy()
  })

  it('says who to ask to a member who may not record payments, with no button', async () => {
    signedIn.permissions = ['sales.write', 'parties.read', 'payments.read']
    stubApi({ 'GET /api/sales/invoices/i-1': sold(), 'GET /api/payments/receivables/i-1': owing('23.60') })
    open('i-1')

    expect(await screen.findByText(az['retail.unpaid.noRight'])).toBeTruthy()
    expect(screen.queryByRole('button', { name: az['retail.unpaid.take'] })).toBeNull()
  })

  it.each([
    ['paid', {}, '0.00'],
    ['owed by a named customer', { customerId: 'c-1', buyerName: 'Demo Müştəri MMC' }, '23.60'],
  ])('says nothing of an invoice that is %s', async (_, patch, outstanding) => {
    const api = stubApi({ 'GET /api/sales/invoices/i-1': sold(patch), 'GET /api/payments/receivables/i-1': owing(outstanding) })
    open('i-1')

    // The line under the totals is up, and so are the shop's buyers.
    await screen.findAllByText(az[outstanding === '0.00' ? 'payment.state.none' : 'payment.state.unpaid'])
    await waitFor(() => expect(api.calls.some((call) => call.path === '/api/parties/retail-buyers')).toBe(true))
    expect(screen.queryByText(az['retail.unpaid.banner'])).toBeNull()
  })
})
