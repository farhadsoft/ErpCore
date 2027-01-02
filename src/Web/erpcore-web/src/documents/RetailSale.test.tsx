import { act, cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react'
import { IntlProvider } from 'react-intl'
import { afterEach, beforeEach, describe, expect, it, onTestFinished, vi } from 'vitest'
import az from '../locales/az.json'
import { hasUnsavedChanges, resetUnsavedChanges } from '../unsaved'
import { InvoiceForm } from './InvoiceForm'
import { json, posted, refuseFocusBehindDialog, stored } from './testing'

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
    // A test about the closed period answers the calendar itself.
    const calendar = answers['GET /api/identity/company/calendar']
    if (String(input).endsWith('/company/calendar')) return calendar ? calendar() : json(200, { timeZone: 'Asia/Baku', today: today() })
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

const open = (id: string | null, onClose: () => void = () => undefined) =>
  render(
    <IntlProvider locale="az" messages={az} defaultLocale="en">
      <InvoiceForm id={id} onClose={onClose} />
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

describe('the link that makes a warehouse a shop (ERPCO-752)', () => {
  const link = (shop: string) => az['retail.admin.createNamed'].replace('{name}', `Pərakəndə alıcı, ${shop}`)
  const places = [
    { id: 'w-3', name: 'Depo', kind: 'warehouse' },
    { id: 'w-4', name: 'Sahil', kind: 'shop' },
  ]
  const company = { 'GET /api/identity/company': () => json(200, { countryCode: 'AZ' }) }

  beforeEach(() => {
    signedIn.permissions = [...signedIn.permissions, 'identity.company.manage']
  })

  it('is offered for a warehouse of the kind shop, and for no other', async () => {
    const api = stubApi(company, places)
    open(null)
    await screen.findByText(az['retail.pickWarehouse'])

    await chooseWarehouse('Sahil')
    expect(await screen.findByRole('button', { name: link('Sahil') })).toBeTruthy()

    await chooseWarehouse('Depo')
    await waitFor(() => expect(screen.queryByRole('button', { name: link('Sahil') })).toBeNull())
    expect(screen.queryByRole('button', { name: link('Depo') })).toBeNull()
    expect(api.calls.some((call) => call.method === 'PUT')).toBe(false)
  })

  it('is not offered for the only warehouse when that is no shop', async () => {
    const api = stubApi(company, [places[0]])
    open(null)

    const warehouse = screen.getByRole<HTMLInputElement>('combobox', { name: az['form.field.warehouse'] })
    await waitFor(() => expect(warehouse.value).toBe('Depo'))
    await waitFor(() => expect(api.calls.some((call) => call.path === '/api/identity/company')).toBe(true))
    // The country's answer is read after the request: give it its turn before looking for what must not be there.
    await new Promise((resolve) => setTimeout(resolve, 50))
    expect(screen.queryByRole('button', { name: link('Depo') })).toBeNull()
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

  it('says in the payment window that a draft dated in the closed period will be refused (ERPCO-1072)', async () => {
    stubApi({
      'GET /api/sales/invoices/i-1': () => json(200, retail()),
      'GET /api/identity/company/calendar': () => json(200, { timeZone: 'Asia/Baku', today: today(), closedUntil: '2026-12-05' }),
    })
    await pressPost()
    const { window_ } = await paymentWindow()
    await waitFor(() => expect(within(window_).getByRole('alert').textContent).toContain('Dövr 05.12.2026 tarixinədək bağlıdır'))
  })

  it('offers the receipt of the money taken with the sale', async () => {
    const printed = vi.fn()
    vi.stubGlobal('print', printed)
    let sold = false
    const payment = { id: 'pay-1', invoiceId: 'i-1', paymentDate: today(), method: 'cash', amount: '23.60', currency: 'AZN', kind: 'payment' }
    stubApi({
      'GET /api/sales/invoices/i-1': () => json(200, sold ? retail({ status: 'posted', number: 'INV/2026/000001' }) : retail()),
      'POST /api/sales/invoices/i-1/post': () => {
        sold = true
        return json(200, {})
      },
      'GET /api/payments/payments': () => json(200, [payment]),
      'GET /api/payments/payments/pay-1/take': () => json(200, { customerName: null, amount: '0', stillOwed: null, documents: [] }),
      'GET /api/payments/receivables/i-1': () =>
        json(200, { invoiceId: 'i-1', gross: '23.60', credited: '0.00', paid: '23.60', outstanding: '0.00', currency: 'AZN' }),
    })
    await pressPost()
    const { take } = await paymentWindow()
    expect(screen.queryByRole('button', { name: az['print.receipt.action'] })).toBeNull()
    fireEvent.click(take)

    fireEvent.click(await screen.findByRole('button', { name: az['print.receipt.action'] }))
    await waitFor(() => expect(printed).toHaveBeenCalledTimes(1))
    const copy = document.querySelector('.print-copy')!.textContent
    expect(copy).toContain('INV/2026/000001')
    expect(copy).toContain(NIZAMI)
  })

  // GH #1590: "post and close" must not take the change and the receipt off the screen with the sale.
  it('after a sale paid in cash says the change and offers the receipt, and closes when told to', async () => {
    const focus = refuseFocusBehindDialog()
    onTestFinished(() => focus.mockRestore())
    const closed = vi.fn()
    let sold = false
    stubApi({
      'GET /api/sales/invoices/i-1': () => json(200, sold ? retail({ status: 'posted', number: 'INV/2026/000001' }) : retail()),
      'POST /api/sales/invoices/i-1/post': () => {
        sold = true
        return json(200, {})
      },
    })
    open('i-1', closed)
    const postAndClose = await screen.findByRole('button', { name: az['form.action.postClose'] })
    await waitFor(() => expect(document.querySelector('.retail-wide')).not.toBeNull())
    fireEvent.click(postAndClose)
    const { window_, take } = await paymentWindow()
    fireEvent.change(within(window_).getByRole('textbox', { name: 'Alınan pul' }), { target: { value: '50' } })
    fireEvent.click(take)

    expect(await screen.findByRole('button', { name: az['print.receipt.action'] })).toBeTruthy()
    expect(document.querySelector('.paid-notice')!.textContent).toMatch(/Qaytarılacaq\s+26,40\s₼/)
    expect(closed).not.toHaveBeenCalled()
    const notice = document.querySelector<HTMLElement>('.paid-notice')!
    const done = within(notice).getByRole('button', { name: az['print.receipt.close'] })
    await waitFor(() => expect(document.activeElement).toBe(done))

    fireEvent.click(done)

    expect(closed).toHaveBeenCalledTimes(1)
  })

  it('starts the next sale from the notice, with nothing of the last one (ERPCO-993)', async () => {
    let sold = false
    const api = stubApi({
      'GET /api/sales/invoices/i-1': () => json(200, sold ? retail({ status: 'posted', number: 'INV/2026/000001' }) : retail()),
      'POST /api/sales/invoices/i-1/post': () => {
        sold = true
        return json(200, {})
      },
    })
    await pressPost()
    const { take } = await paymentWindow()
    fireEvent.click(take)
    const next = await screen.findByRole('button', { name: az['payment.newSale'] })
    await screen.findByRole('heading', { name: /INV\/2026\/000001/ })

    fireEvent.click(next)

    await waitFor(() => expect(screen.queryByRole('heading', { name: /INV\/2026\/000001/ })).toBeNull())
    expect(document.querySelector('.paid-notice')).toBeNull()
    expect(screen.queryByDisplayValue('2')).toBeNull()
    expect(screen.getByRole<HTMLButtonElement>('button', { name: az['journal.action.post'] }).disabled).toBe(false)
    expect(api.posts()).toHaveLength(1)
    // The new sale is its own: the last one is not read again for it.
    expect(api.calls.filter((call) => call.method === 'PUT')).toHaveLength(0)
  })

  // ERPCO-1018: with the screen gone and nothing said, the same sale was rung up twice.
  it.each(['card', 'bank'])('after a sale paid by %s stays like a cash sale does, and closes when told to', async (method) => {
    const closed = vi.fn()
    let sold = false
    stubApi({
      'GET /api/sales/invoices/i-1': () => json(200, sold ? retail({ status: 'posted', number: 'INV/2026/000001' }) : retail()),
      'POST /api/sales/invoices/i-1/post': () => {
        sold = true
        return json(200, {})
      },
    })
    open('i-1', closed)
    const postAndClose = await screen.findByRole('button', { name: az['form.action.postClose'] })
    await waitFor(() => expect(document.querySelector('.retail-wide')).not.toBeNull())
    fireEvent.click(postAndClose)
    const { window_, take } = await paymentWindow()
    fireEvent.change(window_.querySelector('select')!, { target: { value: method } })
    fireEvent.click(take)

    expect(await screen.findByRole('button', { name: az['print.receipt.action'] })).toBeTruthy()
    expect(screen.getByText(az['payment.saved'])).toBeTruthy()
    expect(screen.getByRole('button', { name: az['payment.newSale'] })).toBeTruthy()
    expect(document.querySelector('.cash-change')).toBeNull()
    expect(closed).not.toHaveBeenCalled()

    fireEvent.click(within(document.querySelector<HTMLElement>('.paid-notice')!).getByRole('button', { name: az['print.receipt.close'] }))

    expect(closed).toHaveBeenCalledTimes(1)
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

  it('names an amount it cannot read, and sends nothing', async () => {
    const { posts } = stubApi({ 'GET /api/sales/invoices/i-1': () => json(200, retail()) })
    await pressPost()
    const { window_, take, amount } = await paymentWindow()

    fireEvent.change(amount, { target: { value: '1 000' } })
    fireEvent.click(take)

    const said = az['retail.pay.amountFormat'].replace('{typed}', '1 000')
    expect(within(window_).getByRole('alert').textContent).toContain(said)
    expect(posts()).toHaveLength(0)
  })

  // Decision 217. This window has no form: its button and Ctrl+Enter post by themselves.
  it.each(['1.250', '23,600'])('posts nothing for %s, which could be a thousand or a fraction', async (typed) => {
    const { posts } = stubApi({ 'GET /api/sales/invoices/i-1': () => json(200, retail()) })
    await pressPost()
    const { window_, take, amount } = await paymentWindow()

    fireEvent.change(amount, { target: { value: typed } })
    fireEvent.click(take)
    fireEvent.keyDown(amount, { key: 'Enter', ctrlKey: true })
    await new Promise((resolve) => setTimeout(resolve, 0))

    expect(within(window_).getByRole('alert').textContent).toContain(typed)
    expect(amount.value).toBe(typed)
    expect(document.activeElement).toBe(amount)
    expect(posts()).toHaveLength(0)
  })

  it('names only the empty box of the payment and puts the cursor in it (decision 174)', async () => {
    const { posts } = stubApi({ 'GET /api/sales/invoices/i-1': () => json(200, retail()) })
    await pressPost()
    const { window_, take, amount } = await paymentWindow()

    fireEvent.change(amount, { target: { value: '' } })
    fireEvent.click(take)

    await within(window_).findByText(az['payment.incomplete.amount'])
    expect(document.activeElement).toBe(amount)
    expect(posts()).toHaveLength(0)
  })

  // ERPCO-762, point 16: the change is for the person at the till; the sale is sent as before.
  it('says the change for the money received in cash, and sends neither', async () => {
    const api = stubApi({
      'GET /api/sales/invoices/i-1': () => json(200, retail()),
      'POST /api/sales/invoices/i-1/post': () => json(200, {}),
    })
    await pressPost()
    const { window_, amount } = await paymentWindow()
    const received = within(window_).getByRole('textbox', { name: 'Alınan pul' })
    const change = () => within(window_).getByRole('status').textContent
    expect(change()).toBe('')

    fireEvent.change(received, { target: { value: '50' } })
    expect(change()).toMatch(/^Qaytarılacaq26,40\s₼$/)

    fireEvent.change(received, { target: { value: '20,5' } })
    expect(change()).toMatch(/^Çatışmır3,10\s₼$/)

    fireEvent.change(received, { target: { value: '23,60' } })
    expect(change()).toMatch(/^Qaytarılacaq0,00\s₼$/)

    fireEvent.change(window_.querySelector('select')!, { target: { value: 'card' } })
    expect(within(window_).queryByRole('textbox', { name: 'Alınan pul' })).toBeNull()

    fireEvent.change(window_.querySelector('select')!, { target: { value: 'cash' } })
    fireEvent.change(within(window_).getByRole('textbox', { name: 'Alınan pul' }), { target: { value: '100' } })
    fireEvent.keyDown(amount, { key: 'Enter', ctrlKey: true })
    await waitFor(() => expect(api.posts()).toHaveLength(1))
    expect(bodyOf(api.posts()[0])).toEqual({ version: 3, payment: { method: 'cash', amount: '23.60', date: today() } })
  })

  // ERPCO-882: the next thing typed at a desk is the money the buyer hands over; plain Enter there takes nothing.
  it.each([
    ['at a desk', false],
    ['on a phone', true],
  ])('%s puts the cursor where it belongs when the money window opens', async (_, phone) => {
    const api = stubApi({
      'GET /api/sales/invoices/i-1': () => json(200, retail()),
      'POST /api/sales/invoices/i-1/post': () => json(200, {}),
    })
    open('i-1')
    const post = await screen.findByRole('button', { name: az['journal.action.post'] })
    await waitFor(() => expect(document.querySelector('.retail-wide')).not.toBeNull())
    // The window reads the width when it opens; the form behind it stays as drawn at a desk, so its button is the same.
    vi.stubGlobal('matchMedia', (query: string) => ({
      matches: phone && query === 'screen and (max-width: 600px)',
      addEventListener: () => undefined,
      removeEventListener: () => undefined,
    }))
    fireEvent.click(post)
    const { window_ } = await paymentWindow()
    const received = within(window_).getByRole('textbox', { name: 'Alınan pul' })

    await waitFor(() => expect(document.activeElement).toBe(phone ? window_.querySelector('.retail-pay') : received))
    fireEvent.keyDown(document.activeElement!, { key: 'Enter' })
    expect(api.posts()).toHaveLength(0)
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
    fireEvent.click(within(await screen.findByRole('alertdialog')).getByRole('button', { name: az['journal.confirm.yes'] }))

    await waitFor(() => expect(document.body.textContent).toContain(az['retail.noPaymentRight']))
    expect(bodyOf(api.posts()[0])).toEqual({ version: 3 })
  })

  it('offers this shop’s buyer in one button when the server refuses another shop’s', async () => {
    stubApi({
      'GET /api/sales/invoices/i-1': () => json(200, retail({ customerId: 'r-2', buyerName: GENCLIK })),
      'POST /api/sales/invoices/i-1/post': () => json(409, { title: 'Refused.', code: 'sales.retail_buyer_other_shop' }),
    })
    await pressPost()
    fireEvent.click(within(await screen.findByRole('alertdialog')).getByRole('button', { name: az['journal.confirm.yes'] }))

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
    // The band's button is the only one: the bar draws no second yellow one (ERPCO-1023).
    expect(screen.queryByRole('button', { name: az['form.action.takePayment'] })).toBeNull()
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

describe('a shop’s sale on credit', () => {
  const owes = () => az['shopDebt.banner'].replace('{customer}', 'Demo Müştəri MMC')
  const receivable = () => json(200, { currency: 'AZN', gross: '23.60', paid: '0.00', credited: '0.00', outstanding: '23.60' })
  const oldDebt = (total: string) => () => json(200, { currency: 'AZN', total, here: total, retailBuyer: false, rows: [] })
  const DEBT = 'GET /api/payments/customers/c-1/debt'

  /** Opens a stored draft of a named customer; after the post it reads as posted. */
  async function ask(
    warehouseId = 'w-1',
    patch: Parameters<typeof stored>[0] = {},
    more: Parameters<typeof stubApi>[0] = {},
    { press = 'journal.action.post', onClose }: { press?: 'journal.action.post' | 'form.action.postClose'; onClose?: () => void } = {},
  ) {
    let done = false
    const api = stubApi({
      'GET /api/sales/invoices/i-1': () => json(200, done ? posted({ warehouseId }) : stored({ warehouseId, ...patch })),
      'POST /api/sales/invoices/i-1/post': () => {
        done = true
        return json(200, {})
      },
      'GET /api/payments/receivables/i-1': receivable,
      [DEBT]: oldDebt('0.00'),
      ...more,
    })
    open('i-1', onClose)
    const post = await screen.findByRole('button', { name: az[press] })
    await waitFor(() => expect(api.calls.some((call) => call.path === '/api/parties/retail-buyers')).toBe(true))
    await waitFor(() => expect(customer().textContent).toBe('Demo Müştəri MMC'))
    // The answer asked for is not yet the buyers on screen: the field takes its wide form once it holds them.
    await waitFor(() => expect(document.querySelector('.retail-wide')).not.toBeNull())
    fireEvent.click(post)
    const question = await screen.findByRole('alertdialog')
    const answer = (name: string) => within(question).queryByRole('button', { name: new RegExp(`^${name}`) })
    return { api, question, answer }
  }

  it('waits for the shop’s buyers before it asks, so a quick press is asked the same (GH #1583)', async () => {
    let released = false
    const held: Array<() => void> = []
    const api = stubApi({
      'GET /api/sales/invoices/i-1': () => json(200, stored()),
      'GET /api/parties/retail-buyers': () =>
        released ? json(200, buyers) : new Promise<Response>((resolve) => held.push(() => resolve(json(200, buyers)))),
    })
    open('i-1')
    fireEvent.click(await screen.findByRole('button', { name: az['journal.action.post'] }))
    await act(() => new Promise((resolve) => setTimeout(resolve, 50)))

    expect(screen.queryByRole('alertdialog')).toBeNull()
    released = true
    for (const answer of held) answer()

    const question = await screen.findByRole('alertdialog')
    expect(question.textContent!.replace(/\s/g, ' ')).toContain(owes().replace('{amount}', '23,60 ₼'))
    expect(api.posts()).toHaveLength(0)
  })

  it('says who will owe how much; "on credit" posts without money', async () => {
    const { api, question, answer } = await ask()

    expect(within(question).getByRole('heading').textContent).toBe(az['shopDebt.title'])
    expect(question.textContent!.replace(/\s/g, ' ')).toContain(owes().replace('{amount}', '23,60 ₼'))
    await waitFor(() => expect(answer(az['shopDebt.onDebt'])!.hasAttribute('disabled')).toBe(false))
    fireEvent.click(answer(az['shopDebt.onDebt'])!)

    await waitFor(() => expect(api.posts()).toHaveLength(1))
    expect(bodyOf(api.posts()[0])).toEqual({ version: 3 })
    expect(screen.queryByRole('dialog', { name: az['payment.title'] })).toBeNull()
  })

  it('says what the customer will owe and how much of it is from before', async () => {
    const { question } = await ask('w-1', {}, { [DEBT]: oldDebt('100.00') })

    const said = az['shopDebt.banner.before']
      .replace('{customer}', 'Demo Müştəri MMC')
      .replace('{amount}', '123,60 ₼')
      .replace('{before}', '100,00 ₼')
    await waitFor(() => expect(question.textContent!.replace(/\s/g, ' ')).toContain(said))
  })

  it.each([
    ['who may take money', ['sales.write', 'sales.post', 'parties.read', 'payments.read', 'payments.write']],
    ['who may not', ['sales.write', 'sales.post', 'parties.read', 'payments.read']],
  ])('keeps "on credit" off for a member %s until the old debt is read, and reads it again', async (_, permissions) => {
    signedIn.permissions = permissions
    let failing = true
    const { api, question, answer } = await ask('w-1', {}, { [DEBT]: () => (failing ? json(500, {}) : oldDebt('0.00')()) })

    await within(question).findByRole('alert')
    expect(answer(az['shopDebt.onDebt'])!.hasAttribute('disabled')).toBe(true)
    fireEvent.click(answer(az['shopDebt.onDebt'])!)
    expect(api.posts()).toHaveLength(0)

    failing = false
    fireEvent.click(within(question).getByRole('button', { name: az['journal.retry'] }))

    await waitFor(() => expect(answer(az['shopDebt.onDebt'])!.hasAttribute('disabled')).toBe(false))
    expect(within(question).queryByRole('alert')).toBeNull()
  })

  it('posts first, then opens the payment window that can only leave the debt', async () => {
    const { api, answer } = await ask()

    fireEvent.click(answer(az['shopDebt.takeNow'])!)

    const window_ = await screen.findByRole('dialog', { name: az['payment.title'] })
    expect(bodyOf(api.posts()[0])).toEqual({ version: 3 })
    await waitFor(() => expect(window_.textContent).toContain('INV/2026/000001 təsdiqləndi'))
    expect(within(window_).queryByRole('button', { name: new RegExp(`^${az['journal.confirm.cancel']}`) })).toBeNull()
    fireEvent.click(within(window_).getByRole('button', { name: new RegExp(az['shopDebt.keep']) }))
    await waitFor(() => expect(screen.queryByRole('dialog', { name: az['payment.title'] })).toBeNull())
    // ERPCO-1018: left owed, the sale still says it is done.
    expect(screen.getByText(az['sale.confirmed'])).toBeTruthy()
    expect(screen.getByRole('button', { name: az['payment.newSale'] })).toBeTruthy()
    expect(screen.queryByRole('button', { name: az['print.receipt.action'] })).toBeNull()
  })

  it('after a sale on credit says it is confirmed, offers the invoice and the next sale, and closes when told to (ERPCO-1018)', async () => {
    const closed = vi.fn()
    const { api, answer } = await ask('w-1', {}, {}, { press: 'form.action.postClose', onClose: closed })
    await waitFor(() => expect(answer(az['shopDebt.onDebt'])!.hasAttribute('disabled')).toBe(false))
    fireEvent.click(answer(az['shopDebt.onDebt'])!)

    expect(await screen.findByText(az['sale.confirmed'])).toBeTruthy()
    const notice = document.querySelector<HTMLElement>('.paid-notice')!
    expect(within(notice).getByRole('button', { name: az['form.action.print'] })).toBeTruthy()
    expect(within(notice).getByRole('button', { name: az['payment.newSale'] })).toBeTruthy()
    // No money was taken, so there is no payment receipt to offer.
    expect(within(notice).queryByRole('button', { name: az['print.receipt.action'] })).toBeNull()
    expect(api.posts()).toHaveLength(1)
    expect(closed).not.toHaveBeenCalled()

    fireEvent.click(within(notice).getByRole('button', { name: az['print.receipt.close'] }))

    expect(closed).toHaveBeenCalledTimes(1)
  })

  it('stays after money taken following "post and close" (ERPCO-1018)', async () => {
    const closed = vi.fn()
    const payment = { id: 'pay-1', invoiceId: 'i-1', paymentDate: today(), method: 'card', amount: '23.60', currency: 'AZN', kind: 'payment' }
    const { answer } = await ask('w-1', {}, { 'POST /api/payments/payments': () => json(201, payment) }, { press: 'form.action.postClose', onClose: closed })
    fireEvent.click(answer(az['shopDebt.takeNow'])!)
    const window_ = await screen.findByRole('dialog', { name: az['payment.title'] })
    await waitFor(() => expect(window_.textContent).toContain('INV/2026/000001 təsdiqləndi'))

    fireEvent.submit(window_.querySelector('form')!)

    expect(await screen.findByRole('button', { name: az['print.receipt.action'] })).toBeTruthy()
    expect(closed).not.toHaveBeenCalled()
    fireEvent.click(within(document.querySelector<HTMLElement>('.paid-notice')!).getByRole('button', { name: az['print.receipt.close'] }))
    expect(closed).toHaveBeenCalledTimes(1)
  })

  it('offers the receipt of the money taken after a sale on credit', async () => {
    const payment = { id: 'pay-1', invoiceId: 'i-1', paymentDate: today(), method: 'cash', amount: '23.60', currency: 'AZN', kind: 'payment' }
    const { answer } = await ask('w-1', {}, { 'POST /api/payments/payments': () => json(201, payment) })
    fireEvent.click(answer(az['shopDebt.takeNow'])!)
    const window_ = await screen.findByRole('dialog', { name: az['payment.title'] })
    await waitFor(() => expect(window_.textContent).toContain('INV/2026/000001 təsdiqləndi'))
    expect(screen.queryByRole('button', { name: az['print.receipt.action'] })).toBeNull()

    fireEvent.submit(window_.querySelector('form')!)

    expect(await screen.findByRole('button', { name: az['print.receipt.action'] })).toBeTruthy()
    expect(screen.getByText(az['payment.saved'])).toBeTruthy()
    expect(screen.queryByRole('dialog', { name: az['payment.title'] })).toBeNull()
  })

  it('offers no money to a member who may not record payments, and says why', async () => {
    signedIn.permissions = ['sales.write', 'sales.post', 'parties.read']
    const { question, answer } = await ask()

    expect(question.textContent).toContain(az['shopDebt.noRight'])
    expect(answer(az['shopDebt.takeNow'])).toBeNull()
    expect(answer(az['shopDebt.onDebt'])).not.toBeNull()
  })

  it('names only what an order’s advance does not cover', async () => {
    const { question } = await ask('w-1', { orderId: 'o-1', advanceToApply: '20.00', toPay: '3.60' })

    expect(question.textContent!.replace(/\s/g, ' ')).toContain(owes().replace('{amount}', '3,60 ₼'))
  })

  it('asks the ordinary question for a warehouse that is no shop', async () => {
    const { question, answer } = await ask('w-3')

    expect(within(question).getByRole('heading').textContent).toBe(az['journal.post.title'])
    expect(answer(az['journal.confirm.yes'])).not.toBeNull()
  })
})
