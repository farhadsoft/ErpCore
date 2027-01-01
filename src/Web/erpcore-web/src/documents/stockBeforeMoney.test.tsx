import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react'
import { createIntl, IntlProvider } from 'react-intl'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { DocumentJournal } from '../journal/DocumentJournal'
import az from '../locales/az.json'
import { ProblemError } from '../metadata/api'
import { resetUnsavedChanges } from '../unsaved'
import { InvoiceForm } from './InvoiceForm'
import { keptAsDraft } from './postRefusal'
import { json, line, stored, stubApi, wrap } from './testing'

/* The goods are asked for before any money is counted, and a sale refused after that says it is a draft (ERPCO-801). */

vi.mock('../auth/AuthProvider', () => ({ useAuth: () => ({ user: { userId: 'u-1', tenantId: 't-a', permissions: ['*'] } }) }))
vi.mock('./ReferenceSelect', async () => await import('./testingSelect'))
vi.mock('../metadata/useRecordNames', () => ({ useRecordNames: () => ({}), useRecordSummaries: () => ({}) }))

beforeEach(() => resetUnsavedChanges())
afterEach(() => {
  cleanup()
  vi.unstubAllGlobals()
})

const BUYER = 'Pərakəndə alıcı, Nizami'
const buyers = () => json(200, [{ id: 'r-1', name: BUYER, warehouseId: 'w-1', offered: true }])
const draft = () => stored({ lines: [line], customerId: 'r-1', buyerName: BUYER, warehouseId: 'w-1' })
const short = () =>
  json(409, {
    title: 'Refused.',
    code: 'inventory.insufficient_stock',
    errors: { '/lines/0/quantity': ['Refused.'] },
    productId: 'p-1',
    productCode: 'P-1',
    productName: 'Süd 1 L',
    available: '1',
    requested: '2',
  })
const enough = () => new Response(null, { status: 204 })

const saysDraft = az['form.keptAsDraft']
const underLine = () => document.querySelector('.line-short p')?.textContent
const payWindow = () => screen.queryByRole('dialog', { name: az['payment.title'] })

async function pressPost(answers: Parameters<typeof stubApi>[0]) {
  const api = stubApi({
    'GET /api/sales/invoices/i-1': () => json(200, draft()),
    'GET /api/parties/retail-buyers': buyers,
    ...answers,
  })
  wrap(<InvoiceForm id="i-1" onClose={() => undefined} />)
  const post = await screen.findByRole('button', { name: az['journal.action.post'] })
  await waitFor(() => expect(document.querySelector('.retail-wide')).not.toBeNull())
  fireEvent.click(post)
  return api
}

