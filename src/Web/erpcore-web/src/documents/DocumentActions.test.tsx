import az from '../locales/az.json'
import { cleanup, fireEvent, screen, waitFor, within } from '@testing-library/react'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { DisplayFormatProvider } from '../i18n/displayFormat'
import type { DisplayFormat } from '../i18n/format'
import { presetOf } from '../i18n/presets'
import { resetUnsavedChanges } from '../unsaved'
import { InvoiceForm } from './InvoiceForm'
import { json, line, posted, preview, stored, stubApi, wrap } from './testing'

// An admin is signed in: what each right offers is rights.test.tsx.
vi.mock('../auth/AuthProvider', () => ({ useAuth: () => ({ user: { userId: 'u-1', tenantId: 't-a', permissions: ['*'] } }) }))
vi.mock('./ReferenceSelect', async () => await import('./testingSelect'))
vi.mock('../metadata/useRecordNames', () => ({
  useRecordNames: () => ({ 'p-1': 'Süd 1 L' }),
  useRecordSummaries: () => ({ 'p-1': { name: 'Süd 1 L', code: 'SD-1', unit: 'LTR' } }),
}))

beforeEach(() => resetUnsavedChanges())
afterEach(() => {
  cleanup()
  vi.unstubAllGlobals()
})

const PREVIEW = '/api/sales/invoices/preview'
// Asks whether the goods are in stock (ERPCO-993): a question, nothing is saved.
const STOCK_CHECK = '/api/sales/invoices/stock-check'
const PAYMENTS = '/api/payments/payments'
const totals = () => document.querySelector('.document-totals')!.textContent!
const button = (name: string | RegExp) => screen.getByRole('button', { name })
const type = (name: string, value: string) => fireEvent.change(screen.getByRole('textbox', { name }), { target: { value } })
const pause = () => new Promise((resolve) => setTimeout(resolve, 600))
const off = (element: HTMLElement) => element.getAttribute('aria-disabled') === 'true'
const form = (companyFormat: DisplayFormat | null = null) =>
  wrap(
    <DisplayFormatProvider companyFormat={companyFormat}>
      <InvoiceForm id="i-1" onClose={() => undefined} />
    </DisplayFormatProvider>,
  )
const opened = () => screen.findByRole('button', { name: 'Hərəkətlər' })

describe('live totals', () => {
  it('asks the server to price complete lines and shows only its amounts, without saving anything', async () => {
    const api = stubApi({ [`POST ${PREVIEW}`]: () => json(200, preview) })
    wrap(<InvoiceForm id={null} onClose={() => undefined} />)
    fireEvent.click(button('Məhsul 1'))
    await pause()
    expect(api.sent('POST', PREVIEW)).toHaveLength(0) // no price yet

    type('Qiymət 1', '10,5')
    await waitFor(() => expect(totals()).toContain('133,33'))
    expect(totals()).toContain('111,11')
    expect(totals()).toContain('22,22')
    expect(document.querySelector('tbody tr')!.textContent).toContain('133,33')
    expect(screen.getByRole('columnheader', { name: 'ƏDV 18%' })).toBeTruthy()
    expect(api.sent('POST', PREVIEW)[0].body).toMatchObject({
      customerId: '00000000-0000-0000-0000-000000000000',
      // The company's only warehouse fills in on its own (ERPCO-512).
      warehouseId: 'w-1',
      lines: [{ productId: 'p-1', quantity: '1', unitPrice: '10.5', discountPercent: '0' }],
    })
    expect(api.calls.filter((call) => call.method !== 'GET' && ![PREVIEW, STOCK_CHECK].includes(call.path))).toHaveLength(0)
  })

  it('never leaves the saved amounts beside an edited line, and says why they could not be priced', async () => {
    stubApi({
      'GET /api/sales/invoices/i-1': () => json(200, stored()),
      [`POST ${PREVIEW}`]: () => json(400, { title: 'The product is not active.' }),
    })
    form()
    await opened()
    expect(totals()).toContain('23,60')
    type('Miqdar 1', '3')
    await screen.findByText('Məbləğlər hesablanmadı: The product is not active.')
    expect(totals()).not.toContain('23,60')
    expect(totals()).toContain('—')
  })
})

describe('status and deletion mark', () => {
  it('shows the state of a marked draft and does not offer to post it', async () => {
    stubApi({ 'GET /api/sales/invoices/i-1': () => json(200, stored({ markedForDeletion: true })) })
    form()
    await opened()
    expect(screen.getByText('Silinməyə işarəli')).toBeTruthy()
    for (const name of ['Təsdiqlə', 'Təsdiqlə və bağla']) expect(off(button(name))).toBe(true)
    expect(off(button('Yadda saxla'))).toBe(false)
  })
})

