import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react'
import type { ReactNode } from 'react'
import { IntlProvider } from 'react-intl'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import az from '../locales/az.json'
import { DocumentJournal } from '../journal/DocumentJournal'
import { resetUnsavedChanges } from '../unsaved'
import { InvoiceForm } from './InvoiceForm'
import { json, stored, stubApi } from './testing'

/* Half payment at the counter (ERPCO-965): the customer is named inside the payment window. The reference fields are the real ones. */

vi.setConfig({ testTimeout: 15_000 })

const signedIn = vi.hoisted(() => ({ permissions: [] as string[] }))
vi.mock('../auth/AuthProvider', () => ({ useAuth: () => ({ user: { userId: 'u-1', tenantId: 't-a', permissions: signedIn.permissions } }) }))

const NIZAMI = 'Pərakəndə alıcı, Nizami'
const RASHAD = 'Rəşad Əliyev'
const buyers = [{ id: 'r-1', name: NIZAMI, warehouseId: 'w-1', offered: true }]
const today = () => new Date().toISOString().slice(0, 10)

const definition = {
  name: 'customer',
  label: { az: 'Müştəri', en: 'Customer' },
  fields: [{ name: 'name', type: 'string', label: { az: 'Ad', en: 'Name' } }],
}
const record = (id: string, name: string) => ({ id, version: 1, data: { name } })
const payment = { id: 'pay-1', invoiceId: 'i-1', paymentDate: today(), method: 'cash', amount: '5.00', currency: 'AZN', kind: 'payment' }

/** A stored draft of the shop's buyer, saved with the named customer and then posted. */
function sale(extra: Record<string, () => Response> = {}, patch: Parameters<typeof stored>[0] = {}) {
  let held = stored({ customerId: 'r-1', buyerName: NIZAMI, warehouseId: 'w-1', ...patch })
  const listRow = () => ({ ...held, lines: undefined })
  const save = (id: string, name: string, gross = held.gross) => {
    held = { ...held, customerId: id, buyerName: name, gross, version: held.version + 1 }
    return json(200, held)
  }
  let losing = 0
  const api = stubApi({
    'GET /api/sales/invoices': () => json(200, [listRow()]),
    'GET /api/sales/invoices/i-1': () => json(200, held),
    'PUT /api/sales/invoices/i-1': () => save('c-1', RASHAD),
    'POST /api/sales/invoices/i-1/post': () => {
      if (losing-- > 0) return Promise.reject(new TypeError('Failed to fetch')) as never
      held = { ...held, status: 'posted', number: 'INV/2026/000001' }
      return json(200, {})
    },
    'POST /api/payments/payments': () => json(200, payment),
    'GET /api/payments/receivables/i-1': () =>
      json(200, { invoiceId: 'i-1', gross: '23.60', credited: '0.00', paid: '0.00', outstanding: '23.60', currency: 'AZN' }),
    'GET /api/parties/retail-buyers': () => json(200, buyers),
    'GET /api/metadata/entities/customer': () => json(200, definition),
    'GET /api/metadata/records/customer': () =>
      json(200, { items: [record('r-1', NIZAMI), record('c-1', RASHAD)], nextCursor: null }),
    'POST /api/metadata/records/customer': () => json(201, record('c-2', 'Nigar')),
    ...extra,
  })
  const sent = (method: string, path: string) => api.calls.filter((call) => call.method === method && call.path === path)
  return {
    saves: () => sent('PUT', '/api/sales/invoices/i-1'),
    posts: () => sent('POST', '/api/sales/invoices/i-1/post'),
    payments: () => sent('POST', '/api/payments/payments'),
    creates: () => sent('POST', '/api/metadata/records/customer'),
    save,
    loseNextPost: () => {
      losing = 1
    },
  }
}

/** A payment route that answers as told the first time, and records the money the next one. */
function failingOnce(first: () => Response | Promise<Response>) {
  let asked = 0
  return () => (asked++ === 0 ? (first() as Response) : json(200, payment))
}
const noAnswer = () => Promise.reject(new TypeError('Failed to fetch'))
/** The payment window that follows the counter's one, which has the same title; it is told by its "Save". */
async function paymentAfterPost() {
  const save = await screen.findByRole('button', { name: new RegExp(az['form.action.save']) })
  const window_ = save.closest<HTMLElement>('[role="dialog"]')!
  await waitFor(() => expect(window_.textContent).toContain(az['structure.outstanding']))
  return { window_, save }
}
/** Two tills to choose from: the payment window then names one, which the first attempt at the counter did not. */
const twoTills = () =>
  json(200, [
    { id: 'w-1', name: 'Əsas anbar' },
    { id: 'w-2', name: 'Gəncə' },
  ])

const show = (node: ReactNode) =>
  render(
    <IntlProvider locale="az" messages={az} defaultLocale="en">
      {node}
    </IntlProvider>,
  )