describe('the sale’s form', () => {
  it('opens no money window for goods that are not there, and says which', async () => {
    const api = await pressPost({ 'POST /api/sales/invoices/i-1/stock-check': short })

    await waitFor(() => expect(underLine()).toMatch(/^Anbarda 1( \S+)? qalıb, tələb olunan: 2( \S+)?\.$/))
    // Said under the line, with no window over it (ERPCO-993).
    expect(screen.queryByRole('alertdialog')).toBeNull()
    expect(payWindow()).toBeNull()
    expect(screen.getByLabelText('Miqdar 1').getAttribute('aria-invalid')).toBe('true')
    // What to do is said with it; nothing was saved, so nothing is said of a draft.
    expect(document.querySelector('.line-short')?.textContent).toContain(az['form.availability.next'])
    expect(document.querySelector('.line-short')?.textContent).not.toContain(saysDraft)
    expect(api.sent('POST', '/api/sales/invoices/i-1/post')).toHaveLength(0)
  })

  it('opens no money window for a sale its date refuses', async () => {
    const onDate = () =>
      json(409, {
        title: 'Refused.',
        code: 'inventory.short_on_date',
        errors: { '/lines/0/quantity': ['Refused.'] },
        productCode: 'P-1',
        productName: 'Süd 1 L',
        characteristic: null,
        issueDate: '2026-12-20',
        creditNote: false,
        available: '0',
        requested: '2',
        missing: '2',
        onDate: '2026-12-20',
        enoughFrom: '2026-12-24',
        state: null,
        newState: false,
        receiptByDate: true,
      })
    const api = await pressPost({ 'POST /api/sales/invoices/i-1/stock-check': onDate })

    const refusal = await screen.findByRole('alert')
    expect(refusal.textContent).toContain('P-1 Süd 1 L')
    expect(payWindow()).toBeNull()
    expect(api.sent('POST', '/api/sales/invoices/i-1/post')).toHaveLength(0)
  })

  // A short sale whose date posting would refuse is answered with that refusal: advice about the stock would be no use.
  it.each([
    ['identity.period_closed', 400],
    ['sales.date_not_today', 409],
    ['sales.price_date_not_allowed', 409],
    ['sales.issue_date_out_of_order', 409],
  ] as const)('opens no money window for a date the question refuses: %s', async (code, status) => {
    const dated = () => json(status, { title: 'Refused.', code, errors: { '/issueDate': ['Refused.'] } })
    const api = await pressPost({ 'POST /api/sales/invoices/i-1/stock-check': dated })

    const refusal = await screen.findByRole('alert')
    expect(refusal.textContent).toContain(az[`refusal.${code}`])
    expect(payWindow()).toBeNull()
    expect(api.sent('POST', '/api/sales/invoices/i-1/post')).toHaveLength(0)
  })

  it('asks about the sale as it stands on the screen', async () => {
    const api = stubApi({
      'GET /api/sales/invoices/i-1': () => json(200, draft()),
      'GET /api/parties/retail-buyers': buyers,
      'POST /api/sales/invoices/stock-check': short,
    })
    wrap(<InvoiceForm id="i-1" onClose={() => undefined} />)
    const post = await screen.findByRole('button', { name: az['journal.action.post'] })
    fireEvent.change(screen.getByRole('textbox', { name: 'Miqdar 1' }), { target: { value: '7' } })
    fireEvent.click(post)

    // Sooner than the check made while typing, which waits 300 ms: this one is the press's own.
    type Asked = { warehouseId: string; lines: { quantity: string }[] }
    const asked = () => api.sent('POST', '/api/sales/invoices/stock-check').map((call) => call.body as Asked)
    await waitFor(() => expect(asked().map((body) => body.lines[0].quantity)).toContain('7'), { timeout: 150 })
    expect(asked().at(-1)?.warehouseId).toBe('w-1')
    await waitFor(() => expect(underLine()).toBeTruthy())
  })

  async function takeTheMoney(answer: () => Response) {
    await pressPost({ 'POST /api/sales/invoices/i-1/stock-check': enough, 'POST /api/sales/invoices/i-1/post': answer })
    const window_ = await screen.findByRole('dialog', { name: az['payment.title'] })
    const take = within(window_).getByRole<HTMLButtonElement>('button', { name: new RegExp(az['retail.pay.post']) })
    await waitFor(() => expect(take.disabled).toBe(false))
    fireEvent.click(take)
  }

  it('says the sale is a draft when the post is refused after the money was counted', async () => {
    await takeTheMoney(() => json(409, { title: 'Refused.', code: 'sales.invoice_empty' }))

    await waitFor(() => expect(screen.getByRole('alertdialog').textContent).toContain(saysDraft))
  })

  it('says goods taken meanwhile under the line, not in a window, and goes there (ERPCO-993)', async () => {
    await takeTheMoney(short)

    await waitFor(() => expect(document.querySelector('.line-short')?.textContent).toContain(saysDraft))
    expect(payWindow()).toBeNull()
    expect(screen.queryByRole('alertdialog')).toBeNull()
    await waitFor(() => expect(document.activeElement).toBe(screen.getByRole('textbox', { name: 'Miqdar 1' })))
  })

  it('goes on to the money window when the question gets no answer', async () => {
    await pressPost({ 'POST /api/sales/invoices/i-1/stock-check': () => json(500, { title: 'Fault.' }) })

    expect(await screen.findByRole('dialog', { name: az['payment.title'] })).toBeTruthy()
    expect(screen.queryByRole('alertdialog')).toBeNull()
  })
})

