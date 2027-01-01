import { act, cleanup, fireEvent, screen, waitFor } from '@testing-library/react'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import type { Payment } from '../journal/api'
import az from '../locales/az.json'
import { PaidNotice } from './PaidNotice'
import type { ReceiptOf } from './readReceipt'
import { json, posted, stubApi, wrap } from './testing'

/* The receipt of a payment (ERPCO-772): two copies on one sheet, and never one with a part missing. */

const payment: Payment = {
  id: 'pay-1',
  invoiceId: 'i-1',
  paymentDate: '2026-12-27',
  method: 'cash',
  amount: '20.00',
  currency: 'AZN',
  kind: 'payment',
  createdAt: '2026-12-27T08:05:00Z',
  employeeName: 'Aysel Məmmədova',
}
const INVOICE = 'GET /api/sales/invoices/i-1'
const OWED = 'GET /api/payments/receivables/i-1'
const PAYMENTS = 'GET /api/payments/payments'
const DEBTS = 'GET /api/payments/opening-debts'
const TAKE = 'GET /api/payments/payments/pay-1/take'
/** A take of one payment, by a customer who owes `stillOwed` in all. */
const alone = (stillOwed: string | null = null) => () => json(200, { customerName: null, amount: '20.00', stillOwed, documents: [] })
const answers = {
  [TAKE]: alone(),
  [PAYMENTS]: () => json(200, [payment]),
  [INVOICE]: () => json(200, posted()),
  [OWED]: () => json(200, { invoiceId: 'i-1', gross: '23.60', credited: '0.00', paid: '20.00', outstanding: '3.60', currency: 'AZN' }),
}

const printed = vi.fn()
beforeEach(() => {
  printed.mockReset()
  vi.stubGlobal('print', printed)
})
afterEach(() => {
  cleanup()
  vi.unstubAllGlobals()
})

const offer = (of: ReceiptOf = { payment }) => wrap(<PaidNotice of={of} onClose={() => undefined} />)
const press = () => fireEvent.click(screen.getByRole('button', { name: az['print.receipt.action'] }))
const isPrinted = (times = 1) => waitFor(() => expect(printed).toHaveBeenCalledTimes(times))
const copies = () => [...document.querySelectorAll('.print-copy')].map((copy) => copy.textContent!.replace(/\s/g, ' '))
/** Time enough for a print that must not come. */
const settle = () => act(async () => void (await new Promise((resolve) => setTimeout(resolve, 30))))

