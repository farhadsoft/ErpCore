import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react'
import { IntlProvider } from 'react-intl'
import { afterEach, describe, expect, it, vi } from 'vitest'
import { json, refusal } from '../expenses/testing'
import az from '../locales/az.json'
import type { Opening } from './api'
import { OpeningMoney } from './OpeningMoney'
import { opening, serveTills, till, TILLS } from './testing'

vi.setConfig({ testTimeout: 15_000 })
const session = vi.hoisted(() => ({ permissions: [] as string[] }))
vi.mock('../auth/AuthProvider', () => ({ useAuth: () => ({ user: { userId: 'u-me', permissions: session.permissions } }) }))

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
const started = (rows: Opening[] = []) => () => ({ startDate: '2026-12-01', currency: 'AZN', rows })
const row = (name: string) => screen.findByRole('form', { name })
const GENCLIK = 'Kassa · Gənclik'
const REVERSE = `${az['journal.action.cancelRecord']}: ${GENCLIK}`

function type(form: HTMLElement, amount: string, date?: string) {
  const field = within(form).getByLabelText(az['payment.amount'])
  fireEvent.change(field, { target: { value: amount } })
  fireEvent.blur(field)
  if (date) fireEvent.change(within(form).getByLabelText(az['opening.date']), { target: { value: date } })
  fireEvent.submit(form)
}

const question = () => screen.findByRole('alertdialog', { name: az['opening.confirm.title'] })
/** A figure is saved only after the question about it is answered. */
const confirm = async () => fireEvent.click(within(await question()).getByRole('button', { name: az['form.action.save'] }))