describe('a refusal that does not leave a sale known to be a draft', () => {
  const intl = createIntl({ locale: 'az', messages: az })
  const said = { text: 'x' }

  it.each([
    ['the first try is still running', 409, 'idempotency.in_progress', 'invoice'],
    ['a fault', 500, undefined, 'invoice'],
    ['the sale is already posted', 409, 'sales.invoice_posted', 'invoice'],
    ['a return', 409, 'inventory.insufficient_stock', 'credit_note'],
  ] as const)('says nothing of a draft: %s', (_, status, code, kind) => {
    expect(keptAsDraft(intl, said, new ProblemError(status, 'Refused.', code, {}), kind)).toBe(said)
  })
})

describe('the sales list', () => {
  const row = (id: string, status: 'draft' | 'posted', gross: string) => ({
    id,
    kind: 'invoice',
    number: status === 'posted' ? 'INV/1' : null,
    customerId: 'r-1',
    customerName: BUYER,
    warehouseId: 'w-1',
    issueDate: '2026-12-28',
    status,
    currency: 'AZN',
    net: gross,
    vat: '0.00',
    gross,
    version: 1,
  })

  function list(answers: Record<string, () => Response>) {
    const calls: string[] = []
    vi.stubGlobal(
      'fetch',
      vi.fn(async (input: RequestInfo | URL, init?: RequestInit) => {
        const url = new URL(String(input), 'http://localhost')
        const asked = `${init?.method ?? 'GET'} ${url.pathname}`
        calls.push(asked)
        if (answers[asked]) return answers[asked]()
        if (asked === 'GET /api/sales/invoices') return json(200, [row('i-1', 'draft', '23.60'), row('i-2', 'posted', '10.00')])
        if (asked === 'GET /api/sales/invoices/i-1') return json(200, draft())
        if (url.pathname === '/api/parties/retail-buyers') return buyers()
        if (url.pathname === '/api/inventory/warehouses') return json(200, [{ id: 'w-1', name: 'Nizami', isActive: true }])
        if (url.pathname === '/company/calendar' || url.pathname.endsWith('/company/calendar'))
          return json(200, { timeZone: 'Asia/Baku', today: '2026-12-28' })
        return json(404, { title: 'Not found' })
      }),
    )
    render(
      <IntlProvider locale="az" messages={az} defaultLocale="en">
        <DocumentJournal kind="invoice" />
      </IntlProvider>,
    )
    return calls
  }

  it('totals the posted documents only', async () => {
    list({})
    await waitFor(() => expect(document.querySelector('tfoot .journal-total')).not.toBeNull())

    const totals = Array.from(document.querySelectorAll('tfoot .journal-total'), (total) => total.textContent!.replace(/\s/g, ' '))
    expect(totals).toEqual(['10,00 ₼'])
  })

  it('opens no money window for a draft whose goods are not there', async () => {
    const calls = list({ 'POST /api/sales/invoices/i-1/stock-check': short })
    await screen.findByText('INV/1')
    await waitFor(() => expect(calls).toContain('GET /api/parties/retail-buyers'))
    fireEvent.click(screen.getAllByRole('row').filter((each) => !each.closest('tfoot'))[1])
    fireEvent.click(screen.getByRole('button', { name: az['journal.action.post'] }))

    const refusal = await screen.findByText(/Süd 1 L \(P-1\)/)
    expect(refusal).toBeTruthy()
    expect(payWindow()).toBeNull()
    expect(calls).toContain('POST /api/sales/invoices/i-1/stock-check')
    expect(calls).not.toContain('POST /api/sales/invoices/i-1/post')
  })
})
