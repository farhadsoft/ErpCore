import { cleanup, fireEvent, screen, waitFor, within } from '@testing-library/react'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import az from '../locales/az.json'
import { resetUnsavedChanges } from '../unsaved'
import { SalesOrders } from './SalesOrders'
import { json, preview, stubApi, wrap } from './testing'
import { InWindows } from './testingWindows'

/* Money on a customer order (plan H, H3w): taking it, giving it back, undoing an entry, and what is locked while it is held. */

const auth = vi.hoisted(() => ({ permissions: [] as string[] }))
vi.mock('../auth/AuthProvider', () => ({ useAuth: () => ({ user: { userId: 'u-1', permissions: auth.permissions } }) }))
vi.mock('./ReferenceSelect', async () => await import('./testingSelect'))
vi.mock('../metadata/useRecordNames', () => ({
  useRecordNames: () => ({ 'p-1': 'Süd 1 L' }),
  useRecordSummaries: () => ({ 'p-1': { name: 'Süd 1 L', code: 'K-001' } }),
}))

const EVERY_RIGHT = ['sales.write', 'payments.read', 'payments.write', 'payments.refund', 'payments.reverse']

beforeEach(() => {
  resetUnsavedChanges()
  auth.permissions = [...EVERY_RIGHT]
})
afterEach(() => {
  cleanup()
  vi.unstubAllGlobals()
})

const ORDERS = '/api/sales/orders'
const ADVANCES = '/api/payments/orders/o-1/advances'

const order = (patch: object = {}) => ({
  id: 'o-1',
  customerId: 'c-1',
  customerName: 'Demo Müştəri MMC',
  orderDate: '2026-12-05',
  warehouseId: 'w-1',
  status: 'draft',
  invoiceId: null,
  markedForDeletion: false,
  version: 2,
  lines: [{ id: 'ol-1', lineNo: 1, productId: 'p-1', quantity: '2.000', unitPrice: '10.00', discountPercent: '0' }],
  ...patch,
})

const row = (patch: object = {}) => ({
  id: 'a-1',
  kind: 'received',
  date: '2026-12-20',
  method: 'cash',
  amount: '50.00',
  currency: 'AZN',
  reversesId: null,
  reversedById: null,
  createdAt: '2026-12-20T09:00:00+00:00',
  ...patch,
})

const money = (held = '0', canTake = '133.33', rows: object[] = [], applications: object[] = []) => ({
  currency: 'AZN',
  held,
  canTake,
  rows,
  applications,
})

const application = (patch: object = {}) => ({
  id: 'u-1',
  invoiceId: 'i-1',
  date: '2026-12-21',
  amount: '20.00',
  reversesId: null,
  reversedById: null,
  createdAt: '2026-12-21T09:00:00+00:00',
  ...patch,
})

/** An order a posted invoice has taken 20.00 of its money. */
const soldPart = (number: string | null = 'SQ-000041') =>
  order({ invoices: [{ id: 'i-1', number, status: 'posted', issueDate: '2026-12-21', warehouseId: 'w-1', markedForDeletion: false }] })
const nothing = () => money()
const fifty = () => money('50.00', '83.33', [row()])

type Answers = Record<string, () => Response | Promise<Response>>

const api = (read: () => object = nothing, answers: Answers = {}) =>
  stubApi({
    [`GET ${ORDERS}`]: () => json(200, [order()]),
    [`GET ${ORDERS}/o-1`]: () => json(200, order()),
    'POST /api/sales/invoices/preview': () => json(200, preview),
    [`GET ${ADVANCES}`]: () => json(200, read()),
    ...answers,
  })

async function openOrder() {
  wrap(<InWindows><SalesOrders /></InWindows>)
  const opened = (await screen.findByText('Demo Müştəri MMC')).closest('tr')!
  fireEvent.doubleClick(opened)
  await screen.findByRole('heading', { name: /^Sifariş/ })
}

const button = (name: string | RegExp) => screen.getByRole('button', { name })
const off = (element: HTMLElement) => element.getAttribute('aria-disabled') === 'true'
const panel = () => screen.findByRole('region', { name: az['order.money.title'] })
const box = (name: string) => screen.getByRole<HTMLInputElement>('textbox', { name })
const amount = (dialog: HTMLElement, value: string) =>
  fireEvent.change(within(dialog).getByRole('textbox', { name: 'Məbləğ' }), { target: { value } })