describe('the opening money', () => {
  // Poland takes no old debts from customers: there the screen goes to the suppliers'.
  it.each([
    ['AZ', 'opening-debts'],
    ['PL', 'opening-suppliers'],
  ])('brings the old debts into view when it was opened for them in %s (ERPCO-962)', async (country, part) => {
    const shown: string[] = []
    Element.prototype.scrollIntoView = function (this: Element) {
      shown.push(this.className)
    }
    try {
      serveTills({ openings: started(), country })
      session.permissions = ['payments.out', 'payments.read', 'payments.opening', 'inventory.cost.read']
      render(
        <IntlProvider locale="az" messages={az} defaultLocale="en">
          <OpeningMoney atDebts />
        </IntlProvider>,
      )

      await waitFor(() => expect(shown).toEqual([part]))
    } finally {
      delete (Element.prototype as Partial<Element>).scrollIntoView
    }
  })

  it('asks for the start date first, and for no figure before it', async () => {
    const { sent } = serveTills({ answer: () => json({ startDate: '2026-12-01' }) })
    open('payments.opening')
    const field = await screen.findByLabelText(az['opening.start.label'])
    expect(screen.queryByText(az['opening.money'])).toBeNull()
    fireEvent.change(field, { target: { value: '2026-12-01' } })
    fireEvent.submit(field.closest('form')!)

    await screen.findByText(az['form.saved'])
    expect(sent.map(({ method, path, body }) => [method, path, body])).toEqual([
      ['PUT', '/api/payments/openings/start-date', { date: '2026-12-01' }],
    ])
  })

  it('asks to undo the cash of a till from before the company\'s date', async () => {
    const code = 'payments.till_earlier_than_company'
    serveTills({ openings: started(), answer: () => json({ title: code, status: 409, code, earliest: '2026-11-20' }, 409) })
    open('payments.opening')
    type(await row(GENCLIK), '10', '2026-12-05')
    await confirm()

    expect((await screen.findByRole('alert')).textContent).toMatch(/Əvvəlcə 20\.11\.2026 tarixli nağd pul yazılışını/)
  })

  it('says which row stands before the date that was chosen', async () => {
    const code = 'payments.start_has_earlier_rows'
    serveTills({ answer: () => json({ title: code, status: 409, code, earliest: '2026-11-20' }, 409) })
    open('payments.opening')
    const field = await screen.findByLabelText(az['opening.start.label'])
    fireEvent.change(field, { target: { value: '2026-12-01' } })
    fireEvent.submit(field.closest('form')!)

    expect((await screen.findByRole('alert')).textContent).toMatch(/^20\.11\.2026 tarixli yazılış var/)
  })

  it('says what to do with a start date still to come, with no support code (ERPCO-1068)', async () => {
    const code = 'payments.date_future'
    serveTills({ answer: () => json({ title: code, status: 409, code, traceId: 'trace-1068' }, 409) })
    open('payments.opening')
    const field = await screen.findByLabelText(az['opening.start.label'])
    fireEvent.change(field, { target: { value: '2027-01-01' } })
    fireEvent.submit(field.closest('form')!)

    const said = (await screen.findByRole('alert')).textContent
    expect(said).toBe('01.01.2027 hələ gəlməyib. Bu tarixi 01.01.2027 günü daxil edin və ya bu gündən gec olmayan bir gün seçin.')
    expect(document.body.textContent).not.toContain(code)
    expect(document.body.textContent).not.toContain('trace-1068')
  })

  it('shows a figure back before it is saved, and saves nothing when the question is refused (ERPCO-1040)', async () => {
    const { sent } = serveTills({ openings: started() })
    open('payments.opening')
    type(await row(GENCLIK), '1000,50', '2026-12-05')

    const asked = await question()
    expect(asked.textContent?.replace(/\s/g, ' ')).toContain('05.12.2026')
    expect(asked.textContent?.replace(/\s/g, ' ')).toContain('1 000,50')
    expect(asked.textContent).toContain(GENCLIK)
    fireEvent.click(within(asked).getByRole('button', { name: az['journal.confirm.cancel'] }))

    await waitFor(() => expect(screen.queryByRole('alertdialog')).toBeNull())
    expect(within(await row(GENCLIK)).getByLabelText<HTMLInputElement>(az['payment.amount']).value).toMatch(/000,50/)
    expect(sent).toEqual([])
  })

  it('offers to take a figure back once the journal has it, without the screen being opened again (ERPCO-1040)', async () => {
    let looks = 0
    const rows = () => [opening('1', { books: looks++ ? 'posted' : 'pending' })]
    serveTills({ openings: () => ({ startDate: '2026-12-01', currency: 'AZN', rows: rows() }) })
    open('payments.opening')

    expect(await screen.findByText(az['expense.books.pending'])).toBeTruthy()
    expect(screen.queryByRole('button', { name: REVERSE })).toBeNull()
    expect(await screen.findByRole('button', { name: REVERSE }, { timeout: 3000 })).toBeTruthy()
  })

  it('sends a till with its shop and its own day, and the bank with neither', async () => {
    const { sent } = serveTills({ openings: started() })
    open('payments.opening')
    type(await row(GENCLIK), '1000,50', '2026-12-05')
    await confirm()
    await waitFor(() => expect(sent).toHaveLength(1))
    type(await row(az['opening.bank']), '0')
    await confirm()
    await waitFor(() => expect(sent).toHaveLength(2))

    expect(sent.map(({ path, body }) => [path, body])).toEqual([
      ['/api/payments/openings', { method: 'cash', amount: '1000.50', date: '2026-12-05', warehouseId: 'w-1' }],
      ['/api/payments/openings', { method: 'bank', amount: '0' }],
    ])
    expect(sent.every(({ key }) => key)).toBe(true)
  })

  it('refuses a figure that is no amount without asking the server', async () => {
    const { sent } = serveTills({ openings: started() })
    open('payments.opening')
    for (const wrong of ['', '-5']) {
      type(await row(GENCLIK), wrong)
      expect(within(await row(GENCLIK)).getByRole('alert').textContent).toBe(az['opening.amount.invalid'])
    }
    // Decision 217: a thousand or a fraction. The one refusal under the figure says which two amounts it could be.
    type(await row(GENCLIK), '1,250')
    expect(within(await row(GENCLIK)).getByRole('alert').textContent).toBe(
      az['record.amountMark'].replace('{typed}', '1,250').replace('{whole}', '1250').replace('{fraction}', '1,25'),
    )
    expect(within(await row(GENCLIK)).getByLabelText<HTMLInputElement>(az['payment.amount']).value).toBe('1,250')
    expect(sent).toEqual([])
  })

  it('says a refusal under its own figure and keeps what was typed in the others', async () => {
    serveTills({ openings: started(), answer: () => refusal('payments.opening_exists', 409) })
    open('payments.opening')
    const bank = await row(az['opening.bank'])
    fireEvent.change(within(bank).getByLabelText(az['payment.amount']), { target: { value: '7' } })
    type(await row(GENCLIK), '5')
    await confirm()

    expect((await within(await row(GENCLIK)).findByRole('alert')).textContent).toBe(az['refusal.payments.opening_exists'])
    expect(within(bank).queryByRole('alert')).toBeNull()
    expect(within(bank).getByLabelText<HTMLInputElement>(az['payment.amount']).value).toMatch(/^7/)
  })

  it('sends a lost figure again under the same key, after the figures were read again', async () => {
    const { sent, reads } = serveTills({
      openings: started(),
      answer: (_, attempt) => {
        if (attempt === 1) throw new TypeError('Failed to fetch')
        return json(opening('1'), 201)
      },
    })
    open('payments.opening')
    type(await row(GENCLIK), '5')
    await confirm()
    expect((await within(await row(GENCLIK)).findByRole('alert')).textContent).toContain(az['lost.unknown'])
    await waitFor(() => expect(reads.filter((read) => read === '/api/payments/openings')).toHaveLength(2))
    fireEvent.submit(await row(GENCLIK))
    await confirm()

    await waitFor(() => expect(sent).toHaveLength(2))
    expect(sent[1].key).toBe(sent[0].key)
  })

  it('counts a figure until it is taken back, and offers the date to change only when none counts', async () => {
    const taken = [opening('2', { reversesId: '1', amount: '-1000.00' }), opening('1', { reversedById: '2' })]
    serveTills({ openings: started([opening('3', { method: 'bank', warehouseId: null, amount: '2500.00' }), ...taken]) })
    open('payments.opening')
    await row(GENCLIK)
    expect(document.querySelector('.opening-heading span')?.textContent?.replace(/\s/g, ' ')).toContain('2 500,00')
    expect(screen.queryByRole('button', { name: az['opening.start.change'] })).toBeNull()
    cleanup()

    serveTills({ openings: started(taken) })
    open('payments.opening')
    expect(await screen.findByRole('button', { name: az['opening.start.change'] })).toBeTruthy()
    expect(document.querySelector('.opening-heading span')?.textContent).toBe(az['opening.none'])
  })

  it('takes a figure back with a reason and no date, and says what a closed period means here', async () => {
    const { sent } = serveTills({
      openings: started([opening('1')]),
      answer: (_, attempt) => (attempt === 1 ? refusal('identity.period_closed') : json(opening('2', { reversesId: '1' }), 201)),
    })
    open('payments.opening')
    fireEvent.click(await screen.findByRole('button', { name: REVERSE }))
    const dialog = await screen.findByRole('dialog')
    expect(within(dialog).queryByLabelText(az['journal.reverse.date'])).toBeNull()
    fireEvent.change(within(dialog).getByLabelText(az['journal.reverse.reason']), { target: { value: 'səhv' } })
    fireEvent.submit(dialog.querySelector('form')!)
    expect((await within(dialog).findByRole('alert')).textContent).toBe(az['opening.reverse.closed'])
    fireEvent.submit(dialog.querySelector('form')!)

    await screen.findByText(az['opening.reverse.done'])
    expect(sent.map(({ path, body }) => [path, body])).toEqual(
      Array(2).fill(['/api/payments/openings/1/reverse', { reason: 'səhv' }]),
    )
  })

  it('does not offer to take back a figure the journal does not have yet', async () => {
    serveTills({ openings: started([opening('1', { books: 'failed' })]) })
    open('payments.opening')

    expect(await screen.findByText(az['expense.books.failed'])).toBeTruthy()
    expect(screen.queryByRole('button', { name: REVERSE })).toBeNull()
  })

  it('only shows the figures to a member who may not enter them', async () => {
    serveTills({ openings: started([opening('1')]) })
    open()

    expect(await screen.findByText(GENCLIK)).toBeTruthy()
    expect(document.querySelectorAll('form')).toHaveLength(0)
    expect(screen.queryByRole('button', { name: REVERSE })).toBeNull()
    expect(screen.getAllByText(az['opening.none']).length).toBeGreaterThan(0)
  })

  it('leaves out a closed shop without a figure, and offers cash of no shop only to a company without shops', async () => {
    serveTills({ openings: started(), tills: () => ({ ...TILLS, rows: [TILLS.rows[0], till('w-9', 'Köhnə', { active: false }), till(null, null)] }) })
    open('payments.opening')
    await row(GENCLIK)
    expect(screen.getAllByRole('form').map((form) => form.getAttribute('aria-label'))).toEqual([GENCLIK, az['opening.bank']])
    cleanup()

    const { sent } = serveTills({ openings: started(), tills: () => ({ ...TILLS, rows: [] }) })
    open('payments.opening')
    const form = await row(`Kassa · ${az['till.noShop']}`)
    expect(within(form).queryByLabelText(az['opening.date'])).toBeNull()
    type(form, '5')
    await confirm()
    await waitFor(() => expect(sent[0]?.body).toEqual({ method: 'cash', amount: '5' }))
  })
})
