import { act, cleanup, fireEvent, screen, waitFor, within } from '@testing-library/react'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { resetUnsavedChanges } from '../unsaved'
import az from '../locales/az.json'
import { ActionKeys } from '../sales/actionKeys'
import { InvoiceForm } from './InvoiceForm'
import { RefundDialog } from './RefundDialog'
import { json, posted, stubApi, wrap } from './testing'

/* Money back to the buyer (GH #95, W2): who is offered it, what the window sends and where a refusal is said. */

const session = vi.hoisted(() => ({ permissions: [] as string[] }))
vi.mock('../auth/AuthProvider', () => ({
  useAuth: () => ({ user: { userId: 'u-1', tenantId: 't-a', permissions: session.permissions } }),
}))
vi.mock('./ReferenceSelect', async () => await import('./testingSelect'))
vi.mock('../metadata/useRecordNames', () => ({ useRecordNames: () => ({ 'p-1': 'Süd 1 L' }) }))

const REFUNDS = '/api/payments/refunds'
const PAYMENTS = '/api/payments/payments'
const RECEIVABLE = '/api/payments/receivables/i-1'
const WAREHOUSES = '/api/inventory/warehouses'
// The stubbed calendar answers the device's UTC date.
const TODAY = new Date().toISOString().slice(0, 10)

const shop = (id: string, name: string) => ({ id, code: id, name, isActive: true })
const TWO = [shop('w-1', 'Gənclik'), shop('w-2', 'Nərimanov')]

const owes = (patch: Record<string, unknown> = {}) => ({
  invoiceId: 'i-1',
  gross: '236.00',
  credited: '59.00',
  paid: '236.00',
  outstanding: '-59.00',
  refundable: '59.00',
  latestDocumentDate: '2026-01-21',
  currency: 'AZN',
  ...patch,
})

const refusal = (code: string, status = 409) => () => json(status, { title: 'Refused.', code })

beforeEach(() => {
  resetUnsavedChanges()
  session.permissions = ['sales.read', 'payments.read', 'payments.refund', 'inventory.read']
})
afterEach(() => {
  cleanup()
  vi.unstubAllGlobals()
})

async function open({
  receivable = () => json(200, owes()),
  refund = () => json(201, { id: 'ref-1' }),
  warehouses = () => json(200, TWO),
  number,
  payments = [],
  otherPayments = [],
  orderId,
  advances,
}: {
  receivable?: () => Response
  refund?: () => Response
  warehouses?: () => Response
  number?: string
  payments?: ReadonlyArray<{ method: string; amount: string }>
  /** The payments of any invoice but the one on screen. */
  otherPayments?: ReadonlyArray<{ method: string; amount: string }>
  orderId?: string
  advances?: object
} = {}) {
  const api = stubApi({
    [`GET ${RECEIVABLE}`]: receivable,
    [`GET ${WAREHOUSES}`]: warehouses,
    [`POST ${REFUNDS}`]: refund,
    [`GET ${PAYMENTS}`]: () => json(200, api.calls.at(-1)?.query.get('invoiceId') === 'i-1' ? payments : otherPayments),
    ...(advances && { [`GET /api/payments/orders/${orderId}/advances`]: () => json(200, advances) }),
  })
  const refunded = vi.fn()
  wrap(<RefundDialog invoiceId="i-1" orderId={orderId} number={number} warehouseId="w-1" keys={new ActionKeys()} onRefunded={refunded} onClose={() => undefined} />)
  const dialog = await screen.findByRole('dialog', { name: 'Pulu qaytar' })
  await waitFor(() => expect(dialog.querySelector('.dialog-summary')).not.toBeNull())
  await act(async () => {
    await new Promise((resolve) => setTimeout(resolve, 0))
  })
  return { api, dialog, refunded }
}

