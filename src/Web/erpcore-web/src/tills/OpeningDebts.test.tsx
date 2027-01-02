import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react'
import { IntlProvider } from 'react-intl'
import { afterEach, describe, expect, it, vi } from 'vitest'
import { json, refusal } from '../expenses/testing'
import az from '../locales/az.json'
import { OpeningMoney } from './OpeningMoney'
import { debt, serveTills } from './testing'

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
const entry = () => screen.findByRole('group', { name: az['opening.debt.new'] })
const box = (group: HTMLElement, label: string, line = 1) => within(group).getByLabelText(`${label}, ${line}`)

function fill(group: HTMLElement, line: number, values: { customer: string; number: string; date: string; due?: string; amount: string }) {
  fireEvent.change(box(group, az['form.field.customer'], line), { target: { value: values.customer } })
  fireEvent.change(box(group, az['opening.debt.number'], line), { target: { value: values.number } })
  fireEvent.change(box(group, az['opening.debt.documentDate'], line), { target: { value: values.date } })
  if (values.due) fireEvent.change(box(group, az['opening.debt.dueDate'], line), { target: { value: values.due } })
  fireEvent.change(box(group, az['opening.debt.amount'], line), { target: { value: values.amount } })
}
const save = (group: HTMLElement) =>
  fireEvent.click(within(group).getByRole('button', { name: new RegExp(`^${az['form.action.save']}`) }))

const FIRST = { customer: 'c-1', number: ' FS-62 ', date: '2026-11-29', due: '2026-12-13', amount: '240,50' }
const SECOND = { customer: 'c-2', number: 'FS-61', date: '2026-11-28', amount: '320' }