async function paymentWindow() {
  show(<InvoiceForm id="i-1" onClose={() => undefined} />)
  const post = await screen.findByRole('button', { name: az['journal.action.post'] })
  await waitFor(() => expect(document.querySelector('.retail-wide')).not.toBeNull())
  fireEvent.click(post)
  return openWindow()
}

/** The same window over the list of invoices. */
async function listPaymentWindow() {
  show(<DocumentJournal kind="invoice" />)
  await waitFor(() => expect(document.querySelector('tbody tr')).not.toBeNull())
  // The list's "Post" knows a shop's sale once the shop's buyers are read.
  await waitFor(() => expect(vi.mocked(fetch).mock.calls.some(([input]) => String(input).includes('/retail-buyers'))).toBe(true))
  fireEvent.click(document.querySelector('tbody tr')!)
  fireEvent.click(screen.getByRole('button', { name: az['journal.action.post'] }))
  return openWindow()
}

async function openWindow() {
  const window_ = await screen.findByRole('dialog', { name: az['payment.title'] })
  await waitFor(() => expect(within(window_).getByLabelText<HTMLInputElement>(az['payment.date']).value).toBe(today()))
  const amount = within(window_).getByRole<HTMLInputElement>('textbox', { name: az['payment.amount'] })
  const take = within(window_).getByRole<HTMLButtonElement>('button', { name: new RegExp(az['retail.pay.post']) })
  return { window_, amount, take }
}

const chooseButton = () => screen.queryByRole('button', { name: az['retail.pay.chooseCustomer'] })
const chooser = () => screen.findByRole('dialog', { name: new RegExp(az['form.field.customer']) })
const enter = (amount: HTMLInputElement, value: string) => fireEvent.change(amount, { target: { value } })

/** Types a part payment and names the customer of the list. */
async function nameRashad(open = paymentWindow) {
  const window_ = await open()
  enter(window_.amount, '5')
  fireEvent.click(chooseButton()!)
  const dialog = await chooser()
  fireEvent.doubleClick(await within(dialog).findByRole('row', { name: new RegExp(RASHAD) }))
  await screen.findByRole('button', { name: az['retail.pay.changeCustomer'] })
  return window_
}

beforeEach(() => {
  resetUnsavedChanges()
  signedIn.permissions = ['sales.write', 'sales.post', 'parties.read', 'parties.write', 'payments.read', 'payments.write']
})
afterEach(() => {
  cleanup()
  localStorage.clear()
  vi.unstubAllGlobals()
})

describe('a part payment in the payment window', () => {
  it('offers the choice only under the refusal of a smaller amount, and lists no shop’s buyer', async () => {
    sale()
    const { amount } = await paymentWindow()
    expect(chooseButton()).toBeNull()
    enter(amount, '30')
    expect(chooseButton()).toBeNull()

    enter(amount, '5')
    fireEvent.click(chooseButton()!)
    const dialog = await chooser()
    expect(await within(dialog).findByRole('row', { name: new RegExp(RASHAD) })).toBeTruthy()
    expect(within(dialog).queryByRole('row', { name: new RegExp(NIZAMI) })).toBeNull()
  })

  it('keeps the amount, names the customer, says what stays owed, then saves, posts and records the money', async () => {
    const api = sale()
    const { window_, amount, take } = await nameRashad()

    expect(amount.value).toBe('5,00')
    expect(window_.textContent).toContain(RASHAD)
    expect(window_.querySelector('.retail-pay-owed')!.textContent).toMatch(/18,60\s₼ — Rəşad Əliyev/)
    expect(take.disabled).toBe(false)
    expect(api.saves()).toHaveLength(0)

    fireEvent.click(take)
    await waitFor(() => expect(api.payments()).toHaveLength(1))
    expect(api.saves()[0].body).toMatchObject({ customerId: 'c-1' })
    // The server takes no money with the post of a named customer: the version is the saved one.
    expect(api.posts()[0].body).toEqual({ version: 4 })
    expect(api.payments()[0].body).toMatchObject({ invoiceId: 'i-1', method: 'cash', amount: '5', paymentDate: today() })
    expect(api.payments()[0].key).toBeTruthy()
    expect(await screen.findByRole('button', { name: az['print.receipt.action'] })).toBeTruthy()
  })

  it('keeps the focus in the window after the choice, so Ctrl+Enter still posts', async () => {
    const api = sale()
    await nameRashad()
    const window_ = screen.getByRole('dialog', { name: az['payment.title'] })
    // The window hears its keys from inside its body, not from the title bar.
    await waitFor(() => expect(document.activeElement?.closest('.retail-pay')).toBeTruthy())
    expect(window_.contains(document.activeElement)).toBe(true)

    fireEvent.keyDown(document.activeElement!, { key: 'Enter', ctrlKey: true })

    await waitFor(() => expect(api.payments()).toHaveLength(1))
  })

  it('takes more than nothing from a named customer', async () => {
    sale()
    const { amount, take } = await nameRashad()
    enter(amount, '0')
    expect(take.disabled).toBe(true)
    enter(amount, '23,60')
    expect(take.disabled).toBe(false)
    expect(document.querySelector('.retail-pay-owed')).toBeNull()
    enter(amount, '30')
    expect(take.disabled).toBe(true)
  })

  it('posts nothing when saving the customer changed the total, and shows the new one', async () => {
    let saved: () => Response = () => json(500, {})
    const api = sale({ 'PUT /api/sales/invoices/i-1': () => saved() })
    saved = () => api.save('c-1', RASHAD, '30.00')
    const { window_, amount, take } = await nameRashad()

    fireEvent.click(take)

    await waitFor(() => expect(window_.textContent).toMatch(/Yekun dəyişdi: indi 30,00\s₼/))
    expect(api.posts()).toHaveLength(0)
    expect(api.payments()).toHaveLength(0)
    expect(amount.value).toBe('5,00')
    expect(window_.querySelector('.retail-pay-owed')!.textContent).toMatch(/25,00\s₼/)

    fireEvent.click(take)
    await waitFor(() => expect(api.payments()).toHaveLength(1))
    expect(api.saves()).toHaveLength(1)
  })

  it('says why the money was not recorded after the sale was posted, and offers it again', async () => {
    const api = sale({ 'POST /api/payments/payments': () => json(400, { title: 'Kassa bağlıdır.', code: 'x.y' }) })
    const { take } = await nameRashad()

    fireEvent.click(take)

    await waitFor(() => expect(api.payments()).toHaveLength(1))
    await waitFor(() => expect(document.body.textContent).toMatch(/Satış təsdiqləndi, amma 5,00\s₼ ödəniş qeyd olunmadı/))
    const again = screen.getByRole('dialog', { name: az['payment.title'] })
    expect(within(again).getByRole<HTMLInputElement>('textbox', { name: az['payment.amount'] }).value).toBe('5,00')
    expect(api.posts()).toHaveLength(1)
  })
})