const method = (dialog: HTMLElement) => within(dialog).getByRole<HTMLSelectElement>('combobox', { name: 'Üsul' })
const till = (dialog: HTMLElement) => within(dialog).queryByRole<HTMLSelectElement>('combobox', { name: 'Kassa' })
const amount = (dialog: HTMLElement) => within(dialog).getByRole<HTMLInputElement>('textbox', { name: 'Məbləğ' })
const date = (dialog: HTMLElement) => dialog.querySelector<HTMLInputElement>('input[type="date"]')!
const set = (field: HTMLElement, value: string) => fireEvent.change(field, { target: { value } })
const give = (dialog: HTMLElement) => within(dialog).getByRole<HTMLButtonElement>('button', { name: 'Pulu qaytar' })

describe('the money-back window', () => {
  it('shows what is owed back, starts at cash with that sum filled in', async () => {
    const { dialog } = await open()
    expect(dialog.querySelector('.dialog-summary-total')?.textContent).toMatch(/^Alıcıya qaytarılmalı59,00/)
    expect(method(dialog).value).toBe('cash')
    expect(amount(dialog).value).toMatch(/^59[.,]00$/)
    expect(dialog.textContent).toContain('ErpCore fiskal çek vermir.')
  })

  it('puts the cursor on the money button once the sum has arrived, so that Enter gives it back', async () => {
    const { dialog } = await open()
    expect(document.activeElement).toBe(give(dialog))
    cleanup()
    const none = await open({ receivable: () => json(200, owes({ outstanding: '0.00', refundable: '0.00' })) })
    expect(document.activeElement).not.toBe(give(none.dialog))
  })

  it('takes the cursor from nobody who has gone to a field before the sum arrived', async () => {
    let answer: (response: Response) => void = () => undefined
    stubApi({
      [`GET ${RECEIVABLE}`]: () => new Promise<Response>((resolve) => (answer = resolve)),
      [`GET ${WAREHOUSES}`]: () => json(200, TWO),
    })
    wrap(<RefundDialog invoiceId="i-1" warehouseId="w-1" keys={new ActionKeys()} onRefunded={() => undefined} onClose={() => undefined} />)
    const dialog = await screen.findByRole('dialog', { name: 'Pulu qaytar' })
    act(() => method(dialog).focus())

    await act(async () => answer(json(200, owes())))

    await waitFor(() => expect(amount(dialog).value).not.toBe(''))
    expect(document.activeElement).toBe(method(dialog))
  })

  it('fills in the most that can still be given, and nothing when nothing can', async () => {
    const some = await open({ receivable: () => json(200, owes({ refundable: '20.00' })) })
    expect(amount(some.dialog).value).toMatch(/^20[.,]00$/)
    cleanup()
    const none = await open({ receivable: () => json(200, owes({ outstanding: '0.00', refundable: '0.00' })) })
    expect(amount(none.dialog).value).toBe('')
  })

  it('shows today for cash, read-only, and sends no date', async () => {
    const { api, dialog, refunded } = await open()
    expect(date(dialog).value).toBe(TODAY)
    expect(date(dialog).readOnly).toBe(true)
    set(amount(dialog), '59,00')
    fireEvent.click(give(dialog))
    await waitFor(() => expect(refunded).toHaveBeenCalled())
    const sent = api.sent('POST', REFUNDS)[0]
    expect(sent.body).toEqual({ invoiceId: 'i-1', method: 'cash', amount: '59.00', warehouseId: 'w-1' })
    expect(sent.key).toBeTruthy()
  })

  it('sends the date chosen for a card, and cash keeps to today after it', async () => {
    const { api, dialog, refunded } = await open()
    set(method(dialog), 'card')
    expect(date(dialog).readOnly).toBe(false)
    expect(dialog.textContent).toContain('21.01.2026 tarixindən')
    set(date(dialog), '2026-01-22')
    set(method(dialog), 'cash')
    expect(date(dialog).value).toBe(TODAY)
    set(method(dialog), 'card')
    set(amount(dialog), '10')
    fireEvent.click(give(dialog))
    await waitFor(() => expect(refunded).toHaveBeenCalled())
    expect(api.sent('POST', REFUNDS)[0].body).toMatchObject({ method: 'card', refundDate: '2026-01-22', warehouseId: 'w-1' })
  })

  it('names no till for a bank refund, also when one was chosen before', async () => {
    const { api, dialog, refunded } = await open()
    set(till(dialog)!, 'w-2')
    set(method(dialog), 'bank')
    expect(till(dialog)).toBeNull()
    set(amount(dialog), '10')
    fireEvent.click(give(dialog))
    await waitFor(() => expect(refunded).toHaveBeenCalled())
    expect(api.sent('POST', REFUNDS)[0].body).not.toHaveProperty('warehouseId')
    expect(api.sent('POST', REFUNDS)[0].body).toHaveProperty('refundDate', TODAY)
  })

  it('says after a lost answer that it is not known whether it was recorded, also after the method is changed', async () => {
    let figures = owes()
    const { dialog } = await open({
      receivable: () => json(200, figures),
      refund: () => {
        figures = owes({ paid: '177.00', outstanding: '0.00', refundable: '0.00' })
        throw new TypeError('Failed to fetch')
      },
    })
    set(amount(dialog), '59')
    fireEvent.click(give(dialog))
    await within(dialog).findByText(az['lost.checkFigures'])
    const said = within(dialog).getByRole('alert').textContent
    expect(said).toContain(az['lost.unknown'])
    expect(said).not.toContain('Pul qaytarılmadı')
    expect(dialog.querySelector('.dialog-summary')?.textContent).toContain('177,00')
    set(method(dialog), 'card')
    expect(within(dialog).getByRole('alert').textContent).toContain(az['lost.unknown'])
  })

  it('shows no old figures when they cannot be read again after a lost answer', async () => {
    let offline = false
    const { dialog } = await open({
      receivable: () => {
        if (offline) throw new TypeError('Failed to fetch')
        return json(200, owes())
      },
      refund: () => {
        offline = true
        throw new TypeError('Failed to fetch')
      },
    })
    set(amount(dialog), '59')
    fireEvent.click(give(dialog))
    await within(dialog).findByText(az['lost.checkList'])
    await waitFor(() => expect(dialog.querySelector('.dialog-summary')).toBeNull())
  })

  it('sends nothing without an amount', async () => {
    const { api, dialog } = await open()
    set(amount(dialog), '')
    fireEvent.click(give(dialog))
    // Cash is always today: only the amount is lacking, and the cursor goes to it.
    await within(dialog).findByText('Məbləği daxil edin.')
    expect(document.activeElement).toBe(amount(dialog))
    expect(api.sent('POST', REFUNDS)).toHaveLength(0)
  })

  it('says under the amount that what was typed is not a number', async () => {
    const { dialog } = await open({ refund: refusal('payments.amount_format') })
    set(amount(dialog), 'abc')
    fireEvent.click(give(dialog))

    await waitFor(() => expect(amount(dialog).getAttribute('aria-invalid')).toBe('true'))
    expect(amount(dialog).getAttribute('aria-describedby')).toBe(dialog.querySelector('.field-refusal')?.id)
  })

  it('says under the amount that it is too much, and how much may be given by now', async () => {
    let now = owes()
    const { dialog } = await open({ receivable: () => json(200, now), refund: refusal('payments.exceeds_overpaid') })
    // Someone else gave money back since the window was opened.
    now = owes({ outstanding: '-20.00', refundable: '20.00', paid: '197.00' })
    set(amount(dialog), '59')
    fireEvent.click(give(dialog))
    const text = await within(dialog).findByText('Alıcıya qaytarılmalı məbləğdən artıq pul qaytarmaq olmaz.')
    expect(dialog.querySelector('.field-refusal')?.textContent).toMatch(/Ən çoxu: 20,00/)
    expect(amount(dialog).getAttribute('aria-invalid')).toBe('true')
    expect(amount(dialog).getAttribute('aria-describedby')).toBe(text.closest('.field-refusal')!.id)
    await waitFor(() => expect(document.activeElement).toBe(amount(dialog)))
    expect(dialog.querySelector('.dialog-summary-total')?.textContent).toMatch(/20,00/)
  })

  // Decision 174: which invoice, the most and what was typed, said once.
  it.each([
    ['20.00', 'FS-7: ən çoxu 20,00\u00a0₼ qaytarmaq olar, siz 59,00\u00a0₼ yazmısınız. Daha kiçik məbləğ yazın.'],
    ['0.00', 'FS-7 üzrə alıcıya qaytarılmalı məbləğ yoxdur.'],
  ])('names the invoice when more was typed than may be given back, %s by now', async (refundable, said) => {
    let now = owes()
    const { dialog } = await open({ number: 'FS-7', receivable: () => json(200, now), refund: refusal('payments.exceeds_overpaid') })
    now = owes({ refundable })
    set(amount(dialog), '59')
    fireEvent.click(give(dialog))
    await within(dialog).findByText(said, { normalizer: (value) => value })
    expect(dialog.querySelector('.field-refusal')?.textContent).not.toContain('Ən çoxu:')
  })

  // Decision 174: which invoice, how much may still go back in cash and what was typed.
  it.each([
    ['20.00', 'FS-7: nağd ən çoxu 20,00\u00a0₼ qaytarmaq olar, siz 59,00\u00a0₼ yazmısınız. Ən çoxu 20,00\u00a0₼ yazın, qalanını kart və ya bank ilə qaytarın.'],
    ['0.00', 'FS-7: nağd alınan puldan qaytarılmalı heç nə qalmayıb, siz isə 59,00\u00a0₼ yazmısınız. Pulu kart və ya bank ilə qaytarın.'],
    // Who may not read payments is sent no sum, so none is said.
    [undefined, 'FS-7: siz 59,00\u00a0₼ yazmısınız, bu isə hələ nağd qaytarıla biləndən çoxdur. Daha kiçik məbləğ yazın və ya pulu kart yaxud bank ilə qaytarın.'],
  ])('says at the amount how much cash may still go back, %s', async (most, said) => {
    const { dialog } = await open({
      number: 'FS-7',
      refund: () => json(409, { title: 'Refused.', code: 'payments.cash_above_taken', ...(most && { most, currency: 'AZN' }) }),
    })
    set(amount(dialog), '59')
    fireEvent.click(give(dialog))
    await within(dialog).findByText(said, { normalizer: (value) => value })
    expect(dialog.querySelector('.field-refusal')?.textContent).not.toContain('Ən çoxu:')
    expect(amount(dialog).getAttribute('aria-invalid')).toBe('true')
  })

  it('says under the date that it is too early, with the earliest one', async () => {
    const { dialog } = await open({ refund: refusal('payments.refund_date_early') })
    set(method(dialog), 'bank')
    set(date(dialog), '2026-01-19')
    set(amount(dialog), '10')
    fireEvent.click(give(dialog))
    await within(dialog).findByText('Tarix bu qaimənin son ödənişindən, kredit qaiməsindən və ya pul qaytarılmasının ləğvindən əvvəl ola bilməz.')
    expect(dialog.querySelector('.field-refusal')?.textContent).toContain('Ən erkən tarix: 21.01.2026')
    expect(date(dialog).getAttribute('aria-invalid')).toBe('true')
    expect(amount(dialog).getAttribute('aria-invalid')).toBeNull()

    set(method(dialog), 'cash')
    expect(dialog.querySelector('.field-refusal')).toBeNull()
  })

  it('says under the date that the period is closed, with the day the books are closed to', async () => {
    const { dialog } = await open({
      refund: () => json(400, { title: 'Refused.', code: 'identity.period_closed', closedUntil: '2026-01-31' }),
    })
    set(method(dialog), 'bank')
    set(amount(dialog), '10')
    fireEvent.click(give(dialog))

    await within(dialog).findByText(/Dövr 31\.01\.2026 tarixinədək bağlıdır/)
    expect(dialog.querySelector('.field-refusal')?.textContent).toContain('31.01.2026')
    expect(date(dialog).getAttribute('aria-invalid')).toBe('true')
    expect(amount(dialog).getAttribute('aria-invalid')).toBeNull()
  })

  it('cannot be sent while a document of the invoice is dated after today, and says from when', async () => {
    const { api, dialog } = await open({ receivable: () => json(200, owes({ latestDocumentDate: '2999-03-04' })) })
    expect(dialog.textContent).toContain('bu gündən sonrakı tarixli ödəniş')
    expect(dialog.textContent).toContain('Həmin tarix: 04.03.2999')
    expect(give(dialog).disabled).toBe(true)
    set(amount(dialog), '10')
    fireEvent.submit(dialog.querySelector('form')!)
    expect(api.sent('POST', REFUNDS)).toHaveLength(0)
  })

  it('wraps a refusal about no field, keeps the key when the answer is lost and takes a new one after a refusal', async () => {
    let answer: () => Response = () => json(500, { title: 'Lost.' })
    const { api, dialog } = await open({ refund: () => answer() })
    set(amount(dialog), '10')
    fireEvent.click(give(dialog))
    await waitFor(() => expect(give(dialog).disabled).toBe(false))
    answer = refusal('payments.invoice_not_found', 404)
    fireEvent.click(give(dialog))
    await within(dialog).findByText(/Pul qaytarılmadı: /)
    await waitFor(() => expect(give(dialog).disabled).toBe(false))
    fireEvent.click(give(dialog))
    await waitFor(() => expect(api.sent('POST', REFUNDS)).toHaveLength(3))
    const keys = api.sent('POST', REFUNDS).map((call) => call.key)
    expect(keys[1]).toBe(keys[0])
    expect(keys[2]).not.toBe(keys[1])
  })

  it('says under the till that one must be chosen', async () => {
    const { dialog } = await open({ refund: refusal('payments.till_required', 400) })
    set(amount(dialog), '10')
    fireEvent.click(give(dialog))
    await within(dialog).findByText('Pulu qəbul edən və ya verən kassanı seçin.')
    expect(till(dialog)!.getAttribute('aria-invalid')).toBe('true')
    expect(dialog.textContent).not.toContain('Pul qaytarılmadı')
  })
})