describe('the receipt of a payment', () => {
  it('has the same facts for the buyer and for the shop, and says it is no fiscal receipt', async () => {
    stubApi(answers)
    offer()
    press()
    await isPrinted()

    const [buyer, shop] = copies()
    for (const copy of [buyer, shop]) {
      expect(copy).toContain('Demo Müştəri MMC')
      expect(copy).toMatch(/Ödənilən məbləğ20,00 ₼/)
      expect(copy).toContain('INV/2026/000001 · 05.12.2026 · 23,60 ₼')
      // Printed right after the payment too, the debt says as of when.
      expect(copy).toMatch(/Qalıq borc3,60 ₼ \(\d\d\.\d\d\.\d{4} \d\d:\d\d tarixinə\)/)
      expect(copy).toContain('Aysel Məmmədova')
      expect(copy).toContain(az['print.receipt.paidBy'])
      expect(copy).toContain(az['print.receipt.receivedBy'])
      expect(copy).toContain(az['print.receipt.notFiscal'])
    }
    expect(buyer).toContain(az['print.receipt.buyerCopy'])
    expect(shop).toContain(az['print.receipt.shopCopy'])
    expect(copies()).toHaveLength(2)

    fireEvent(window, new Event('afterprint'))
    expect(document.querySelector('.print-sheet')).toBeNull()
  })

  it('lists the goods of the invoice paid (ERPCO-1026)', async () => {
    stubApi(answers)
    offer()
    press()
    await isPrinted()

    for (const copy of copies()) {
      for (const { productName } of posted().lines) expect(copy).toContain(productName!)
    }
  })

  it('waits for a slow answer, and prints once by itself when it is there', async () => {
    let answer!: (response: Response) => void
    stubApi({ ...answers, [OWED]: () => new Promise<Response>((resolve) => (answer = resolve)) })
    offer()
    press()
    await screen.findByText(az['print.receipt.waiting'])
    await settle()
    expect(printed).not.toHaveBeenCalled()

    await act(async () => answer(answers[OWED]()))
    await isPrinted()
    expect(copies()[0]).toMatch(/Qalıq borc3,60/)
    expect(screen.queryByText(az['print.receipt.waiting'])).toBeNull()
  })

  it('prints nothing when it cannot be read, says that the payment stands, and reads again at the next press', async () => {
    let online = false
    stubApi({ ...answers, [INVOICE]: () => (online ? json(200, posted()) : json(500, { title: 'Down' })) })
    offer()
    press()

    expect((await screen.findByRole('alert')).textContent).toBe(az['print.receipt.failed'])
    await settle()
    expect(printed).not.toHaveBeenCalled()

    online = true
    press()
    await isPrinted()
    expect(copies()).toHaveLength(2)
    expect(screen.queryByRole('alert')).toBeNull()
  })

  it('puts the money of one take on one paper, with every document and what the customer still owes', async () => {
    const paid = (paymentId: string, kind: string, number: string, amount: string) => ({ paymentId, kind, documentId: paymentId, number, amount })
    const api = stubApi({
      ...answers,
      [TAKE]: () =>
        json(200, {
          customerName: 'Alıcı 7',
          amount: '75.40',
          stillOwed: '10.00',
          documents: [paid('pay-0', 'opening_debt', 'KB-12', '55.40'), paid('pay-1', 'invoice', 'INV/2026/000001', '20.00')],
        }),
    })
    offer()
    press()
    await isPrinted()

    for (const copy of copies()) {
      expect(copy).toContain('Alıcı 7')
      expect(copy).toContain('Ödənilən məbləğ75,40 ₼')
      expect(copy).toContain(`${az['print.receipt.paidDocuments']}Köhnə borc KB-1255,40 ₼INV/2026/00000120,00 ₼`)
      expect(copy).toContain(`${az['print.receipt.owedInAll']}10,00 ₼`)
      expect(copy).toMatch(/10,00 ₼ \(\d\d\.\d\d\.\d{4} \d\d:\d\d tarixinə\)/)
      expect(copy).not.toContain(az['print.receipt.left'])
      expect(copy).not.toContain(az['print.receipt.forInvoice'])
    }
    expect(copies()).toHaveLength(2)
    expect(api.calls.some((call) => call.path.includes('/invoices/'))).toBe(false)
  })

  it.each([
    ['says', '13.60', true],
    ['does not say', '3.60', false],
  ])('%s what the customer owes in all when that is %s and 3.60 is left on this invoice', async (_, stillOwed, said) => {
    stubApi({ ...answers, [TAKE]: alone(stillOwed) })
    offer()
    press()
    await isPrinted()

    expect(copies()[0]).toMatch(/Qalıq borc3,60 ₼/)
    expect(copies()[0].includes(`${az['print.receipt.owedInAll']}13,60 ₼`)).toBe(said)
    expect(copies()[0].includes(az['print.receipt.owedInAll'])).toBe(said)
  })

  it('leaves out what is left to pay for someone who may not see it', async () => {
    stubApi({ ...answers, [OWED]: () => json(403, { title: 'Forbidden' }) })
    offer()
    press()
    await isPrinted()

    expect(copies()[0]).toContain('INV/2026/000001')
    expect(copies()[0]).not.toContain(az['print.receipt.left'])
  })

  it('names the customer order for money taken in advance, and reads no invoice', async () => {
    const api = stubApi()
    offer({ payment: { ...payment, kind: 'advance', invoiceId: null, orderId: 'o-1', orderNumber: 'SF/2026/0007' }, customer: 'Alıcı 7' })
    press()
    await isPrinted()

    expect(copies()[0]).toContain('SF/2026/0007')
    expect(copies()[0]).toContain('Alıcı 7')
    expect(copies()[0]).not.toContain(az['print.receipt.left'])
    expect(api.calls.some((call) => call.path.includes('/invoices/'))).toBe(false)
  })

  it('is printed from the payment itself for a member who may not read the old debts', async () => {
    const paid: Payment = { ...payment, invoiceId: null, openingDebtId: 'od-1', oldNumber: 'KÖHNƏ-7', customerName: 'Alıcı 7' }
    stubApi({ [TAKE]: alone(), [PAYMENTS]: () => json(200, [paid]), [DEBTS]: () => json(403, { title: 'Forbidden' }) })
    offer({ payment: paid })
    press()
    await isPrinted()

    expect(copies()[0]).toContain('Alıcı 7')
    expect(copies()[0]).toContain('KÖHNƏ-7')
    expect(copies()[0]).toMatch(/20,00 ₼/)
    expect(copies()[0]).not.toContain(az['print.receipt.left'])
  })

  it.each<[string, ReceiptOf]>([
    ['on an invoice', { payment }],
    ['with the sale itself', { invoiceId: 'i-1' }],
  ])('is not printed once the payment taken %s was reversed elsewhere, and says so', async (_, of) => {
    stubApi({ ...answers, [PAYMENTS]: () => json(200, [{ ...payment, reversedById: 'undo-1' }]) })
    offer(of)
    press()

    expect((await screen.findByRole('alert')).textContent).toBe(az['print.receipt.reversed'])
    await settle()
    expect(printed).not.toHaveBeenCalled()
  })

  it('leaves Ctrl+P to the page once it could not be read', async () => {
    stubApi({ ...answers, [INVOICE]: () => json(500, { title: 'Down' }) })
    offer()
    press()
    await screen.findByRole('alert')

    expect(fireEvent.keyDown(window, { ctrlKey: true, key: 'p', code: 'KeyP' })).toBe(true)
    fireEvent(window, new Event('beforeprint'))
    expect(document.querySelector('.print-sheet')).toBeNull()
  })

  it('keeps to the day of the payment when it was recorded on another', async () => {
    const earlier = { ...payment, paymentDate: '2026-12-20' }
    stubApi({ ...answers, [PAYMENTS]: () => json(200, [earlier]) })
    offer({ payment: earlier })
    press()
    await isPrinted()

    expect(copies()[0]).toContain('20.12.2026')
    expect(copies()[0]).not.toContain('27.12.2026')
  })
})
