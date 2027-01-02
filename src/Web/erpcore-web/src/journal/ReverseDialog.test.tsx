import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react'
import { IntlProvider } from 'react-intl'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import az from '../locales/az.json'
import { PaymentsJournal } from './RegisterJournals'

vi.setConfig({ testTimeout: 15_000 })

const session = { permissions: ['payments.read', 'payments.reverse'] as string[] }
/** The customer of the one invoice; `r-1` is a shop's retail buyer. */
const invoice = { customerId: 'c-1' }
vi.mock('../auth/AuthProvider', () => ({ useAuth: () => ({ user: { userId: 'u-me', permissions: session.permissions } }) }))

const TODAY = '2026-12-24'
const json = (body: unknown, status = 200) =>
  new Response(JSON.stringify(body), { status, headers: { 'Content-Type': 'application/json' } })

const row = (id: string, extra: object = {}) => ({
  id,
  invoiceId: 'i-1',
  paymentDate: '2026-12-22',
  method: 'cash',
  amount: '450.00',
  currency: 'AZN',
  kind: 'payment',
  ...extra,
})

type Sent = { path: string; body: unknown; key: string | null }

/** The payments list, the company's date and one invoice; `reverse` answers each undo. */
function api(rows: object[], reverse: (attempt: number) => Response = () => json(row('p-undo'), 201)) {
  const sent: Sent[] = []
  const list = [...rows]
  let reads = 0
  let sums = 0
  vi.stubGlobal(
    'fetch',
    vi.fn(async (input: RequestInfo | URL, init?: RequestInit) => {
      const url = new URL(String(input), 'http://localhost')
      if (init?.method === 'POST' && url.pathname.endsWith('/reverse')) {
        const headers = new Headers(init.headers)
        sent.push({ path: url.pathname, body: JSON.parse(String(init.body)), key: headers.get('Idempotency-Key') })
        const answer = reverse(sent.length)
        if (answer.status === 201) {
          const id = url.pathname.split('/').at(-2)
          const original = list.find((r) => (r as { id: string }).id === id) as ReturnType<typeof row>
          const undo = (await answer.clone().json()) as { id: string }
          list.unshift({ ...original, id: undo.id, amount: `-${original.amount}`, reversesId: id, reason: 'Səhv məbləğ' })
          list[list.indexOf(original)] = { ...original, reversedById: undo.id }
        }
        return answer
      }
      if (url.pathname === '/api/payments/payments') {
        reads++
        // Pages as the server cuts them: the mark is where the next one starts.
        const limit = Number(url.searchParams.get('limit') ?? list.length)
        const start = Number(url.searchParams.get('cursor') ?? 0)
        const headers: Record<string, string> = { 'Content-Type': 'application/json' }
        if (start + limit < list.length) headers['Next-Cursor'] = String(start + limit)
        return new Response(JSON.stringify(list.slice(start, start + limit)), { status: 200, headers })
      }
      if (url.pathname.endsWith('/take')) return json({ customerName: null, amount: '0', stillOwed: null, documents: [] })
      if (url.pathname === '/api/identity/company/calendar') return json({ today: TODAY })
      if (url.pathname === '/api/sales/invoices/i-1')
        return json({ id: 'i-1', number: 'FV/2026/0012', customerName: 'Alıcı', customerId: invoice.customerId })
      if (url.pathname === '/api/parties/retail-buyers')
        return json([{ id: 'r-1', name: 'Pərakəndə alıcı, Nizami', warehouseId: 'w-1', offered: true }])
      if (url.pathname === '/api/payments/receivables/i-1') return json({ invoiceId: 'i-1', outstanding: '30.00', currency: 'AZN' })
      if (url.pathname === '/api/payments/payments/totals') sums++
      return json([])
    }),
  )
  return { sent, reads: () => reads, sums: () => sums }
}

const show = () =>
  render(
    <IntlProvider locale="az" messages={az} defaultLocale="en">
      <PaymentsJournal userId="u-me" />
    </IntlProvider>,
  )

const bodyRows = () => Array.from(document.querySelectorAll<HTMLTableRowElement>('tbody tr'))
const rows = async (count: number) => {
  await waitFor(() => expect(bodyRows()).toHaveLength(count))
  return bodyRows()
}
/** The button names what it takes back: a payment, or, for money given back, neither. */
const UNDO = new RegExp(`^(${az['journal.action.reverse']}|${az['journal.action.cancelRecord']})$`)
const undoButton = () => screen.getByRole('button', { name: UNDO })
const off = (element: HTMLElement) => element.getAttribute('aria-disabled') === 'true'
const why = () => document.getElementById(undoButton().getAttribute('aria-describedby') ?? '')?.textContent