describe('the way the money-back window starts on (ERPCO-1022)', () => {
  const card = (value: string) => ({ method: 'card', amount: value })
  const cash = (value: string) => ({ method: 'cash', amount: value })
  const bank = (value: string) => ({ method: 'bank', amount: value })

  it.each([
    ['a sale paid by card', [card('236.00')], 'card'],
    ['a sale paid by bank', [bank('236.00')], 'bank'],
    ['a sale paid in cash', [cash('236.00')], 'cash'],
    ['both, with cash enough for the sum', [card('136.00'), cash('100.00')], 'cash'],
    ['both, with cash short of the sum', [card('200.00'), cash('36.00')], 'card'],
    ['card and bank, the bank took more', [card('36.00'), bank('200.00')], 'bank'],
    ['cash already given back', [cash('100.00'), cash('-100.00'), card('136.00')], 'card'],
  ])('%s', async (_, payments, expected) => {
    const { api, dialog } = await open({ payments })
    expect(method(dialog).value).toBe(expected)
    expect(api.sent('GET', PAYMENTS)[0].query.get('invoiceId')).toBe('i-1')
  })

  it('sends the refund of a card sale by card with no further choice', async () => {
    const { api, dialog, refunded } = await open({ payments: [card('236.00')] })
    fireEvent.click(give(dialog))
    await waitFor(() => expect(refunded).toHaveBeenCalled())
    expect(api.sent('POST', REFUNDS)[0].body).toMatchObject({ method: 'card', amount: '59.00', refundDate: TODAY })
  })

  const advance = (paidBy: string, held = '0.00') => ({
    currency: 'AZN',
    held,
    canTake: '0.00',
    rows: [{ id: 'a-1', kind: 'received', date: TODAY, method: paidBy, amount: '236.00', currency: 'AZN' }],
    applications: [{ id: 'u-1', invoiceId: 'i-1', date: TODAY, amount: '236.00' }],
  })

  it.each(['card', 'cash'])('counts an order advance taken by %s', async (paidBy) => {
    const { dialog } = await open({ orderId: 'o-1', advances: advance(paidBy) })
    expect(method(dialog).value).toBe(paidBy)
  })

  it('does not count order cash that another invoice of the order has given back', async () => {
    const half = (id: string, invoiceId: string) => ({ id, invoiceId, date: TODAY, amount: '100.00' })
    const taken = (id: string, paidBy: string) => ({ id, kind: 'received', date: TODAY, method: paidBy, amount: '100.00', currency: 'AZN' })
    const { dialog } = await open({
      orderId: 'o-1',
      advances: { currency: 'AZN', held: '0.00', canTake: '0.00', rows: [taken('a-1', 'cash'), taken('a-2', 'card')], applications: [half('u-1', 'i-1'), half('u-2', 'i-2')] },
      otherPayments: [cash('-100.00')],
    })
    await waitFor(() => expect(method(dialog).value).toBe('card'))
  })

  it('keeps a way chosen by hand before the payments arrived', async () => {
    let answer: (response: Response) => void = () => undefined
    const api = stubApi({
      [`GET ${RECEIVABLE}`]: () => json(200, owes()),
      [`GET ${PAYMENTS}`]: () => new Promise<Response>((resolve) => (answer = resolve)),
      [`GET ${WAREHOUSES}`]: () => json(200, TWO),
    })
    wrap(<RefundDialog invoiceId="i-1" warehouseId="w-1" keys={new ActionKeys()} onRefunded={() => undefined} onClose={() => undefined} />)
    const dialog = await screen.findByRole('dialog', { name: 'Pulu qaytar' })
    await waitFor(() => expect(api.sent('GET', PAYMENTS)).toHaveLength(1))
    set(method(dialog), 'bank')

    await act(async () => answer(json(200, [card('236.00')])))

    await waitFor(() => expect(amount(dialog).value).not.toBe(''))
    expect(method(dialog).value).toBe('bank')
  })
})

