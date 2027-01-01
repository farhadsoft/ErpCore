import { act, cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react'
import { IntlProvider } from 'react-intl'
import { afterEach, describe, expect, it, vi } from 'vitest'
import { json, refusal, TODAY } from '../expenses/testing'
import az from '../locales/az.json'
import { ActionKeys } from '../sales/actionKeys'
import { ownerMoney, till } from '../tills/testing'
import { PaySupplierDialog } from './PaySupplierDialog'
import { account, serveSuppliers, supplierPayment, text } from './testing'

vi.setConfig({ testTimeout: 15_000 })
const member = vi.hoisted(() => ({ extra: {} as object }))
vi.mock('../auth/AuthProvider', () => ({ useAuth: () => ({ user: { userId: 'u-me', permissions: ['payments.out'], ...member.extra } }) }))

afterEach(() => {
  cleanup()
  vi.unstubAllGlobals()
  member.extra = {}
})

async function open() {
  const onChanged = vi.fn()
  render(
    <IntlProvider locale="az" messages={az} defaultLocale="en">
      <PaySupplierDialog supplierId="s-1" keys={new ActionKeys()} onChanged={onChanged} onClose={() => undefined} />
    </IntlProvider>,
  )
  const dialog = await screen.findByRole('dialog')
  await within(dialog).findByText('Alfa MMC')
  await waitFor(() => expect(within(dialog).getByLabelText<HTMLInputElement>(az['payment.date']).value).toBe(TODAY))
  await waitFor(() => expect(dialog.querySelector('.till-after')).not.toBeNull())
  return { dialog, onChanged }
}

const amount = (dialog: HTMLElement) => within(dialog).getByLabelText<HTMLInputElement>(az['payment.amount'])
function type(dialog: HTMLElement, value: string) {
  fireEvent.change(amount(dialog), { target: { value } })
  fireEvent.blur(amount(dialog))
}
const submit = (dialog: HTMLElement) => fireEvent.submit(dialog.querySelector('form')!)
const debtRows = (dialog: HTMLElement) => Array.from(dialog.querySelectorAll('tbody tr'), (row) => text(row))
const over = (extra: object) =>
  json({ title: 'x', status: 409, code: 'payments.exceeds_outstanding', ...extra }, 409)

describe('paying a supplier', () => {
  it('shows which debts the sum closes and what the till will hold, then sends the debt the user saw', async () => {
    const { sent } = serveSuppliers()
    const { dialog, onChanged } = await open()
    type(dialog, '800')

    const [first, second, third] = debtRows(dialog)
    expect(first).toContain(az['payables.debt.opening'])
    expect(first).toContain(az['supplierPayments.pay.paidOff'])
    expect(second).toContain('MD/2026/7')
    expect(second).toContain(az['supplierPayments.pay.inPart'])
    expect(second).toContain('40,00')
    expect(third).not.toContain(az['supplierPayments.pay.inPart'])
    expect(text(dialog.querySelector('.till-after'))).toMatch(/1 450,00.*650,00/)
    expect(text(dialog.querySelector('.supplier-pay-summary'))).toContain('Tam bağlanır: 1 · qismən: 1')
    submit(dialog)

    expect(await within(dialog).findByText(az['supplierPayments.pay.recorded'])).toBeTruthy()
    expect(sent.map(({ path, body }) => [path, body])).toEqual([
      ['/api/payments/supplier-payments', { supplierId: 's-1', date: TODAY, method: 'cash', amount: '800', owed: '1140.00' }],
    ])
    expect(sent[0].key).toBeTruthy()
    expect(onChanged).toHaveBeenCalled()
    const summary = text(dialog.querySelector('.dialog-summary'))
    expect(summary).toContain('340,00')
    expect(summary).toContain('650,00')
  })

  it('pays from the bank without a till figure', async () => {
    const { sent } = serveSuppliers()
    const { dialog } = await open()
    fireEvent.change(within(dialog).getByLabelText(az['expense.from']), { target: { value: 'bank' } })
    type(dialog, '100')
    expect(dialog.querySelector('.till-after')).toBeNull()
    submit(dialog)

    await waitFor(() => expect(sent[0]?.body).toMatchObject({ method: 'bank', amount: '100' }))
  })

  it('asks for a sum before anything is sent', async () => {
    const { sent } = serveSuppliers()
    const { dialog } = await open()
    submit(dialog)

    expect((await within(dialog).findByRole('alert')).textContent).toBe(az['refusal.payments.amount_invalid'])
    expect(sent).toEqual([])
  })

  it('says what may be paid when the sum is above the debt, and puts it in the field on request', async () => {
    serveSuppliers({ answer: () => over({ most: '1140.00' }) })
    const { dialog } = await open()
    type(dialog, '2000')
    submit(dialog)

    const use = await within(dialog).findByRole('button', { name: /1\s?140,00.*yaz$/ })
    expect(text(dialog)).toContain('2 000,00 ₼ yazmısınız, «Alfa MMC» təchizatçısına borcumuz isə 1 140,00 ₼.')
    expect(text(dialog)).toContain(az['supplierPayments.pay.notRecorded'])
    expect(amount(dialog).getAttribute('aria-invalid')).toBe('true')
    // The box stands on top; nothing is split and the till shows only what is in it now.
    expect(dialog.querySelector('form')!.firstElementChild?.getAttribute('role')).toBe('alert')
    expect(debtRows(dialog)[0]).not.toContain('—')
    expect(text(dialog.querySelector('.till-after'))).not.toContain('550')
    fireEvent.click(use)

    expect(text(dialog)).not.toContain(az['supplierPayments.pay.notRecorded'])
    // The field is being typed in, so it shows the number as sent; out of it, in the company's format.
    act(() => amount(dialog).blur())
    expect(amount(dialog).value.replace(/\s/g, ' ')).toBe('1 140,00')
  })

  it('names the day when the debt of that day sets the limit, and takes the split back', async () => {
    serveSuppliers({ answer: () => over({ most: '840.00', date: '2026-12-05' }) })
    const { dialog } = await open()
    type(dialog, '900')
    expect(debtRows(dialog)[0]).toContain(az['supplierPayments.pay.paidOff'])
    submit(dialog)

    await within(dialog).findByRole('button', { name: /840,00.*yaz$/ })
    expect(debtRows(dialog)[0]).not.toContain(az['supplierPayments.pay.paidOff'])
    expect(dialog.querySelector('.supplier-pay-summary')).toBeNull()
    expect(text(dialog.querySelector('.till-after'))).not.toContain('550,00')
    expect(text(dialog)).toContain('900,00 ₼ yazmısınız, 05.12.2026 tarixinə «Alfa MMC» təchizatçısına borcumuz 840,00 ₼ idi.')
  })

  it.each([
    ['640.00', '«Alfa MMC» təchizatçısına borc dəyişib: indi 640,00 ₼.'],
    // Somebody else paid all of it: there is nothing to pay again.
    ['0.00', '«Alfa MMC» təchizatçısına borc dəyişib: artıq borc qalmayıb, ödəmək lazım deyil.'],
  ])('reads the debt again when it changed under the window, %s by now', async (left, said) => {
    let owed = '1140.00'
    const { reads } = serveSuppliers({
      payable: () => account({ owed }),
      answer: () => {
        owed = left
        return refusal('payments.debt_changed', 409)
      },
    })
    const { dialog, onChanged } = await open()
    type(dialog, '800')
    submit(dialog)

    await waitFor(() => expect(text(dialog.querySelector('.supplier-pay-owed'))).toContain(left.replace('.', ',')))
    await waitFor(() => expect(reads.filter((path) => path === '/api/payments/payables/s-1')).toHaveLength(2))
    await waitFor(() => expect(text(dialog)).toContain(said))
    expect(onChanged).toHaveBeenCalled()
  })

  it('sends a payment with a lost answer again under the same key, against the same debt', async () => {
    const { sent, reads } = serveSuppliers({
      answer: (_, attempt) => {
        if (attempt === 1) throw new TypeError('Failed to fetch')
        return json({ ...sent[0].body, id: '1', number: 'TO/2026/1', supplierName: 'Alfa MMC', currency: 'AZN' }, 201)
      },
    })
    const { dialog } = await open()
    type(dialog, '800')
    submit(dialog)
    expect((await within(dialog).findByRole('alert')).textContent).toContain(az['lost.unknown'])
    expect(text(dialog)).not.toContain(az['supplierPayments.pay.notRecorded'])
    // The till may hold less already: what it holds is said, what it will hold is not.
    expect(text(dialog.querySelector('.till-after'))).not.toContain('650,00')
    submit(dialog)

    await within(dialog).findByText(az['supplierPayments.pay.recorded'])
    expect(sent[1].key).toBe(sent[0].key)
    expect(reads.filter((path) => path === '/api/payments/payables/s-1')).toHaveLength(1)
  })

  it('takes the money from the chosen shop when there are two', async () => {
    const { sent } = serveSuppliers({ tills: [till('w-1', 'Gənclik'), till('w-2', 'Nərimanov', { balance: '900.00' })] })
    render(
      <IntlProvider locale="az" messages={az} defaultLocale="en">
        <PaySupplierDialog supplierId="s-1" keys={new ActionKeys()} onChanged={() => undefined} onClose={() => undefined} />
      </IntlProvider>,
    )
    const dialog = await screen.findByRole('dialog')
    await within(dialog).findByText('Alfa MMC')
    await waitFor(() => expect(within(dialog).getByLabelText<HTMLInputElement>(az['payment.date']).value).toBe(TODAY))
    const shop = await within(dialog).findByLabelText(az['expense.shop'])
    expect(dialog.querySelector('.till-after')).toBeNull()

    fireEvent.change(shop, { target: { value: 'w-2' } })
    type(dialog, '100')
    expect(text(dialog.querySelector('.till-after'))).toMatch(/Nərimanov.*900,00.*800,00/)
    submit(dialog)

    expect(await within(dialog).findByText(az['supplierPayments.pay.recorded'])).toBeTruthy()
    expect(sent[0].body.warehouseId).toBe('w-2')
  })

  it('keeps promising what the till will hold after a plain refusal', async () => {
    serveSuppliers({ answer: () => refusal('payments.date_invalid') })
    const { dialog } = await open()
    type(dialog, '100')
    submit(dialog)

    expect((await within(dialog).findByRole('alert')).textContent).toContain(az['supplierPayments.pay.notRecorded'])
    expect(text(dialog.querySelector('.till-after'))).toMatch(/1 450,00.*1 350,00/)
  })
})

/* Decision 222 (ERPCO-1035): cash above what the program has in the till is asked about before it is sent. */
describe('paying more cash than the till holds', () => {
  const button = (name: string | RegExp) => screen.getByRole('button', { name })
  const short = () => [till('w-1', 'Gənclik', { balance: '150.00' })]

  it('asks first, sends nothing, and keeps what was typed on the way back', async () => {
    const { sent } = serveSuppliers({ tills: short() })
    const { dialog } = await open()
    type(dialog, '500')
    // The warning under the till stays as it was.
    expect(text(dialog.querySelector('.till-after'))).toMatch(/150,00.*350,00/)
    submit(dialog)

    const asked = screen.getByRole('dialog')
    expect(within(asked).getByText('Gənclik kassasında bu qədər pul yoxdur.')).toBeTruthy()
    expect(text(asked.querySelector('.dialog-summary'))).toMatch(/150,00.*Alfa MMC.*500,00.*350,00/)
    // A second Enter lands on the owner's money, never on the payment.
    expect(document.activeElement).toBe(button(az['supplierPayments.pay.ask.owner']))
    expect(sent).toEqual([])

    fireEvent.click(button(az['supplierPayments.pay.ask.back']))
    expect(amount(screen.getByRole('dialog')).value).toMatch(/^500(,00)?$/)
    expect(document.activeElement).toBe(amount(screen.getByRole('dialog')))
    expect(sent).toEqual([])
  })

  it('pays anyway when that is chosen', async () => {
    const { sent } = serveSuppliers({ tills: short() })
    const { dialog } = await open()
    type(dialog, '500')
    submit(dialog)
    fireEvent.click(button(/^Yenə də ödə: 500,00/))

    expect(await screen.findByText(az['supplierPayments.pay.recorded'])).toBeTruthy()
    expect(sent.map(({ path, body }) => [path, body.amount])).toEqual([['/api/payments/supplier-payments', '500']])
  })

  it("records the owner's money from the question, reads the till again, and pays only on a new Save", async () => {
    const tills = short()
    const { sent } = serveSuppliers({
      tills,
      answer: (write) => {
        if (!write.path.endsWith('/owner-money')) return json(supplierPayment('1', { date: TODAY }), 201)
        tills[0] = { ...tills[0], balance: '500.00' }
        return json(ownerMoney('1', { date: TODAY, amount: '350.00' }), 201)
      },
    })
    const { dialog } = await open()
    type(dialog, '500')
    submit(dialog)
    fireEvent.click(button(az['supplierPayments.pay.ask.owner']))

    const owner = await screen.findByRole('dialog', { name: az['ownerMoney.title'] })
    expect(within(owner).getByLabelText<HTMLInputElement>(az['ownerMoney.in']).checked).toBe(true)
    expect(amount(owner).value).toBe('')
    expect(document.activeElement).toBe(amount(owner))
    await waitFor(() => expect(within(owner).getByLabelText<HTMLInputElement>(az['payment.date']).value).toBe(TODAY))
    fireEvent.click(button(/^Çatışmayan: 350,00/))
    fireEvent.submit(owner.querySelector('form')!)

    expect(await screen.findByText(/^Sahibkarın pulu qeydə alındı: 350,00/, { exact: false })).toBeTruthy()
    const form = screen.getByRole('dialog')
    expect(amount(form).value).toMatch(/^500(,00)?$/)
    await waitFor(() => expect(text(form.querySelector('.till-after'))).toMatch(/500,00.*0,00/))
    expect(sent).toHaveLength(1)
    expect(sent[0]).toMatchObject({ path: '/api/payments/owner-money', body: { direction: 'in', amount: '350.00', date: TODAY } })
    submit(form)

    expect(await screen.findByText(az['supplierPayments.pay.recorded'])).toBeTruthy()
    expect(sent[1]).toMatchObject({ path: '/api/payments/supplier-payments', body: { amount: '500' } })
  })

  it.each([
    // The server refuses this member itself (decision 193).
    ['a member limited to shops', { restrictLocations: true, warehouseIds: ['w-1'] }, 'cash'],
    ['a bank payment', {}, 'bank'],
  ])('does not ask for %s', async (_, extra, from) => {
    member.extra = extra
    const { sent } = serveSuppliers({ tills: short() })
    const { dialog } = await open()
    if (from === 'bank') fireEvent.change(within(dialog).getByLabelText(az['expense.from']), { target: { value: 'bank' } })
    type(dialog, '500')
    submit(dialog)

    await waitFor(() => expect(sent[0]?.body).toMatchObject({ method: from, amount: '500' }))
  })
})
