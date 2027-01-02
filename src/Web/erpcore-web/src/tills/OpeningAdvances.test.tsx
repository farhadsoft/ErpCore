import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react'
import { IntlProvider } from 'react-intl'
import { afterEach, describe, expect, it, vi } from 'vitest'
import { json, refusal } from '../expenses/testing'
import az from '../locales/az.json'
import { OpeningMoney } from './OpeningMoney'
import { advance, serveTills } from './testing'

vi.setConfig({ testTimeout: 15_000 })
const session = vi.hoisted(() => ({ permissions: [] as string[] }))
vi.mock('../auth/AuthProvider', () => ({ useAuth: () => ({ user: { userId: 'u-me', permissions: session.permissions } }) }))
// The customer picker is tested with the pickers: here a box that takes the id stands for it.
vi.mock('../documents/ReferenceSelect', () => ({
  ReferenceSelect: ({ ariaLabel, value, onChange }: { ariaLabel: string; value: string; onChange: (id: string, label: string) => void }) => (
    <input aria-label={ariaLabel} value={value} onChange={(event) => onChange(event.target.value, event.target.value)} />
  ),
}))

afterEach(() => {
  cleanup()
  vi.unstubAllGlobals()
})

const open = (...permissions: string[]) => {
  session.permissions = ['payments.out', ...permissions]
  render(
    <IntlProvider locale="az" messages={az} defaultLocale="en">
      <OpeningMoney />
    </IntlProvider>,
  )
}
const openings = () => ({ startDate: '2026-12-01', currency: 'AZN', rows: [] })
const block = () => screen.findByRole('region', { name: az['opening.advance.title'] })
const box = (group: HTMLElement, label: string, line = 1) => within(group).getByLabelText(`${label}, ${line}`)
const save = (group: HTMLElement) =>
  fireEvent.click(within(group).getByRole('button', { name: new RegExp(`^${az['form.action.save']}`) }))

/** The lines to fill, which open on a press. */
async function entry() {
  fireEvent.click(await within(await block()).findByRole('button', { name: az['opening.advance.add'] }))
  return screen.findByRole('group', { name: az['opening.advance.new'] })
}
function fill(group: HTMLElement, line: number, values: { customer: string; number?: string; date?: string; amount: string }) {
  fireEvent.change(box(group, az['form.field.customer'], line), { target: { value: values.customer } })
  if (values.number) fireEvent.change(box(group, az['opening.debt.number'], line), { target: { value: values.number } })
  if (values.date) fireEvent.change(box(group, az['opening.debt.documentDate'], line), { target: { value: values.date } })
  fireEvent.change(box(group, az['opening.advance.amount'], line), { target: { value: values.amount } })
}