describe('a part payment from the list of invoices', () => {
  it('saves the named customer, posts and records the money', async () => {
    const api = sale()
    const { take } = await nameRashad(listPaymentWindow)

    fireEvent.click(take)

    await waitFor(() => expect(api.payments()).toHaveLength(1))
    expect(api.saves()[0].body).toMatchObject({ customerId: 'c-1' })
    expect(api.posts()[0].body).toEqual({ version: 4 })
    expect(api.payments()[0].body).toMatchObject({ invoiceId: 'i-1', amount: '5' })
    expect(await screen.findByRole('button', { name: az['print.receipt.action'] })).toBeTruthy()
  })

  it('says why the money was not recorded, and offers it again', async () => {
    const api = sale({ 'POST /api/payments/payments': () => json(400, { title: 'Kassa bağlıdır.', code: 'x.y' }) })
    const { take } = await nameRashad(listPaymentWindow)

    fireEvent.click(take)

    await waitFor(() => expect(document.body.textContent).toMatch(/Satış təsdiqləndi, amma 5,00\s₼ ödəniş qeyd olunmadı/))
    const again = screen.getByRole('dialog', { name: az['payment.title'] })
    expect(within(again).getByRole<HTMLInputElement>('textbox', { name: az['payment.amount'] }).value).toBe('5,00')
    expect(api.posts()).toHaveLength(1)
  })

  /** The payment window that opens after the money's answer was lost, once it has read what is owed and the tills. */
  async function afterLostMoney() {
    const api = sale({ 'POST /api/payments/payments': failingOnce(noAnswer), 'GET /api/inventory/warehouses': twoTills })
    const { take } = await nameRashad(listPaymentWindow)
    fireEvent.click(take)
    const { window_, save } = await paymentAfterPost()
    await within(window_).findByRole('combobox', { name: az['payment.till'] })
    const amount = within(window_).getByRole<HTMLInputElement>('textbox', { name: az['payment.amount'] })
    return { api, amount, save }
  }

  it('sends the very same payment again when nobody knows whether it arrived', async () => {
    const { api, amount, save } = await afterLostMoney()
    // What was typed, never the whole sum that is owed.
    expect(amount.value).toBe('5,00')

    fireEvent.click(save)

    await waitFor(() => expect(api.payments()).toHaveLength(2))
    const [first, second] = api.payments()
    expect(second.body).toEqual(first.body)
    expect(second.key).toBe(first.key)
  })

  it('takes a changed amount after a lost answer as other money', async () => {
    const { api, amount, save } = await afterLostMoney()
    fireEvent.change(amount, { target: { value: '6' } })

    fireEvent.click(save)

    await waitFor(() => expect(api.payments()).toHaveLength(2))
    const [first, second] = api.payments()
    expect(second.body).toMatchObject({ amount: '6', warehouseId: 'w-1' })
    expect(second.key).not.toBe(first.key)
  })

  it('keeps who took the money when a refused payment is saved again', async () => {
    signedIn.permissions = [...signedIn.permissions, 'identity.employees.read']
    const refused = () => json(400, { title: 'Kassa bağlıdır.', code: 'x.y' })
    const api = sale({
      'POST /api/payments/payments': failingOnce(refused),
      'GET /api/identity/employees': () =>
        json(200, [{ id: 'e-1', name: 'Leyla', warehouseId: 'w-1', userId: 'u-1', isActive: true }]),
    })
    const { take } = await nameRashad(listPaymentWindow)
    fireEvent.click(take)
    const { save } = await paymentAfterPost()

    fireEvent.click(save)

    await waitFor(() => expect(api.payments()).toHaveLength(2))
    expect(api.payments()[0].body).toMatchObject({ employeeId: 'e-1' })
    expect(api.payments()[1].body).toMatchObject({ employeeId: 'e-1' })
  })

  it.each([
    ['form', paymentWindow],
    ['list', listPaymentWindow],
  ])('keeps the window over the %s when the post gets no answer, then records the money', async (_, open) => {
    const api = sale()
    api.loseNextPost()
    const { window_, take } = await nameRashad(open)

    fireEvent.click(take)
    await waitFor(() => expect(window_.textContent).toContain(az['lost.unknown']))
    expect(api.payments()).toHaveLength(0)
    await waitFor(() => expect(take.disabled).toBe(false))
    fireEvent.click(take)

    await waitFor(() => expect(api.payments()).toHaveLength(1))
    expect(api.posts()).toHaveLength(2)
    expect(api.posts()[1].key).toBe(api.posts()[0].key)
    expect(api.saves()).toHaveLength(1)
    expect(api.payments()[0].body).toMatchObject({ amount: '5' })
  })
})