describe('the money-back band on the invoice', () => {
  async function invoice(receivable: ReturnType<typeof owes>) {
    let now = receivable
    const api = stubApi({
      'GET /api/sales/invoices/i-1': () => json(200, posted()),
      [`GET ${RECEIVABLE}`]: () => json(200, now),
      [`POST ${REFUNDS}`]: () => {
        now = owes({ outstanding: '0.00', refundable: '0.00', paid: '177.00' })
        return json(201, { id: 'ref-1' })
      },
    })
    wrap(<InvoiceForm id="i-1" onClose={() => undefined} />)
    // The balance is in when the line under the totals is.
    await waitFor(() => expect(document.querySelector('.paid-line-mark')).not.toBeNull())
    return api
  }
  const band = () => document.querySelector<HTMLElement>('.refund-band')

  it('is offered with the amount to a member who may give money back, and goes once it is given', async () => {
    await invoice(owes())
    expect(band()!.textContent).toMatch(/^Alıcıya qaytarılmalı: 59,00/)
    // The phone's line under the status would say the same amount a second time.
    expect(document.querySelector('.paid-line-top')).toBeNull()

    fireEvent.click(within(band()!).getByRole('button', { name: 'Pulu qaytar' }))
    const dialog = await screen.findByRole('dialog', { name: 'Pulu qaytar' })
    set(amount(dialog), '59')
    fireEvent.click(give(dialog))
    await screen.findByText('Pulun qaytarılması qeydə alındı.')
    await waitFor(() => expect(band()).toBeNull())
  })

  it('is not offered without payments.refund, though the line still says what is owed', async () => {
    session.permissions = ['sales.read', 'payments.read', 'payments.write', 'payments.reverse']
    await invoice(owes())
    expect(band()).toBeNull()
    expect(document.querySelector('.paid-line-top')?.textContent).toContain('Alıcıya qaytarılmalı')
  })

  it.each(['0.00', '23.60', '-0.00'])('is not offered when the outstanding amount is %s', async (outstanding) => {
    await invoice(owes({ outstanding }))
    expect(band()).toBeNull()
  })
})