describe('the old advances of customers', () => {
  it('sends the filled lines at once, and leaves out a number or date the old books do not have', async () => {
    const { sent } = serveTills({ openings, answer: () => json({ rows: [] }, 201) })
    open('payments.read', 'payments.opening')
    const group = await entry()
    expect(within(group).queryByLabelText(`${az['opening.debt.dueDate']}, 1`)).toBeNull()
    fill(group, 1, { customer: 'c-1', number: ' AV-17 ', date: '2026-11-29', amount: '240,50' })
    fireEvent.click(within(group).getByRole('button', { name: az['opening.advance.add'] }))
    fill(group, 2, { customer: 'c-2', amount: '320' })
    save(group)

    await screen.findByText(az['form.saved'])
    expect(sent.map(({ method, path, body }) => [method, path, body])).toEqual([
      [
        'POST',
        '/api/payments/opening-advances',
        {
          lines: [
            { customerId: 'c-1', number: 'AV-17', documentDate: '2026-11-29', amount: '240.50' },
            { customerId: 'c-2', amount: '320' },
          ],
        },
      ],
    ])
  })

  it('sends nothing while a typed date is not before the start date', async () => {
    const { sent } = serveTills({ openings })
    open('payments.read', 'payments.opening')
    const group = await entry()
    fill(group, 1, { customer: 'c-1', date: '2026-12-01', amount: '5' })
    save(group)

    const alert = await within(group).findByRole('alert')
    expect(within(alert).getAllByRole('listitem')).toHaveLength(1)
    expect(box(group, az['opening.debt.documentDate']).getAttribute('aria-invalid')).toBe('true')
    expect(sent).toHaveLength(0)
  })

  it('does not take a date typed by half for one left out', async () => {
    const { sent } = serveTills({ openings })
    open('payments.read', 'payments.opening')
    const group = await entry()
    fill(group, 1, { customer: 'c-1', amount: '5' })
    const date = box(group, az['opening.debt.documentDate'])
    Object.defineProperty(date, 'validity', { value: { badInput: true } })
    fireEvent.keyUp(date)
    save(group)

    expect(await within(group).findByRole('alert')).toBeTruthy()
    expect(date.getAttribute('aria-invalid')).toBe('true')
    expect(sent).toHaveLength(0)
  })

  it('offers to take an advance back once the journal has it, without the screen being opened again', async () => {
    let looks = 0
    serveTills({ openings, advances: () => [advance('a-1', { books: looks++ ? 'posted' : 'pending' })] })
    open('payments.read', 'payments.opening')

    expect(await within(await block()).findByText(az['expense.books.pending'])).toBeTruthy()
    expect(await screen.findByRole('button', { name: new RegExp(`^${az['journal.action.cancelRecord']}: Sahil`) }, { timeout: 3000 })).toBeTruthy()
  })

  it('marks every line the server refused, apart from the lines for debts that stand open on the same screen', async () => {
    const lineFaults = [
      { line: 1, field: 'number', code: 'payments.opening_advance_duplicate' },
      { line: 2, field: 'customerId', code: 'payments.retail_buyer_no_advance', customerName: 'Mağaza' },
    ]
    serveTills({
      openings,
      answer: () =>
        json({ title: lineFaults[0].code, status: 409, code: lineFaults[0].code, line: 1, errors: { '/lines/0/number': ['x'] }, lineFaults }, 409),
    })
    open('payments.read', 'payments.opening')
    const debts = await screen.findByRole('group', { name: az['opening.debt.new'] })
    save(debts)
    await within(debts).findByRole('alert')
    const group = await entry()
    fill(group, 1, { customer: 'c-1', number: 'AV-1', amount: '5' })
    fireEvent.click(within(group).getByRole('button', { name: az['opening.advance.add'] }))
    fill(group, 2, { customer: 'c-2', amount: '6' })
    save(group)

    const [number, buyer] = within(await within(group).findByRole('alert')).getAllByRole('listitem')
    expect(number.textContent).toContain('Sətir 1: c-1, AV-1')
    expect(number.textContent).toContain(az['refusal.payments.opening_advance_duplicate'])
    expect(buyer.textContent).toContain('Sətir 2: c-2')
    expect(buyer.textContent).toContain(az['refusalFacts.payments.retail_buyer_no_advance'].replace('{name}', 'Mağaza'))
    const field = box(group, az['opening.debt.number'])
    await waitFor(() => expect(document.activeElement).toBe(field))
    // The words under a field are its own: no two elements of the screen share an id.
    expect(group.contains(document.getElementById(field.getAttribute('aria-describedby')!))).toBe(true)
    const ids = Array.from(document.querySelectorAll('[id]'), (element) => element.id)
    expect(ids).toEqual([...new Set(ids)])
  })

  it('says a closed period in the words of an advance', async () => {
    serveTills({ openings, answer: () => refusal('identity.period_closed', 400) })
    open('payments.read', 'payments.opening')
    const group = await entry()
    fill(group, 1, { customer: 'c-1', amount: '5' })
    save(group)

    expect((await within(group).findByRole('alert')).textContent).toContain(az['opening.advance.closed'])
  })

  it('lists the advances with their total, keeps the start date, and offers no reversal of one not yet booked', async () => {
    serveTills({ openings, advances: () => [advance('a-1'), advance('a-2', { number: 'AV-18', amount: '20.00', books: 'pending' })] })
    open('payments.read', 'payments.opening')

    const region = await block()
    const rows = within(within(region).getByRole('table')).getAllByRole('row')
    expect(rows).toHaveLength(3)
    expect(region.querySelector('.opening-heading')!.textContent).toContain('200,00')
    expect(within(rows[1]).getByRole('button')).toBeTruthy()
    expect(within(rows[2]).queryByRole('button')).toBeNull()
    expect(screen.queryByRole('button', { name: az['opening.start.change'] })).toBeNull()
  })

  it('takes an advance back with a reason and no date', async () => {
    const { sent } = serveTills({ openings, advances: () => [advance('a-1')], answer: () => json(advance('a-9'), 201) })
    open('payments.read', 'payments.opening')

    fireEvent.click(await screen.findByRole('button', { name: `${az['journal.action.cancelRecord']}: Sahil Market, AV-17` }))
    const reason = screen.getByLabelText(az['journal.reverse.reason'])
    fireEvent.change(reason, { target: { value: 'səhv' } })
    fireEvent.submit(reason.closest('form')!)

    await screen.findByText(az['opening.advance.reverse.done'])
    expect(sent.map(({ method, path, body }) => [method, path, body])).toEqual([
      ['POST', '/api/payments/opening-advances/a-1/reverse', { reason: 'səhv' }],
    ])
  })

  const USE = { id: 'u-1', invoiceId: 'i-7', invoiceNumber: 'INV/2026/000007', date: '2026-12-03', amount: '80.00' }
  const back = `${az['order.money.takeBack']}: INV/2026/000007, Sahil Market`

  it('shows what is left and the invoices it paid, and takes the money back from one', async () => {
    let taken = false
    const { sent } = serveTills({
      openings,
      advances: () => [taken ? advance('a-1') : advance('a-1', { left: '100.00', uses: [USE] })],
      answer: () => {
        taken = true
        return json({ id: 'u-2' }, 201)
      },
    })
    open('payments.read', 'payments.reverse')

    const region = await block()
    const row = within(region).getAllByRole('row')[1].textContent!.replace(/\s/g, ' ')
    expect(row).toContain('100,00 ₼')
    expect(row).toContain('INV/2026/000007 · 03.12.2026: 80,00 ₼')
    fireEvent.click(within(region).getByRole('button', { name: back }))
    expect(screen.getByText(az['oldAdvance.takeBack.note'])).toBeTruthy()
    expect(screen.queryByText(az['order.money.takeBack.note'])).toBeNull()
    const reason = screen.getByLabelText(az['journal.reverse.reason'])
    fireEvent.change(reason, { target: { value: 'səhv' } })
    fireEvent.submit(reason.closest('form')!)

    await screen.findByText(az['order.money.takeBack.done'])
    expect(sent.map(({ method, path, body }) => [method, path, body])).toEqual([
      ['POST', '/api/payments/advance-applications/u-1/reverse', { reason: 'səhv' }],
    ])
    await waitFor(() => expect(screen.queryByRole('button', { name: back })).toBeNull())
  })

  it('offers no taking back to a member without that right', async () => {
    serveTills({ openings, advances: () => [advance('a-1', { left: '100.00', uses: [USE] })] })
    open('payments.read', 'payments.opening')
    await within(await block()).findByText(/INV\/2026\/000007/)
    expect(screen.queryByRole('button', { name: back })).toBeNull()
  })

  it('names the invoices that keep an advance from being reversed, and reads the list again', async () => {
    let looks = 0
    serveTills({
      openings,
      advances: () => [looks++ ? advance('a-1', { left: '100.00', uses: [USE] }) : advance('a-1')],
      answer: () =>
        json(
          { title: 'x', status: 409, code: 'payments.opening_advance_in_use', advance: 'AV-17', customer: 'Sahil Market', invoices: ['INV/2026/000007'] },
          409,
        ),
    })
    open('payments.read', 'payments.opening')
    fireEvent.click(await screen.findByRole('button', { name: `${az['journal.action.cancelRecord']}: Sahil Market, AV-17` }))
    const reason = screen.getByLabelText(az['journal.reverse.reason'])
    fireEvent.change(reason, { target: { value: 'səhv' } })
    fireEvent.submit(reason.closest('form')!)

    const said = (await screen.findByRole('alert')).textContent!
    for (const fact of ['AV-17', 'Sahil Market', 'INV/2026/000007']) expect(said).toContain(fact)
    fireEvent.click(screen.getByRole('button', { name: az['form.close'] }))
    expect(await within(await block()).findByText(/INV\/2026\/000007/)).toBeTruthy()
  })

  const GIVE = `${az['refund.title']}: Sahil Market, AV-17`
  const GIVEN = { id: 'b-1', date: '2026-12-04', method: 'bank' as const, amount: '30.00', warehouseId: null }
  const undo = `${az['journal.action.cancelRecord']}: ${az['opening.advance.givenBack']} 04.12.2026, Sahil Market`
  const giveDialog = async () => {
    fireEvent.click(await screen.findByRole('button', { name: GIVE }))
    return screen.findByRole('dialog')
  }
  const method = (dialog: HTMLElement) => within(dialog).getByLabelText<HTMLSelectElement>(az['payment.method'])
  function give(dialog: HTMLElement, amount: string, reason: string) {
    fireEvent.change(within(dialog).getByLabelText(az['payment.amount']), { target: { value: amount } })
    const why = within(dialog).getByLabelText(az['journal.reverse.reason'])
    fireEvent.change(why, { target: { value: reason } })
    fireEvent.submit(why.closest('form')!)
  }

  it('gives money of an advance back with its way and reason, and reads the list again', async () => {
    let given = false
    const { sent } = serveTills({
      openings,
      advances: () => [given ? advance('a-1', { left: '150.00', giveBacks: [GIVEN] }) : advance('a-1')],
      answer: () => {
        given = true
        return json({ id: 'b-1' }, 201)
      },
    })
    open('payments.read', 'payments.refund', 'payments.reverse')
    const dialog = await giveDialog()
    expect(dialog.textContent!.replace(/\s/g, ' ')).toContain('180,00 ₼')
    expect(method(dialog).value).toBe('cash')
    fireEvent.change(method(dialog), { target: { value: 'bank' } })
    give(dialog, '30', ' mal lazım deyil ')

    await screen.findByText(az['refund.saved'])
    expect(sent).toEqual([
      {
        method: 'POST',
        path: '/api/payments/opening-advances/a-1/refunds',
        body: { method: 'bank', amount: '30', reason: 'mal lazım deyil' },
        key: expect.any(String),
      },
    ])
    expect(await screen.findByRole('button', { name: undo })).toBeTruthy()
  })

  it('starts away from cash for a member who may not give this money back in cash', async () => {
    serveTills({ openings, advances: () => [advance('a-1')] })
    open('payments.read', 'payments.refund')
    expect(method(await giveDialog()).value).toBe('bank')
  })

  it('says a missing amount and a missing reason together, and sends nothing', async () => {
    const { sent } = serveTills({ openings, advances: () => [advance('a-1')] })
    open('payments.read', 'payments.refund')
    const dialog = await giveDialog()
    give(dialog, '', '')

    const alert = await within(dialog).findByRole('alert')
    expect(alert.textContent).toContain(az['order.money.incomplete'])
    expect(alert.textContent).toContain(az['refusal.payments.reason_invalid'])
    expect(sent).toHaveLength(0)
  })

  it('says at the amount that it is above what is left, and shows the figure of now', async () => {
    let looks = 0
    serveTills({
      openings,
      advances: () => [advance('a-1', { left: looks++ ? '25.00' : '180.00' })],
      answer: () =>
        json({ title: 'x', status: 409, code: 'payments.opening_advance_exceeds_left', advance: 'AV-17', customer: 'Sahil Market', cashRefused: false }, 409),
    })
    open('payments.read', 'payments.refund')
    const dialog = await giveDialog()
    give(dialog, '30', 'səhv')

    const alert = await within(dialog).findByRole('alert')
    for (const fact of ['AV-17', 'Sahil Market']) expect(alert.textContent).toContain(fact)
    const amount = within(dialog).getByLabelText(az['payment.amount'])
    expect(amount.getAttribute('aria-describedby')).toContain(alert.id)
    await waitFor(() => expect(dialog.textContent!.replace(/\s/g, ' ')).toContain('25,00 ₼'))
  })

  it('lists the money given back and takes one back with a reason and no date', async () => {
    let undone = false
    const { sent } = serveTills({
      openings,
      advances: () => [undone ? advance('a-1') : advance('a-1', { left: '150.00', giveBacks: [GIVEN] })],
      answer: () => {
        undone = true
        return json({ id: 'b-2' }, 201)
      },
    })
    open('payments.read', 'payments.reverse')
    const region = await block()
    const row = within(region).getAllByRole('row')[1].textContent!.replace(/\s/g, ' ')
    expect(row).toContain(`${az['opening.advance.givenBack']} · 04.12.2026 · ${az['journal.method.bank']}: 30,00 ₼`)
    fireEvent.click(within(region).getByRole('button', { name: undo }))
    const reason = screen.getByLabelText(az['journal.reverse.reason'])
    fireEvent.change(reason, { target: { value: 'səhv' } })
    await waitFor(() => {
      fireEvent.submit(reason.closest('form')!)
      expect(sent).toHaveLength(1)
    })

    await screen.findByText(az['journal.reverse.done'])
    expect(sent.map(({ method, path, body }) => [method, path, body])).toEqual([
      ['POST', '/api/payments/advances/b-1/reverse', { reason: 'səhv' }],
    ])
    await waitFor(() => expect(screen.queryByRole('button', { name: undo })).toBeNull())
  })

  it('offers no giving back without that right, of an advance with nothing left, or of one not yet booked', async () => {
    const rows = [advance('a-1', { left: '0.00', giveBacks: [{ ...GIVEN, amount: '180.00' }] }), advance('a-2', { number: 'AV-18', books: 'pending' })]
    serveTills({ openings, advances: () => rows })
    open('payments.read', 'payments.refund')
    await within(await block()).findByText(/AV-18/)
    expect(within(await block()).queryByRole('button')).toBeNull()
    cleanup()

    serveTills({ openings, advances: () => [advance('a-1')] })
    open('payments.read', 'payments.reverse')
    await within(await block()).findByText('AV-17')
    expect(screen.queryByRole('button', { name: GIVE })).toBeNull()
  })

  it('says why a VAT payer has no lines to fill', async () => {
    serveTills({ openings })
    const served = globalThis.fetch
    vi.stubGlobal('fetch', (input: RequestInfo | URL, init?: RequestInit) =>
      String(input).includes('/api/sales/vat-status') ? Promise.resolve(json({ isVatPayer: true })) : served(input, init),
    )
    open('payments.read', 'payments.opening')

    const region = within(await block())
    await region.findByText(az['refusal.payments.opening_advance_vat_payer'])
    expect(region.queryByRole('button')).toBeNull()
    expect(region.queryByText(az['opening.advance.note'])).toBeNull()
  })

  it('has no block for old advances in a company of another country', async () => {
    const { reads } = serveTills({ openings, country: 'PL' })
    open('payments.read', 'payments.opening')

    await waitFor(() => expect(reads).toContain('/api/payments/opening-advances'))
    await waitFor(() => expect(reads).toContain('/api/identity/company'))
    await screen.findByText(az['opening.money'])
    await waitFor(() => expect(screen.queryByText(az['opening.advance.title'])).toBeNull())
  })

  it('shows the list alone to a member who only reads payments, and reads nothing for one who may not', async () => {
    serveTills({ openings, advances: () => [advance('a-1')] })
    open('payments.read')
    const region = within(await block())
    expect(region.getByRole('table')).toBeTruthy()
    expect(region.queryByRole('button')).toBeNull()
    cleanup()

    const { reads } = serveTills({ openings })
    open('payments.opening')
    await screen.findByText(az['opening.money'])
    expect(screen.queryByText(az['opening.advance.title'])).toBeNull()
    expect(reads).not.toContain('/api/payments/opening-advances')
  })
})