describe('a new customer from the payment window', () => {
  async function openChooser() {
    const { amount } = await paymentWindow()
    enter(amount, '5')
    fireEvent.click(chooseButton()!)
    return chooser()
  }

  it('takes the searched text as its name, and is chosen', async () => {
    const api = sale()
    const dialog = await openChooser()
    fireEvent.change(within(dialog).getByRole('textbox', { name: az['select.search'] }), { target: { value: 'Nigar' } })
    fireEvent.click(await within(dialog).findByRole('button', { name: new RegExp(az['select.create']) }))

    const name = await within(dialog).findByRole<HTMLInputElement>('textbox', { name: /^Ad/ })
    expect(name.value).toBe('Nigar')
    fireEvent.click(within(dialog).getByRole('button', { name: new RegExp(az['form.action.save']) }))

    await screen.findByRole('button', { name: az['retail.pay.changeCustomer'] })
    expect(api.creates()[0].body).toMatchObject({ data: { name: 'Nigar' } })
    expect(document.querySelector('.retail-pay-owed')!.textContent).toContain('Nigar')
  })

  it('is not offered to a member who may not create customers', async () => {
    signedIn.permissions = signedIn.permissions.filter((permission) => permission !== 'parties.write')
    sale()
    const dialog = await openChooser()
    await within(dialog).findByRole('row', { name: new RegExp(RASHAD) })
    expect(within(dialog).queryByRole('button', { name: new RegExp(az['select.create']) })).toBeNull()
  })
})

describe('a sale that keeps its customer', () => {
  it('offers no choice to a member who may not write sales documents', async () => {
    signedIn.permissions = signedIn.permissions.filter((permission) => permission !== 'sales.write')
    sale()
    const { amount } = await paymentWindow()
    enter(amount, '5')
    expect(screen.getByText(/5,00/, { selector: '#retail-pay-mismatch' })).toBeTruthy()
    expect(chooseButton()).toBeNull()
  })

  it('offers none over the list either', async () => {
    signedIn.permissions = signedIn.permissions.filter((permission) => permission !== 'sales.write')
    sale()
    const { amount } = await listPaymentWindow()
    enter(amount, '5')
    await waitFor(() => expect(document.querySelector('#retail-pay-mismatch')).not.toBeNull())
    expect(chooseButton()).toBeNull()
  })

  it('offers no choice for an invoice made from an order', async () => {
    // What an order's invoice has left to pay is the server's to say.
    sale({}, { orderId: 'o-1', toPay: '23.60' })
    const { amount } = await paymentWindow()
    enter(amount, '5')
    await waitFor(() => expect(document.querySelector('#retail-pay-mismatch')).not.toBeNull())
    expect(chooseButton()).toBeNull()
  })
})