const dated = (dialog: HTMLElement) =>
  waitFor(() => expect(dialog.querySelector<HTMLInputElement>('input[type="date"]')!.value).not.toBe(''))

/** Until the money is read the menu's button may be missing, or drawn disabled under the same name. */
async function openCreate() {
  await waitFor(() => expect(off(button('Əsasında yarat ▾'))).toBe(false))
  fireEvent.click(button('Əsasında yarat ▾'))
}

/** The take window through "Əsasında yarat", which is the only way before any money. */
async function takeFromCreate() {
  fireEvent.click(button('Əsasında yarat ▾'))
  fireEvent.click(await screen.findByRole('menuitem', { name: az['payment.title'] }))
  const dialog = await screen.findByRole('dialog', { name: az['payment.title'] })
  await dated(dialog)
  return dialog
}

/** Figures are printed with the company's format; spaces vary, so they are compared without them. */
const text = (element: Element) => element.textContent!.replace(/\s/g, '')

describe('money on a customer order', () => {
  it('asks and shows nothing about money without payments.read, also with every other right', async () => {
    auth.permissions = EVERY_RIGHT.filter((right) => right !== 'payments.read')
    const server = api(fifty)
    await openOrder()
    await waitFor(() => expect(document.querySelector('.document-totals')!.textContent).toContain('133,33'))
    expect(server.sent('GET', ADVANCES)).toHaveLength(0)
    expect(screen.queryByRole('region', { name: az['order.money.title'] })).toBeNull()
    expect(box('Miqdar 1').disabled).toBe(false)
    fireEvent.click(button('Əsasında yarat ▾'))
    expect(screen.queryByRole('menuitem', { name: az['payment.title'] })).toBeNull()
  })

  it('takes the first money from Create: the method and the amount, no date, with an Idempotency-Key', async () => {
    let taken = false
    const server = api(() => (taken ? fifty() : nothing()), {
      [`POST ${ADVANCES}`]: () => {
        taken = true
        return json(201, fifty())
      },
    })
    await openOrder()

    const dialog = await takeFromCreate()
    // The window is offered only once the money is read, and before the first money the order shows no money panel.
    expect(screen.queryByRole('region', { name: az['order.money.title'], hidden: true })).toBeNull()
    expect(dialog.querySelector<HTMLInputElement>('input[type="date"]')!.readOnly).toBe(true)
    amount(dialog, '50')
    fireEvent.click(within(dialog).getByRole('button', { name: 'Yadda saxla' }))

    await panel()
    expect(screen.queryByRole('dialog')).toBeNull()
    const [sent] = server.sent('POST', ADVANCES)
    expect(sent.body).toEqual({ method: 'cash', amount: '50' })
    expect(sent.key).toBeTruthy()
  })

  // Money taken and returned: the panel it shows is how the test knows the money is read.
  const returned = () => [row({ id: 'a-2', kind: 'refund', amount: '-50.00' }), row()]

  it.each([
    ['nothing can be taken', EVERY_RIGHT, () => money('0', '0', returned())],
    ['the member may not take money', EVERY_RIGHT.filter((right) => right !== 'payments.write'), () => money('0', '133.33', returned())],
  ])('offers no payment receipt when %s', async (_, rights, read) => {
    auth.permissions = rights
    api(read)
    await openOrder()
    await panel()
    await openCreate()
    await screen.findByRole('menuitem', { name: 'Satış qaiməsi' })
    expect(screen.queryByRole('menuitem', { name: az['payment.title'] })).toBeNull()
  })

  it('offers only the payment receipt to a member who takes money and does not write orders', async () => {
    auth.permissions = ['payments.read', 'payments.write']
    api()
    await openOrder()
    await openCreate()
    await screen.findByRole('menuitem', { name: az['payment.title'] })
    expect(screen.queryByRole('menuitem', { name: 'Satış qaiməsi' })).toBeNull()
  })

  it('keeps the lines, the customer, the warehouse and the mark while money is held, and the date stays open', async () => {
    api(fifty)
    await openOrder()
    const region = await panel()
    expect(text(region)).toContain('50,00')
    expect(text(document.querySelector('.document-heading')!)).toContain('50,00')
    expect(box('Miqdar 1').disabled).toBe(true)
    expect(box('Qiymət 1').disabled).toBe(true)
    expect(button('Müştəri').hasAttribute('disabled')).toBe(true)
    expect(screen.getByRole<HTMLInputElement>('combobox', { name: 'Anbar' }).disabled).toBe(true)
    expect(document.querySelector<HTMLInputElement>('.document-fields input[type="date"]')!.disabled).toBe(false)
    expect(off(button('Yadda saxla'))).toBe(false)
    expect(off(button('Silinməyə işarələ'))).toBe(true)
    // The reason is said once on screen, by the toolbar. Its line is read off the drawn buttons, so it comes after them (GH #1429).
    await waitFor(() =>
      expect(screen.getAllByText(new RegExp(az['order.money.markHeld'])).filter((found) => !found.closest('[hidden]'))).toHaveLength(1),
    )
    screen.getByText(az['order.money.locked'])
  })

  it('keeps the customer and warehouse, and not the lines, once all the money went back', async () => {
    api(() =>
      money('0', '133.33', [row({ id: 'a-2', kind: 'refund', amount: '-50.00' }), row()]),
    )
    await openOrder()
    await panel()
    expect(box('Miqdar 1').disabled).toBe(false)
    expect(button('Müştəri').hasAttribute('disabled')).toBe(true)
    expect(off(button('Silinməyə işarələ'))).toBe(false)
    screen.getByText(az['order.money.partyLocked'])
    expect(screen.queryByRole('button', { name: az['refund.title'] })).toBeNull()
  })

  it('offers each action only with its right', async () => {
    auth.permissions = ['sales.write', 'payments.read']
    api(fifty)
    await openOrder()
    const region = await panel()
    expect(within(region).queryAllByRole('button')).toHaveLength(0)
  })

  const UNDO = new RegExp(`^(${az['journal.action.reverse']}|${az['journal.action.cancelRecord']})$`)

  it('offers Reverse only for an entry that is not undone and, for money taken, still held', async () => {
    // 50 was taken and 30, then 40 of it went back: 40 of the second receipt of 30... is what is left.
    api(() =>
      money('40.00', '93.33', [
        row({ id: 'u-1', kind: 'received', amount: '-10.00', reversesId: 'a-3' }),
        row({ id: 'a-3', amount: '10.00', reversedById: 'u-1' }),
        row({ id: 'a-2', kind: 'refund', amount: '-40.00' }),
        row({ id: 'a-4', amount: '30.00' }),
        row({ id: 'a-1', amount: '50.00' }),
      ]),
    )
    await openOrder()
    const region = await panel()
    // Read from the top down: 50 (no: more than is held), 30 (yes), the return (yes), the undone 10 and its undo (no).
    const reverse = within(region)
      .getAllByRole('row')
      .slice(1)
      .map((line) => within(line).queryByRole('button', { name: UNDO })?.textContent ?? null)
    // Money returned is not a payment, so its button does not call it one.
    expect(reverse).toEqual([null, az['journal.action.reverse'], az['journal.action.cancelRecord'], null, null])
  })

  it('names the cells of an entry, so a phone can stack them', async () => {
    api(fifty)
    await openOrder()

    const entry = within(await panel()).getAllByRole('row')[1]
    expect([...entry.querySelectorAll('td')].map((cell) => cell.className)).toEqual(['when', 'what', 'how', 'amount', 'act'])
  })

  it('gives money back with a reason, and says the most when it is more than held', async () => {
    let held = '50.00'
    const server = api(() => money(held, '83.33', [row()]), {
      [`POST ${ADVANCES}/refunds`]: () => {
        held = '20.00'
        return json(409, { title: 'More than held.', code: 'payments.exceeds_held' })
      },
      [`GET ${ORDERS}/o-1`]: () => json(200, order({ number: 'SS-7' })),
    })
    await openOrder()
    fireEvent.click(within(await panel()).getByRole('button', { name: az['refund.title'] }))
    const dialog = await screen.findByRole('dialog', { name: az['refund.title'] })
    await dated(dialog)
    amount(dialog, '30')
    fireEvent.click(within(dialog).getByRole('button', { name: new RegExp(`^${az['refund.title']}`) }))
    expect(within(dialog).getByRole('alert').textContent).toContain(az['refusal.payments.reason_invalid'])
    expect(server.sent('POST', `${ADVANCES}/refunds`)).toHaveLength(0)

    fireEvent.change(within(dialog).getByRole('textbox', { name: az['journal.reverse.reason'] }), { target: { value: ' müştəri imtina etdi ' } })
    fireEvent.click(within(dialog).getByRole('button', { name: new RegExp(`^${az['refund.title']}`) }))
    // Decision 174: which order, what it holds and what was typed, said once.
    await waitFor(() => expect(text(within(dialog).getByRole('alert'))).toContain('sifarişdə20,00₼saxlanılır,siz30,00₼yazmısınız.'))
    expect(text(within(dialog).getByRole('alert'))).toContain('SS-7:')
    expect(text(within(dialog).getByRole('alert'))).not.toContain('Ənçoxu:')
    expect(server.sent('POST', `${ADVANCES}/refunds`)[0].body).toEqual({ method: 'cash', amount: '30', reason: 'müştəri imtina etdi' })
  })

  it.each([
    ['10.00', 'SS-7: sifariş üzrə ən çoxu 10,00₼ qəbul etmək olar, siz 50,00₼ yazmısınız. Daha kiçik məbləğ yazın.'],
    // Somebody else took it meanwhile: no smaller sum would do, so none is asked for.
    ['0.00', 'SS-7: sifariş üzrə artıq pul qəbul etmək olmaz.'],
  ])('names the order when more was taken than it can take, %s by now', async (left, said) => {
    let canTake = '133.33'
    api(() => money('0', canTake), {
      [`POST ${ADVANCES}`]: () => {
        canTake = left
        return json(409, { title: 'Too much.', code: 'payments.advance_above_open' })
      },
      [`GET ${ORDERS}/o-1`]: () => json(200, order({ number: 'SS-7' })),
    })
    await openOrder()
    const dialog = await takeFromCreate()
    amount(dialog, '50')
    fireEvent.click(within(dialog).getByRole('button', { name: 'Yadda saxla' }))
    await waitFor(() => expect(text(within(dialog).getByRole('alert'))).toContain(said.replace(/\s/g, '')))
  })

  it('says at the amount how much cash may still go back when less cash was taken', async () => {
    api(() => money('50.00', '83.33', [row()]), {
      [`POST ${ADVANCES}/refunds`]: () =>
        json(409, { title: 'Refused.', code: 'payments.cash_above_taken', most: '20.00', currency: 'AZN' }),
      [`GET ${ORDERS}/o-1`]: () => json(200, order({ number: 'SS-7' })),
    })
    await openOrder()
    fireEvent.click(within(await panel()).getByRole('button', { name: az['refund.title'] }))
    const dialog = await screen.findByRole('dialog', { name: az['refund.title'] })
    await dated(dialog)
    amount(dialog, '30')
    fireEvent.change(within(dialog).getByRole('textbox', { name: az['journal.reverse.reason'] }), { target: { value: 'imtina' } })
    fireEvent.click(within(dialog).getByRole('button', { name: new RegExp(`^${az['refund.title']}`) }))
    // Decision 174: which order, the most and what was typed.
    await waitFor(() => expect(text(within(dialog).getByRole('alert'))).toContain('SS-7:nağdənçoxu20,00₼qaytarmaqolar,siz30,00₼yazmısınız.'))
    expect(within(dialog).getByRole('textbox', { name: az['payment.amount'] }).getAttribute('aria-invalid')).toBe('true')
  })

  it('asks for no smaller sum when nothing is held any more', async () => {
    let held = '50.00'
    api(() => money(held, '83.33', [row()]), {
      [`POST ${ADVANCES}/refunds`]: () => {
        held = '0.00'
        return json(409, { title: 'More than held.', code: 'payments.exceeds_held' })
      },
      [`GET ${ORDERS}/o-1`]: () => json(200, order({ number: 'SS-7' })),
    })
    await openOrder()
    fireEvent.click(within(await panel()).getByRole('button', { name: az['refund.title'] }))
    const dialog = await screen.findByRole('dialog', { name: az['refund.title'] })
    await dated(dialog)
    amount(dialog, '30')
    fireEvent.change(within(dialog).getByRole('textbox', { name: az['journal.reverse.reason'] }), { target: { value: 'imtina' } })
    fireEvent.click(within(dialog).getByRole('button', { name: new RegExp(`^${az['refund.title']}`) }))
    await waitFor(() =>
      expect(text(within(dialog).getByRole('alert'))).toContain('SS-7:sifarişdəartıqsaxlanılanpulyoxdur:qaytarmaqlazımdeyil.'),
    )
  })

  it.each([
    ['payments.advance_above_open', undefined, az['refusal.payments.advance_above_open']],
    [
      'sales.price_below_minimum',
      { productName: 'Süd 1 L', lowestPrice: '11.00' },
      'Süd 1 L',
    ],
  ])('words the refusal %s of a take', async (code, facts, said) => {
    api(nothing, {
      [`POST ${ADVANCES}`]: () => json(409, { title: 'Refused.', code, ...facts }),
    })
    await openOrder()
    const dialog = await takeFromCreate()
    amount(dialog, '500')
    fireEvent.click(within(dialog).getByRole('button', { name: 'Yadda saxla' }))
    await waitFor(() => expect(within(dialog).getByRole('alert').textContent).toContain(said))
  })

  it('names every line of the order that is under the limit when the first money is refused', async () => {
    const low = (no: number) => ({ line: no - 1, code: 'sales.price_below_minimum', productName: `Mal ${no}`, lowestPrice: '11.00' })
    api(nothing, {
      [`POST ${ADVANCES}`]: () => json(409, { title: 'Refused.', ...low(1), priceLines: [low(1), low(2)] }),
    })
    await openOrder()
    const dialog = await takeFromCreate()
    amount(dialog, '500')
    fireEvent.click(within(dialog).getByRole('button', { name: 'Yadda saxla' }))
    const alert = await within(dialog).findByRole('alert')
    expect(alert.textContent).toContain(az['order.money.belowFloor.several'])
    expect(within(alert).getAllByRole('listitem').map((item) => item.textContent)).toEqual([
      'Sətir 1: «Mal 1» üçün ən aşağı qiymətiniz: 11,00.',
      'Sətir 2: «Mal 2» üçün ən aşağı qiymətiniz: 11,00.',
    ])
  })

  it('sends a take again with the same key after a lost answer', async () => {
    let answered = false
    const server = api(nothing, {
      [`POST ${ADVANCES}`]: () => {
        if (answered) return json(201, fifty())
        answered = true
        return Promise.reject(new TypeError('Failed to fetch'))
      },
    })
    await openOrder()
    const dialog = await takeFromCreate()
    amount(dialog, '50')
    fireEvent.click(within(dialog).getByRole('button', { name: 'Yadda saxla' }))
    await within(dialog).findByRole('alert')
    await waitFor(() => expect(within(dialog).getByRole('button', { name: 'Yadda saxla' }).hasAttribute('disabled')).toBe(false))
    fireEvent.click(within(dialog).getByRole('button', { name: 'Yadda saxla' }))
    await waitFor(() => expect(screen.queryByRole('dialog')).toBeNull())
    const [first, second] = server.sent('POST', ADVANCES)
    expect(second.key).toBe(first.key)
  })

  it('keeps the window and says the answer was lost when the server stops answering', async () => {
    let down = false
    const unreachable = () => Promise.reject(new TypeError('Failed to fetch'))
    api(nothing, {
      [`GET ${ADVANCES}`]: () => (down ? unreachable() : json(200, nothing())),
      [`POST ${ADVANCES}`]: () => {
        down = true
        return unreachable()
      },
    })
    await openOrder()
    const dialog = await takeFromCreate()
    amount(dialog, '50')
    fireEvent.click(within(dialog).getByRole('button', { name: az['form.action.save'] }))
    // Both reads of the figures fail: the window's and the order's.
    // (The order's own message is behind the window, so it is looked for among the hidden too.)
    await screen.findByRole('button', { name: az['journal.retry'], hidden: true })
    expect(screen.getByRole('dialog')).toBe(dialog)
    within(dialog).getByRole('alert')
  })

  it('reverses an entry with a reason only: the date is today and cannot be typed', async () => {
    const server = api(fifty, {
      'POST /api/payments/advances/a-1/reverse': () => json(200, nothing()),
    })
    await openOrder()
    fireEvent.click(within(await panel()).getByRole('button', { name: az['journal.action.reverse'] }))
    const dialog = await screen.findByRole('dialog', { name: az['journal.reverse.titlePayment'] })
    await dated(dialog)
    const date = dialog.querySelector<HTMLInputElement>('input[type="date"]')!
    expect(date.readOnly).toBe(true)
    // Today, not the entry's own date.
    expect(date.value).toBe(new Date().toISOString().slice(0, 10))
    fireEvent.change(within(dialog).getByRole('textbox', { name: az['journal.reverse.reason'] }), { target: { value: 'səhv məbləğ' } })
    fireEvent.click(within(dialog).getByRole('button', { name: new RegExp(`^${az['journal.action.reverse']}`) }))
    await waitFor(() => expect(screen.queryByRole('dialog')).toBeNull())
    const [sent] = server.sent('POST', '/api/payments/advances/a-1/reverse')
    expect(sent.body).toEqual({ reason: 'səhv məbləğ' })
    expect(sent.key).toBeTruthy()
  })

  it('says the money could not be read, and reads it again when asked', async () => {
    let fail = true
    api(fifty, {
      [`GET ${ADVANCES}`]: () => (fail ? json(500, { title: 'Broken.' }) : json(200, fifty())),
    })
    await openOrder()
    const retry = await screen.findByRole('button', { name: az['journal.retry'] })
    fail = false
    fireEvent.click(retry)
    await panel()
  })

  it('offers the payment receipt while the whole order is on a draft invoice, and no second invoice', async () => {
    const onDraft = order({
      status: 'invoiced',
      invoiceId: 'i-1',
      invoices: [{ id: 'i-1', number: null, issueDate: '2026-12-06', warehouseId: 'w-1', status: 'draft', markedForDeletion: false }],
    })
    api(() => money('0', '20.00'), { [`GET ${ORDERS}/o-1`]: () => json(200, onDraft) })
    await openOrder()
    await openCreate()
    await screen.findByRole('menuitem', { name: az['payment.title'] })
    expect(screen.queryByRole('menuitem', { name: 'Satış qaiməsi' })).toBeNull()
  })

  it('reads the money again when a reverse window with a lost answer is closed', async () => {
    let reversed = false
    api(() => (reversed ? money('0', '133.33', [row({ reversedById: 'u-1' })]) : fifty()), {
      'POST /api/payments/advances/a-1/reverse': () => {
        reversed = true
        return Promise.reject(new TypeError('Failed to fetch'))
      },
    })
    await openOrder()
    fireEvent.click(within(await panel()).getByRole('button', { name: az['journal.action.reverse'] }))
    const dialog = await screen.findByRole('dialog', { name: az['journal.reverse.titlePayment'] })
    await dated(dialog)
    fireEvent.change(within(dialog).getByRole('textbox', { name: az['journal.reverse.reason'] }), { target: { value: 'səhv' } })
    fireEvent.click(within(dialog).getByRole('button', { name: new RegExp(`^${az['journal.action.reverse']}`) }))
    await within(dialog).findByRole('alert')
    fireEvent.keyDown(dialog, { key: 'Escape' })
    await waitFor(() => expect(screen.queryByRole('dialog')).toBeNull())
    await waitFor(() => expect(box('Miqdar 1').disabled).toBe(false))
  })

  it('reads the money again when a save is refused because money was taken meanwhile', async () => {
    let taken = false
    api(() => (taken ? fifty() : nothing()), {
      [`PUT ${ORDERS}/o-1`]: () => {
        taken = true
        return json(409, { title: 'Money is held.', code: 'sales.order_money_held' })
      },
    })
    await openOrder()
    await waitFor(() => expect(box('Miqdar 1').disabled).toBe(false))
    fireEvent.change(box('Miqdar 1'), { target: { value: '3' } })
    fireEvent.click(button('Yadda saxla'))
    await panel()
    expect(box('Miqdar 1').disabled).toBe(true)
  })

  it('asks to save the order before money is moved on a changed one', async () => {
    api(() => money('0', '133.33', [row({ id: 'a-2', kind: 'refund', amount: '-50.00' }), row()]))
    await openOrder()
    const region = await panel()
    fireEvent.change(box('Miqdar 1'), { target: { value: '3' } })
    expect(off(within(region).getByRole('button', { name: az['payment.title'] }))).toBe(true)
  })

  const used = () => money('30.00', '83.33', [row()], [application()])
  const soldApi = (read: () => object, answers: Answers = {}, sold = soldPart()) =>
    api(read, { [`GET ${ORDERS}/o-1`]: () => json(200, sold), ...answers })
  const entries = (region: HTMLElement) => [...region.querySelectorAll('tbody tr')].map(text)

  it('lists a use of the money on an invoice between the rows, as money going out', async () => {
    const later = row({ id: 'a-2', amount: '5.00', createdAt: '2026-12-22T09:00:00+00:00' })
    soldApi(() => money('35.00', '83.33', [later, row()], [application()]))
    await openOrder()
    const rows = entries(await panel())
    expect(rows).toHaveLength(3)
    expect(rows[1]).toContain(az['order.money.used'].replace('{invoice}', 'SQ-000041').replace(/\s/g, ''))
    expect(rows[1]).toMatch(/[-−]\D*20,00/)
    expect(rows[2]).toContain('5,00')
  })

  it('takes a use back with a reason only, and an Idempotency-Key', async () => {
    let takenBack = false
    const back = application({ id: 'u-2', amount: '-20.00', reversesId: 'u-1', createdAt: '2026-12-22T09:00:00+00:00' })
    const server = soldApi(() => (takenBack ? money('50.00', '83.33', [row()], [application({ reversedById: 'u-2' }), back]) : used()), {
      'POST /api/payments/advance-applications/u-1/reverse': () => {
        takenBack = true
        return json(201, back)
      },
    })
    await openOrder()
    await panel()
    fireEvent.click(button(az['order.money.takeBack']))
    const dialog = await screen.findByRole('dialog', { name: az['order.money.takeBack.title'] })
    expect(dialog.querySelector('input[type="date"]')).toBeNull()
    within(dialog).getByText(az['order.money.takeBack.note'])
    expect(text(dialog)).toContain('SQ-000041')
    fireEvent.click(within(dialog).getByRole('button', { name: new RegExp(`^${az['order.money.takeBack']}`) }))
    within(dialog).getByRole('alert')
    expect(server.sent('POST', '/api/payments/advance-applications/u-1/reverse')).toHaveLength(0)

    fireEvent.change(within(dialog).getByRole('textbox', { name: az['journal.reverse.reason'] }), { target: { value: 'səhv' } })
    fireEvent.click(within(dialog).getByRole('button', { name: new RegExp(`^${az['order.money.takeBack']}`) }))

    await waitFor(() => expect(screen.queryByRole('dialog')).toBeNull())
    await screen.findByText(az['order.money.takeBack.done'])
    const [sent] = server.sent('POST', '/api/payments/advance-applications/u-1/reverse')
    expect(sent.body).toEqual({ reason: 'səhv' })
    expect(sent.key).toBeTruthy()
    await waitFor(async () => expect(entries(await panel())).toHaveLength(3))
    expect(entries(await panel())[2]).toContain(az['order.money.takenBack'].replace('{invoice}', 'SQ-000041').replace(/\s/g, ''))
    expect(screen.queryByRole('button', { name: az['order.money.takeBack'] })).toBeNull()
  })

  it('says why a use cannot be taken back, and keeps the window', async () => {
    soldApi(used, {
      'POST /api/payments/advance-applications/u-1/reverse': () => json(409, { code: 'payments.undo_refund_first' }),
    })
    await openOrder()
    await panel()
    fireEvent.click(button(az['order.money.takeBack']))
    const dialog = await screen.findByRole('dialog', { name: az['order.money.takeBack.title'] })
    fireEvent.change(within(dialog).getByRole('textbox', { name: az['journal.reverse.reason'] }), { target: { value: 'səhv' } })
    fireEvent.click(within(dialog).getByRole('button', { name: new RegExp(`^${az['order.money.takeBack']}`) }))
    await waitFor(() => expect(within(dialog).getByRole('alert').textContent).toContain(az['refusal.payments.undo_refund_first']))
  })

  it('offers no Take back without payments.reverse', async () => {
    auth.permissions = EVERY_RIGHT.filter((right) => right !== 'payments.reverse')
    soldApi(used)
    await openOrder()
    expect(entries(await panel())).toHaveLength(2)
    expect(screen.queryByRole('button', { name: az['order.money.takeBack'] })).toBeNull()
  })

  it('reads the order again for the number of an invoice posted after the order was opened', async () => {
    let reads = 0
    api(used, { [`GET ${ORDERS}/o-1`]: () => json(200, soldPart(++reads === 1 ? null : 'SQ-000041')) })
    await openOrder()
    await waitFor(async () => expect(entries(await panel())[1]).toContain('SQ-000041'))
  })

  it('shows a dash for an invoice whose number the member may not see', async () => {
    soldApi(used, {}, order({ invoices: [] }))
    await openOrder()
    expect(entries(await panel())[1]).toContain(az['order.money.used'].replace('{invoice}', '—').replace(/\s/g, ''))
  })
})