describe('document movements', () => {
  const entries = {
    items: [
      {
        id: 'e-1',
        date: '2026-12-05',
        description: 'Sales invoice INV/2026/000001',
        currency: 'AZN',
        lines: [{ lineNo: 1, accountCode: '211', accountName: 'Alıcılar', debit: '23.60', credit: '0.00' }],
      },
    ],
  }
  const movements = {
    items: [
      {
        id: 'm-1',
        kind: 'issue',
        productId: 'p-1',
        warehouseName: 'Əsas anbar',
        quantity: '2.000',
        totalCost: { amount: '14.00', currency: 'AZN' },
      },
    ],
    nextCursor: null,
  }

  it('shows the journal entries and the stock movements of a posted invoice', async () => {
    const api = stubApi({
      'GET /api/sales/invoices/i-1': () => json(200, posted()),
      'GET /api/ledger/entries': () => json(200, entries),
      'GET /api/inventory/movements': () => json(200, movements),
    })
    form()
    fireEvent.click(await opened())
    const dialog = await screen.findByRole('dialog', { name: 'Hərəkətlər' })
    await within(dialog).findByText('Alıcılar')
    expect(dialog.textContent).toContain('211')
    expect(dialog.textContent).toContain('23,60')
    await within(dialog).findByText('Məxaric')
    expect(dialog.textContent).toContain('Süd 1 L')
    expect(dialog.textContent).toContain('14,00')
    for (const path of ['/api/ledger/entries', '/api/inventory/movements']) {
      const [call] = api.sent('GET', path)
      expect([call.query.get('sourceType'), call.query.get('sourceId')]).toEqual(['sales.invoice', 'i-1'])
    }
  })

  it('names the product with its code and unit, and tells a phone what each cell is (GH #967)', async () => {
    stubApi({
      'GET /api/sales/invoices/i-1': () => json(200, posted()),
      'GET /api/ledger/entries': () => json(403, { title: 'Forbidden' }),
      'GET /api/inventory/movements': () => json(200, movements),
    })
    form()
    fireEvent.click(await opened())
    const dialog = await screen.findByRole('dialog', { name: 'Hərəkətlər' })
    await within(dialog).findByText('Məxaric')
    const row = dialog.querySelector('.stock-movements tbody tr')!
    const cells = [...row.children].map((cell) => [
      cell.textContent?.replace(/\s/g, ' '),
      cell.getAttribute('data-card'),
      cell.getAttribute('data-label'),
    ])
    expect(cells).toEqual([
      ['Məxaric', null, az['journal.column.movement']],
      ['Süd 1 L SD-1', 'title', null],
      ['Əsas anbar', null, az['journal.column.warehouse']],
      ['2 Litr', null, az['journal.column.quantity']],
      ['14,00 ₼', null, az['journal.column.totalCost']],
    ])
  })

  it('keeps the stock movements when the entries are not the user\'s to read', async () => {
    stubApi({
      'GET /api/sales/invoices/i-1': () => json(200, posted()),
      'GET /api/ledger/entries': () => json(403, { title: 'Forbidden' }),
      'GET /api/inventory/movements': () => json(200, movements),
    })
    form()
    fireEvent.click(await opened())
    const dialog = await screen.findByRole('dialog', { name: 'Hərəkətlər' })
    await within(dialog).findByText(/girişiniz yoxdur/)
    await within(dialog).findByText('Məxaric')
  })

  it('has no cost column for stock movements that come without costs', async () => {
    const [withCost] = movements.items
    const items = [{ ...withCost, totalCost: undefined }]
    stubApi({
      'GET /api/sales/invoices/i-1': () => json(200, posted()),
      'GET /api/ledger/entries': () => json(403, { title: 'Forbidden' }),
      'GET /api/inventory/movements': () => json(200, { items, nextCursor: null }),
    })
    form()
    fireEvent.click(await opened())
    const dialog = await screen.findByRole('dialog', { name: 'Hərəkətlər' })
    await within(dialog).findByText('Məxaric')
    expect(within(dialog).queryByText(az['journal.column.totalCost'])).toBeNull()
  })

  it('has no movements to show before posting, and says so', async () => {
    stubApi({ 'GET /api/sales/invoices/i-1': () => json(200, stored()) })
    form()
    expect(off(await opened())).toBe(true)
    expect(screen.getByText(az['journal.reason.postFirst'], { selector: '#' + (await opened()).getAttribute('aria-describedby') })).toBeTruthy()
  })
})