describe('the old debts of customers', () => {
  it('sends the filled lines at once, with their total on the button', async () => {
    const { sent } = serveTills({ openings, answer: () => json({ rows: [] }, 201) })
    open('payments.read', 'payments.opening')
    const group = await entry()
    fill(group, 1, FIRST)
    fireEvent.click(within(group).getByRole('button', { name: az['opening.debt.add'] }))
    fill(group, 2, SECOND)
    // A third line left empty is not sent.
    fireEvent.click(within(group).getByRole('button', { name: az['opening.debt.add'] }))
    expect(within(group).getByRole('button', { name: new RegExp(`^${az['form.action.save']}`) }).textContent).toMatch(/560,50/)
    save(group)

    await screen.findByText(az['form.saved'])
    expect(sent.map(({ method, path, body }) => [method, path, body])).toEqual([
      [
        'POST',
        '/api/payments/opening-debts',
        {
          lines: [
            { customerId: 'c-1', number: 'FS-62', documentDate: '2026-11-29', amount: '240.50', dueDate: '2026-12-13' },
            { customerId: 'c-2', number: 'FS-61', documentDate: '2026-11-28', amount: '320' },
          ],
        },
      ],
    ])
  })

  it('sends nothing while a line is wrong, and says which', async () => {
    const { sent } = serveTills({ openings })
    open('payments.read', 'payments.opening')
    const group = await entry()
    fill(group, 1, FIRST)
    fireEvent.click(within(group).getByRole('button', { name: az['opening.debt.add'] }))
    // The start date itself is not before the start date.
    fill(group, 2, { ...SECOND, date: '2026-12-01', amount: '0' })
    save(group)

    // All that is wrong at once, each with the customer, what was typed and what to do.
    const alert = await within(group).findByRole('alert')
    const [date, amount] = within(alert).getAllByRole('listitem')
    expect(within(alert).getAllByRole('listitem')).toHaveLength(2)
    expect(date.textContent).toMatch(/^Sətir 2: c-2, FS-61 Sənədin tarixi: 01\.12\.2026\..*01\.01\.2000 ilə 30\.11\.2026/)
    expect(amount.textContent).toMatch(/^Sətir 2: c-2, FS-61 Məbləğ: 0\./)
    // The cursor is on the first of them, and a press on the second goes to its field.
    await waitFor(() => expect(document.activeElement).toBe(box(group, az['opening.debt.documentDate'], 2)))
    fireEvent.click(within(amount).getByRole('button'))
    await waitFor(() => expect(document.activeElement).toBe(box(group, az['opening.debt.amount'], 2)))
    expect(box(group, az['opening.debt.documentDate'], 2).getAttribute('aria-invalid')).toBe('true')
    expect(box(group, az['opening.debt.amount'], 2).getAttribute('aria-invalid')).toBe('true')
    expect(box(group, az['opening.debt.amount'], 1).getAttribute('aria-invalid')).toBeNull()
    expect(sent).toHaveLength(0)

    // A corrected value takes its entry away, and the other stays.
    fireEvent.change(box(group, az['opening.debt.amount'], 2), { target: { value: '320' } })
    expect(within(alert).getAllByRole('listitem')).toHaveLength(1)
  })

  it('marks the field of the line the server refused, counted among the lines that were sent', async () => {
    const code = 'payments.opening_debt_duplicate'
    serveTills({
      openings,
      answer: () => json({ title: code, status: 409, code, line: 1, errors: { '/lines/0/number': [code] } }, 409),
    })
    open('payments.read', 'payments.opening')
    const group = await entry()
    // The first line stays empty: the server's line 1 is the screen's line 2.
    fireEvent.click(within(group).getByRole('button', { name: az['opening.debt.add'] }))
    fill(group, 2, SECOND)
    save(group)

    const said = (await within(group).findByRole('alert')).textContent
    expect(said).toContain('Sətir 2: c-2, FS-61')
    expect(said).toContain(az['refusal.payments.opening_debt_duplicate'])
    await waitFor(() => expect(document.activeElement).toBe(box(group, az['opening.debt.number'], 2)))
    expect(box(group, az['opening.debt.number'], 2).getAttribute('aria-invalid')).toBe('true')
    expect((box(group, az['opening.debt.number'], 2) as HTMLInputElement).value).toBe('FS-61')
  })

  it('marks every line the server found wrong, each with its own reason', async () => {
    const lineFaults = [
      { line: 1, field: 'number', code: 'payments.opening_debt_duplicate' },
      { line: 2, field: 'customerId', code: 'payments.retail_buyer_no_debt', customerName: 'Mağaza' },
    ]
    serveTills({
      openings,
      answer: () =>
        json({ title: lineFaults[0].code, status: 409, code: lineFaults[0].code, line: 1, errors: { '/lines/0/number': ['x'] }, lineFaults }, 409),
    })
    open('payments.read', 'payments.opening')
    const group = await entry()
    fill(group, 1, FIRST)
    fireEvent.click(within(group).getByRole('button', { name: az['opening.debt.add'] }))
    fill(group, 2, SECOND)
    save(group)

    const [number, buyer] = within(await within(group).findByRole('alert')).getAllByRole('listitem')
    expect(number.textContent).toContain(az['refusal.payments.opening_debt_duplicate'])
    expect(buyer.textContent).toContain('Sətir 2: c-2, FS-61')
    expect(buyer.textContent).toContain(az['refusalFacts.payments.retail_buyer_no_debt'].replace('{name}', 'Mağaza'))
    await waitFor(() => expect(document.activeElement).toBe(box(group, az['opening.debt.number'], 1)))
    expect(box(group, az['opening.debt.number'], 1).getAttribute('aria-invalid')).toBe('true')
    // The reason also stands under the customer of the second line, whose picker is a stand-in here.
    expect(document.getElementById('debt-1-customerId')?.textContent).toContain('Mağaza')

    // Correcting one line takes its entry away and leaves the other.
    fireEvent.change(box(group, az['opening.debt.number'], 1), { target: { value: 'FS-99' } })
    expect(within(group).getAllByRole('listitem')).toHaveLength(1)
  })

  it('repeats a save whose answer was lost with the same key', async () => {
    const { sent } = serveTills({
      openings,
      answer: (_, attempt) => (attempt === 1 ? refusal('server', 500) : json({ rows: [] }, 201)),
    })
    open('payments.read', 'payments.opening')
    const group = await entry()
    fill(group, 1, FIRST)
    save(group)
    await within(group).findByRole('alert')
    fireEvent.keyDown(box(group, az['opening.debt.amount']), { key: 'Enter', ctrlKey: true })

    await waitFor(() => expect(sent).toHaveLength(2))
    expect(sent[1].key).toBe(sent[0].key)
    expect(sent[1].body).toEqual(sent[0].body)
  })

  it('says why a VAT payer has no lines to fill', async () => {
    const calls = serveTills({ openings })
    const served = globalThis.fetch
    vi.stubGlobal('fetch', (input: RequestInfo | URL, init?: RequestInit) =>
      String(input).includes('/api/sales/vat-status') ? Promise.resolve(json({ isVatPayer: true })) : served(input, init),
    )
    open('payments.read', 'payments.opening')

    await screen.findByText(az['refusal.payments.old_debts_vat_payer'])
    expect(screen.queryByRole('group', { name: az['opening.debt.new'] })).toBeNull()
    // With nothing saved the reason stands alone under the heading: no hint about what to write, no "not entered".
    const block = within(screen.getByRole('region', { name: az['opening.debt.title'] }))
    expect(block.queryByText(az['opening.debt.note'])).toBeNull()
    expect(block.queryByText(az['opening.none'])).toBeNull()
    expect(calls.sent).toHaveLength(0)
  })

  it('has no block for old debts in a company of another country', async () => {
    const { reads } = serveTills({ openings, country: 'PL' })
    open('payments.read', 'payments.opening')

    await screen.findByText(az['opening.money'])
    await waitFor(() => expect(reads).toContain('/api/identity/company'))
    await waitFor(() => expect(screen.queryByText(az['opening.debt.title'])).toBeNull())
  })

  it('opens the lines by a press once a debt is saved, and adds a line by Enter on the last amount', async () => {
    serveTills({ openings, debts: () => [debt('d-1')] })
    open('payments.read', 'payments.opening')

    const add = await screen.findByRole('button', { name: az['opening.debt.add'] })
    expect(screen.queryByRole('group', { name: az['opening.debt.new'] })).toBeNull()
    fireEvent.click(add)
    const group = await entry()
    expect(document.activeElement).toBe(box(group, az['form.field.customer']))
    fireEvent.keyDown(box(group, az['opening.debt.amount']), { key: 'Enter' })

    expect(document.activeElement).toBe(box(group, az['form.field.customer'], 2))
  })

  it('lists a debt paid in full after the ones still owed', async () => {
    serveTills({
      openings,
      debts: () => [debt('d-1', { number: 'FS-1', paid: '180.00', remaining: '0.00' }), debt('d-2', { number: 'FS-2' })],
    })
    open('payments.read', 'payments.opening')

    const table = await screen.findByRole('table', { name: az['opening.debt.title'] })
    const rows = within(table).getAllByRole('row')
    expect(rows[1].textContent).toContain('FS-2')
    expect(rows[2].textContent).toContain('FS-1')
  })

  // The dashboard and the receivables report count a debt with no due date from its document date: the list says the same.
  it('marks a debt with no due date overdue once its document date is past', async () => {
    serveTills({
      openings,
      debts: () => [
        debt('d-1', { number: 'BEFORE', documentDate: '2026-11-30', dueDate: null }),
        debt('d-2', { number: 'LATER', documentDate: '2026-11-30', dueDate: '2027-12-31' }),
        debt('d-3', { number: 'PAID', documentDate: '2026-11-30', dueDate: null, paid: '320.00', remaining: '0.00' }),
      ],
    })
    open('payments.read', 'payments.opening')

    const table = await screen.findByRole('table', { name: az['opening.debt.title'] })
    const rowOf = (number: string) => within(table).getByText(number).closest('tr')!
    await within(rowOf('BEFORE')).findByText(az['opening.debt.overdue'])
    expect(within(rowOf('LATER')).queryByText(az['opening.debt.overdue'])).toBeNull()
    expect(within(rowOf('PAID')).queryByText(az['opening.debt.overdue'])).toBeNull()
  })

  it('says a closed period in the words of an old debt', async () => {
    serveTills({ openings, answer: () => refusal('identity.period_closed', 400) })
    open('payments.read', 'payments.opening')
    const group = await entry()
    fill(group, 1, FIRST)
    save(group)

    expect((await within(group).findByRole('alert')).textContent).toContain(az['opening.debt.closed'])
  })

  it('lists the debts, keeps the start date, and offers no reversal of one with a payment or not yet booked', async () => {
    serveTills({
      openings,
      debts: () => [
        debt('d-1', { dueDate: '2026-12-05' }),
        debt('d-2', { number: 'FS-61', paid: '100.00', remaining: '220.00', amount: '320.00' }),
        debt('d-3', { number: 'FS-70', books: 'pending', amount: '75.00', remaining: '75.00' }),
      ],
    })
    open('payments.read', 'payments.opening')

    const table = await screen.findByRole('table', { name: az['opening.debt.title'] })
    const rows = within(table).getAllByRole('row')
    await within(rows[1]).findByText(az['opening.debt.overdue'])
    expect(within(rows[1]).getByRole('button').hasAttribute('disabled')).toBe(false)
    expect(within(rows[2]).getByRole('button').hasAttribute('disabled')).toBe(true)
    expect(within(rows[3]).queryByRole('button')).toBeNull()
    expect(screen.getByText(az['opening.debt.paidNote'])).toBeTruthy()
    expect(screen.queryByRole('button', { name: az['opening.start.change'] })).toBeNull()
  })

  it('takes a debt back with a reason and no date', async () => {
    const { sent } = serveTills({ openings, debts: () => [debt('d-1')], answer: () => json(debt('d-9'), 201) })
    open('payments.read', 'payments.opening')

    fireEvent.click(await screen.findByRole('button', { name: `${az['journal.action.cancelRecord']}: Sahil Market, FS-57` }))
    const reason = screen.getByLabelText(az['journal.reverse.reason'])
    fireEvent.change(reason, { target: { value: 'səhv' } })
    fireEvent.submit(reason.closest('form')!)

    await screen.findByText(az['opening.debt.reverse.done'])
    expect(sent.map(({ method, path, body }) => [method, path, body])).toEqual([
      ['POST', '/api/payments/opening-debts/d-1/reverse', { reason: 'səhv' }],
    ])
  })

  it('shows the list without the lines to a member who only reads payments', async () => {
    serveTills({ openings, debts: () => [debt('d-1')] })
    open('payments.read')

    await screen.findByRole('table', { name: az['opening.debt.title'] })
    expect(screen.queryByRole('group', { name: az['opening.debt.new'] })).toBeNull()
    expect(screen.queryByRole('button', { name: az['opening.debt.add'] })).toBeNull()
    expect(screen.queryByRole('button', { name: new RegExp(az['journal.action.cancelRecord']) })).toBeNull()
  })

  it('reads no debts for a member who may not read payments', async () => {
    const { reads } = serveTills({ openings })
    open('payments.opening')

    await screen.findByText(az['opening.money'])
    expect(screen.queryByText(az['opening.debt.title'])).toBeNull()
    expect(reads).not.toContain('/api/payments/opening-debts')
  })
})