async function open(index = 0, count = 1) {
  fireEvent.click((await rows(count))[index])
  fireEvent.click(undoButton())
  return screen.findByRole('dialog')
}
const dateOf = (dialog: HTMLElement) => within(dialog).getByLabelText<HTMLInputElement>(az['journal.reverse.date'])
const reasonOf = (dialog: HTMLElement) => within(dialog).getByLabelText<HTMLInputElement>(az['journal.reverse.reason'])
const submit = (dialog: HTMLElement) =>
  fireEvent.click(within(dialog).getByRole('button', { name: UNDO }))
async function fill(dialog: HTMLElement, reason = 'Səhv məbləğ') {
  await waitFor(() => expect(dateOf(dialog).value).not.toBe(''))
  fireEvent.change(reasonOf(dialog), { target: { value: reason } })
}
const problem = (status: number, code: string) => json({ title: 'Refused', code }, status)

beforeEach(() => {
  session.permissions = ['payments.read', 'payments.reverse']
  invoice.customerId = 'c-1'
})
afterEach(() => {
  cleanup()
  vi.unstubAllGlobals()
})

describe('the receipt of a payment in the list (ERPCO-772)', () => {
  const receiptButton = () => screen.getByRole('button', { name: az['print.receipt.action'] })
  const reason = () => document.getElementById(receiptButton().getAttribute('aria-describedby') ?? '')?.textContent

  it('prints for a member who may only read, with the hour what is left was read at', async () => {
    session.permissions = ['payments.read']
    const printed = vi.fn()
    vi.stubGlobal('print', printed)
    api([row('p-1', { createdAt: '2026-12-22T08:00:00Z' })])
    show()
    const [line] = await rows(1)
    expect(off(receiptButton())).toBe(true)
    expect(reason()).toBe(az['journal.reason.select'])

    fireEvent.click(line)
    fireEvent.click(receiptButton())
    await waitFor(() => expect(printed).toHaveBeenCalledTimes(1))
    const copies = [...document.querySelectorAll('.print-copy')].map((copy) => copy.textContent)
    expect(copies).toHaveLength(2)
    expect(copies[0]).toContain('FV/2026/0012')
    expect(copies[0]).toMatch(/Qalıq borc.*30,00.*\(\d\d\.\d\d\.\d{4}/)

    // A second press reads and prints anew.
    fireEvent(window, new Event('afterprint'))
    expect(document.querySelector('.print-sheet')).toBeNull()
    fireEvent.click(receiptButton())
    await waitFor(() => expect(printed).toHaveBeenCalledTimes(2))
  })

  it.each([
    ['an undone payment', { reversedById: 'p-2' }],
    ['an undo', { reversesId: 'p-0', amount: '-450.00', kind: 'payment_undo' }],
    ['money given back', { kind: 'refund', amount: '-450.00' }],
  ])('is not offered for %s, and says why', async (_, extra) => {
    api([row('p-1', extra)])
    show()
    fireEvent.click((await rows(1))[0])

    expect(off(receiptButton())).toBe(true)
    expect(reason()).toBe(az['print.receipt.none'])
  })
})

describe('undo of a payment recorded by mistake (GH #95)', () => {
  it('has no button for a member who may not undo', async () => {
    session.permissions = ['payments.read', 'payments.write']
    api([row('p-1')])
    show()
    fireEvent.click((await rows(1))[0])

    expect(screen.queryByRole('button', { name: az['journal.action.reverse'] })).toBeNull()
  })

  it('asks for a row first, then sends the date and the reason and marks both rows', async () => {
    const server = api([row('p-1')])
    show()
    await rows(1)
    expect(off(undoButton())).toBe(true)
    expect(why()).toBe(az['journal.reason.select'])

    const dialog = await open()
    expect(dialog.textContent).toContain(az['journal.reverse.titlePayment'])
    await waitFor(() => expect(dialog.textContent).toContain('FV/2026/0012'))
    await fill(dialog, '  Səhv məbləğ  ')
    // The company's today, not the device's.
    expect(dateOf(dialog).value).toBe(TODAY)
    submit(dialog)

    await screen.findByText(az['journal.reverse.done'])
    expect(screen.queryByRole('dialog')).toBeNull()
    // The totals under the list are read anew with the rows (ERPCO-951).
    await waitFor(() => expect(server.sums()).toBe(2))
    expect(server.sent).toEqual([
      { path: '/api/payments/payments/p-1/reverse', body: { date: TODAY, reason: 'Səhv məbləğ' }, key: expect.any(String) },
    ])
    const [undo, original] = await rows(2)
    expect(undo.textContent).toContain(az['journal.entry.reversal'] + 'Səhv məbləğ')
    expect(original.textContent).toContain(az['journal.entry.payment'] + az['journal.entry.reversed'])
    // The new row is the current one, and it cannot be undone itself.
    expect(undo.getAttribute('aria-current')).toBe('true')
    expect(why()).toBe(az['refusal.payments.not_reversible'])
    fireEvent.click(original)
    expect(why()).toBe(az['refusal.payments.already_reversed'])
    expect(screen.queryByText(az['journal.reverse.done'])).toBeNull()
  })

  it('after an undo on a later page starts again at the newest rows, on the undo', async () => {
    api(Array.from({ length: 51 }, (_, n) => row(`p-${n}`)))
    show()
    await rows(50)
    fireEvent.click(screen.getByRole('button', { name: az['records.pager.next'] }))
    const dialog = await open()
    await fill(dialog)
    submit(dialog)

    await screen.findByText(az['journal.reverse.done'])
    const [undo] = await rows(50)
    expect(undo.getAttribute('aria-current')).toBe('true')
    expect(undo.textContent).toContain(az['journal.entry.reversal'])
  })

  it.each([
    ['a payment', { kind: 'payment' }, az['journal.action.reverse']],
    ['money given back', { kind: 'refund', amount: '-59.00' }, az['journal.action.cancelRecord']],
  ])('names the button of %s after what it takes back, and the way out differently', async (_, extra, name) => {
    api([row('x-1', extra)])
    show()
    const dialog = await open()
    expect(undoButton().textContent).toContain(name)
    expect(within(dialog).getByRole('button', { name })).toBeTruthy()
    expect(within(dialog).getByRole('button', { name: az['form.close'] })).toBeTruthy()
    // "Ləğv et" is what a refund's button does, so no second button may read it.
    expect(within(dialog).queryAllByRole('button', { name: az['journal.confirm.cancel'] })).toHaveLength(name === az['journal.confirm.cancel'] ? 1 : 0)
  })

  it('takes money given back to the refunds route and shows the amount without its minus', async () => {
    const server = api([row('r-1', { kind: 'refund', amount: '-59.00' })])
    show()
    const dialog = await open()

    expect(dialog.textContent).toContain(az['journal.reverse.titleRefund'])
    expect(dialog.textContent).toContain(az['journal.reverse.amountReturned'])
    expect(dialog.querySelector('.dialog-summary-total dd')!.textContent).not.toMatch(/[-−]/)
    expect(dialog.textContent).not.toContain(az['journal.reverse.hintPayment'])
    expect(dialog.textContent).toContain(az['journal.reverse.ledgerNote'])
    await fill(dialog)
    submit(dialog)

    await screen.findByText(az['journal.reverse.done'])
    expect(server.sent[0].path).toBe('/api/payments/refunds/r-1/reverse')
    expect(server.sent[0].key).toBeTruthy()
  })

  it('does not send the cashier to an invoice for money on an old debt, which has none', async () => {
    const server = api([row('p-1', { invoiceId: null, openingDebtId: 'd-1', oldNumber: '1C-77', customerName: 'Alıcı' })])
    show()
    const dialog = await open()

    expect(dialog.textContent).toContain(az['journal.reverse.titlePayment'])
    expect(dialog.textContent).toContain(az['journal.reverse.hintRefund'])
    expect(dialog.textContent).not.toContain(az['journal.reverse.hintPayment'])
    await fill(dialog)
    submit(dialog)

    await screen.findByText(az['journal.reverse.done'])
    expect(server.sent[0].path).toBe('/api/payments/payments/p-1/reverse')
  })

  it('sends money given back from an old advance to the route of advances, with the reason and no date', async () => {
    const ofAdvance = { kind: 'advance_refund', amount: '-80.00', invoiceId: null, openingAdvanceId: 'oa-1', oldNumber: 'AV-17', customerName: 'Sahil Market' }
    const server = api([row('b-1', { ...ofAdvance, paymentDate: '2025-12-28' })])
    show()
    const dialog = await open()

    expect(dialog.textContent).toContain(az['journal.reverse.titleRefund'])
    expect(dialog.textContent).toContain(az['journal.oldAdvance'].replace('{number}', 'AV-17'))
    expect(dialog.textContent).toContain(az['journal.reverse.hintRefund'])
    await waitFor(() => expect(dateOf(dialog).value).toBe(TODAY))
    expect(dateOf(dialog).readOnly).toBe(true)
    fireEvent.change(reasonOf(dialog), { target: { value: 'Səhv məbləğ' } })
    submit(dialog)

    await screen.findByText(az['journal.reverse.done'])
    expect(server.sent).toEqual([
      { path: '/api/payments/advances/b-1/reverse', body: { reason: 'Səhv məbləğ' }, key: expect.any(String) },
    ])
  })

  it.each([
    ['advance', '80.00', 'journal.reverse.titlePayment', 'order.money.reverseHint'],
    ['advance_refund', '-80.00', 'journal.reverse.titleRefund', 'journal.reverse.hintRefund'],
  ] as const)("sends an order's %s to its own route, with the reason and no date", async (kind, amount, title, hint) => {
    const ofOrder = { kind, amount, invoiceId: null, orderId: 'o-1', orderNumber: 'ZAM/2026/0006', customerId: 'c-1' }
    // An undo of an order's money is dated today, so an earlier year needs no warning.
    const server = api([row('a-1', { ...ofOrder, paymentDate: '2025-12-28' })])
    show()
    const dialog = await open()

    expect(dialog.textContent).toContain(az[title])
    expect(dialog.textContent).toContain('Sifariş ZAM/2026/0006')
    expect(dialog.textContent).toContain(az[hint])
    expect(dialog.textContent).not.toContain(az['journal.reverse.earlierYear'])
    await waitFor(() => expect(dateOf(dialog).value).toBe(TODAY))
    expect(dateOf(dialog).readOnly).toBe(true)
    fireEvent.change(reasonOf(dialog), { target: { value: 'Səhv məbləğ' } })
    submit(dialog)

    await screen.findByText(az['journal.reverse.done'])
    expect(server.sent).toEqual([
      { path: '/api/payments/advances/a-1/reverse', body: { reason: 'Səhv məbləğ' }, key: expect.any(String) },
    ])
    expect((await rows(2))[0].getAttribute('aria-current')).toBe('true')
  })

  it("offers the record's own date when it is after today", async () => {
    api([row('p-1', { paymentDate: '2026-12-30' })])
    show()
    const dialog = await open()

    await waitFor(() => expect(dateOf(dialog).value).toBe('2026-12-30'))
  })

  it('says what is missing at both fields and sends nothing', async () => {
    const server = api([row('p-1')])
    show()
    const dialog = await open()
    await waitFor(() => expect(dateOf(dialog).value).toBe(TODAY))
    fireEvent.change(dateOf(dialog), { target: { value: '' } })
    fireEvent.change(reasonOf(dialog), { target: { value: '   ' } })
    submit(dialog)

    expect(within(dialog).getByText(az['refusal.payments.date_invalid'])).toBeTruthy()
    expect(within(dialog).getByText(az['refusal.payments.reason_invalid'])).toBeTruthy()
    expect(dateOf(dialog).getAttribute('aria-invalid')).toBe('true')
    expect(reasonOf(dialog).getAttribute('aria-invalid')).toBe('true')
    expect(server.sent).toHaveLength(0)
  })

  it('puts a refused date at the date and keeps the dialog for another try under a new key', async () => {
    const server = api([row('p-1')], () => problem(400, 'payments.reverse_date_early'))
    show()
    const dialog = await open()
    await fill(dialog)
    submit(dialog)

    const text = await within(dialog).findByText(new RegExp(az['refusal.payments.reverse_date_early']))
    expect(text.id).toBe('reverse-date-error')
    submit(dialog)
    await waitFor(() => expect(server.sent).toHaveLength(2))
    expect(server.sent[1].key).not.toBe(server.sent[0].key)
  })

  it('puts a closed period at the date, with the day the books are closed to', async () => {
    api([row('p-1')], () => json({ title: 'Refused', code: 'identity.period_closed', closedUntil: '2026-01-31' }, 400))
    show()
    const dialog = await open()
    await fill(dialog)
    submit(dialog)

    const text = await within(dialog).findByText(/Dövr 31\.01\.2026 tarixinədək bağlıdır/)
    expect(text.id).toBe('reverse-date-error')
    expect(dateOf(dialog).getAttribute('aria-invalid')).toBe('true')
  })

  it('repeats an undo whose answer was lost under the same key, also from a reopened dialog', async () => {
    const server = api([row('p-1')], (attempt) => (attempt === 1 ? json({ title: 'Down' }, 500) : json(row('p-undo'), 201)))
    show()
    let dialog = await open()
    await fill(dialog)
    submit(dialog)
    await within(dialog).findByRole('alert')
    fireEvent.keyDown(dialog, { key: 'Escape' })
    await waitFor(() => expect(screen.queryByRole('dialog')).toBeNull())

    // Closing reads the list again; Undo is off until the row is back.
    await waitFor(() => expect(off(undoButton())).toBe(false))
    fireEvent.click(undoButton())
    dialog = await screen.findByRole('dialog')
    await fill(dialog)
    submit(dialog)

    await screen.findByText(az['journal.reverse.done'])
    expect(server.sent[1].key).toBe(server.sent[0].key)
  })

  it('says it is not known when no answer came, not the browser text, and reads the list again on close', async () => {
    const server = api([row('p-1')], () => {
      throw new TypeError('Failed to fetch')
    })
    show()
    const dialog = await open()
    await fill(dialog)
    submit(dialog)

    const said = (await within(dialog).findByRole('alert')).textContent
    expect(said).toContain(az['lost.unknown'])
    expect(said).toContain(az['lost.checkList'])
    expect(said).not.toContain('Failed to fetch')
    // Pressing again is safe (the same key), so the button stays on.
    expect(within(dialog).getByRole('button', { name: az['journal.action.reverse'] })).toHaveProperty('disabled', false)
    const before = server.reads()
    fireEvent.click(within(dialog).getByRole('button', { name: az['form.close'] }))
    await waitFor(() => expect(server.reads()).toBe(before + 1))
  })

  it('stops after "already undone" and reads the list again on close', async () => {
    const server = api([row('p-1')], () => problem(409, 'payments.already_reversed'))
    show()
    const dialog = await open()
    await fill(dialog)
    submit(dialog)

    await within(dialog).findByText(new RegExp(az['refusal.payments.already_reversed']))
    expect(within(dialog).getByRole('button', { name: az['journal.action.reverse'] })).toHaveProperty('disabled', true)
    const before = server.reads()
    const summed = server.sums()
    fireEvent.click(within(dialog).getByRole('button', { name: az['form.close'] }))
    await waitFor(() => expect(server.reads()).toBe(before + 1))
    await waitFor(() => expect(server.sums()).toBe(summed + 1))
  })

  it('warns about a payment from an earlier year, and only about that', async () => {
    api([row('p-old', { paymentDate: '2025-12-28' }), row('p-new')])
    show()
    let dialog = await open(0, 2)
    await within(dialog).findByText(az['journal.reverse.earlierYear'])
    fireEvent.keyDown(dialog, { key: 'Escape' })
    await waitFor(() => expect(screen.queryByRole('dialog')).toBeNull())

    fireEvent.click(bodyRows()[1])
    fireEvent.click(undoButton())
    dialog = await screen.findByRole('dialog')
    await waitFor(() => expect(dateOf(dialog).value).toBe(TODAY))
    expect(within(dialog).queryByText(az['journal.reverse.earlierYear'])).toBeNull()
  })
})

describe('undo of the money of a retail sale (ERPCO-512)', () => {
  beforeEach(() => {
    session.permissions = ['payments.read', 'payments.reverse', 'parties.read']
  })

  it('warns that the invoice will be unpaid', async () => {
    invoice.customerId = 'r-1'
    api([row('p-1')])
    show()
    const dialog = await open()

    expect(await within(dialog).findByText(az['retail.undo.warning'])).toBeTruthy()
  })

  it.each([
    ['a named customer’s payment', 'c-1', {}],
    ['money given back to a retail buyer', 'r-1', { kind: 'refund', amount: '-450.00' }],
  ])('does not warn for %s', async (_, customerId, extra) => {
    invoice.customerId = customerId
    api([row('p-1', extra)])
    show()
    await screen.findAllByText('FV/2026/0012')
    const dialog = await open()

    await waitFor(() => expect(dialog.textContent).toContain('FV/2026/0012'))
    expect(within(dialog).queryByText(az['retail.undo.warning'])).toBeNull()
  })
})