describe('create from the invoice', () => {
  const receivable = { invoiceId: 'i-1', gross: '23.60', credited: '0.00', paid: '0.00', outstanding: '23.60', currency: 'AZN' }
  const answers = (pay: () => Response | Promise<Response>) => ({
    'GET /api/sales/invoices/i-1': () => json(200, posted()),
    'GET /api/payments/receivables/i-1': () => json(200, receivable),
    [`POST ${PAYMENTS}`]: pay,
  })

  async function openPayment(render = true) {
    if (render) form()
    await opened()
    fireEvent.click(button('Əsasında yarat ▾'))
    fireEvent.click(await screen.findByRole('menuitem', { name: 'Ödəniş qəbzi' }))
    const dialog = await screen.findByRole('dialog', { name: 'Ödəniş qəbzi' })
    await waitFor(() => expect(amountOf(dialog).value).toContain('23'))
    // The payment's date is the company's today, which arrives after the window; saved before it, nothing is sent.
    await waitFor(() => expect(dialog.querySelector<HTMLInputElement>('input[type="date"]')!.value).not.toBe(''))
    return dialog
  }
  const amountOf = (dialog: HTMLElement) => within(dialog).getByRole<HTMLInputElement>('textbox', { name: 'Məbləğ' })
  const save = (dialog: HTMLElement) => fireEvent.click(within(dialog).getByRole('button', { name: 'Yadda saxla' }))

  it('records a payment of what is still owed, with an Idempotency-Key', async () => {
    const api = stubApi(answers(() => json(201, { id: 'pay-1' })))
    const dialog = await openPayment()
    expect(dialog.textContent).toContain('23,60')
    save(dialog)
    await screen.findByText('Ödəniş qeydə alındı.')
    expect(screen.queryByRole('dialog')).toBeNull()
    const [sent] = api.sent('POST', PAYMENTS)
    expect(sent.body).toMatchObject({ invoiceId: 'i-1', method: 'cash', amount: '23.60' })
    expect((sent.body as { paymentDate: string }).paymentDate).toMatch(/^\d{4}-\d{2}-\d{2}$/)
    expect(sent.key).toBeTruthy()
  })

  it('sends the typed amount and method as the server reads them', async () => {
    const api = stubApi(answers(() => json(201, { id: 'pay-1' })))
    const dialog = await openPayment()
    fireEvent.change(amountOf(dialog), { target: { value: '10,5' } })
    fireEvent.change(within(dialog).getByLabelText('Üsul'), { target: { value: 'bank' } })
    save(dialog)
    await screen.findByText('Ödəniş qeydə alındı.')
    expect(api.sent('POST', PAYMENTS)[0].body).toMatchObject({ method: 'bank', amount: '10.5' })
  })

  it('never rounds a typed amount on screen, so what is read is what is sent', async () => {
    stubApi(answers(() => json(201, { id: 'pay-1' })))
    // A company that fixes money to two decimals: the typed 10,005 is still what the box says.
    const az2 = presetOf('az')
    form({ ...az2, money: { ...az2.money, decimals: 2 } })
    const dialog = await openPayment(false)
    fireEvent.change(amountOf(dialog), { target: { value: '10,005' } })
    expect(amountOf(dialog).value).toBe('10,005')
  })

  it('repeats a payment whose answer was lost under the same key, and shows a refusal', async () => {
    let attempt = 0
    const api = stubApi(
      answers(() => {
        attempt += 1
        if (attempt === 1) return Promise.reject(new Error('Network error'))
        return json(409, { title: 'The payment is more than what is owed.' })
      }),
    )
    const dialog = await openPayment()
    save(dialog)
    await within(dialog).findByText(/Network error/)
    save(dialog)
    await within(dialog).findByText(/The payment is more than what is owed/)
    const [first, second] = api.sent('POST', PAYMENTS)
    expect(second.key).toBe(first.key)
  })

  it('creates nothing from a draft, and says why', async () => {
    stubApi({ 'GET /api/sales/invoices/i-1': () => json(200, stored()) })
    form()
    await opened()
    expect(off(button('Əsasında yarat ▾'))).toBe(true)
    expect(screen.getByText(az['journal.reason.postFirst'], { selector: '#' + button('Əsasında yarat ▾').getAttribute('aria-describedby') })).toBeTruthy()
  })
})

describe('the VAT column header', () => {
  it("drops the stored percent's trailing zeros, so a saved and an unsaved document read alike", async () => {
    stubApi({ 'GET /api/sales/invoices/i-1': () => json(200, posted({ lines: [{ ...line, vatPercent: '18.00' }] })) })
    wrap(<InvoiceForm id="i-1" onClose={() => undefined} />)

    expect(await screen.findByRole('columnheader', { name: 'ƏDV 18%' })).toBeTruthy()
  })

  it('names no rate when every line carries no VAT, so an exempt sale does not read as zero-rated', async () => {
    const free = { ...line, vatRateCode: 'EXEMPT', vatPercent: '0.00', vat: '0.00', gross: '20.00' }
    stubApi({ 'GET /api/sales/invoices/i-1': () => json(200, posted({ lines: [free], vat: '0.00', gross: '20.00' })) })
    wrap(<InvoiceForm id="i-1" onClose={() => undefined} />)

    expect(await screen.findByRole('columnheader', { name: 'ƏDV' })).toBeTruthy()
    expect(totals()).not.toContain('%')
  })
})
