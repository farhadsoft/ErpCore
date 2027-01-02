import { act, cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react'
import { IntlProvider } from 'react-intl'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import az from '../locales/az.json'
import type { InvoiceDetail } from '../sales/api'
import { hasUnsavedChanges, resetUnsavedChanges } from '../unsaved'
import { InvoiceForm } from './InvoiceForm'
import { SalesDocuments } from './SalesDocuments'
import { InWindows } from './testingWindows'

// The reference search has its own tests; here a choice is one click.
// A member who may write and post sales documents: without sales.write the form opens locked (GH #1178).
const auth = vi.hoisted(() => ({ permissions: [] as string[] }))
vi.mock('../auth/AuthProvider', () => ({ useAuth: () => ({ user: { userId: 'u-1', tenantId: 't-a', permissions: auth.permissions } }) }))
vi.mock('./ReferenceSelect', () => ({
  ReferenceSelect: ({
    entity,
    ariaLabel,
    value,
    label,
    disabled,
    onChange,
  }: {
    entity: string
    ariaLabel: string
    value: string
    label: string
    disabled?: boolean
    onChange: (id: string, label: string) => void
  }) => (
    <button
      type="button"
      aria-label={ariaLabel}
      disabled={disabled}
      onClick={() => (entity === 'customer' ? onChange('c-1', 'Demo Müştəri MMC') : onChange('p-1', 'Süd 1 L'))}
    >
      {value ? label : '…'}
    </button>
  ),
}))

const line = {
  id: 'l-1',
  lineNo: 1,
  productId: 'p-1',
  productName: 'Süd 1 L',
  unitCode: 'L',
  quantity: '2.000',
  unitPrice: '10.00',
  discountPercent: '0',
  vatRateCode: 'STD',
  vatPercent: '23',
  net: '20.00',
  vat: '4.60',
  gross: '24.60',
}

const stored = (patch: Partial<InvoiceDetail> = {}): InvoiceDetail => ({
  id: 'i-1',
  kind: 'invoice',
  status: 'draft',
  number: null,
  issueDate: '2026-12-05',
  currency: 'PLN',
  buyerName: 'Demo Müştəri MMC',
  customerId: 'c-1',
  saleDate: '2026-12-05',
  dueDate: null,
  warehouseId: 'w-1',
  net: '20.00',
  vat: '4.60',
  gross: '24.60',
  exemptionBasis: null,
  lines: [line],
  version: 3,
  ...patch,
})

const json = (status: number, body: unknown) =>
  new Response(JSON.stringify(body), { status, headers: { 'Content-Type': 'application/json' } })

type Call = { method: string; path: string; init?: RequestInit }

// The live totals preview is a POST that changes nothing, and it fires on its own after a delay.
const wrote = (calls: Call[]) => calls.some((c) => c.method !== 'GET' && !c.path.endsWith('/preview') && !c.path.endsWith('/stock-check'))

function stubApi(answers: Record<string, () => Response | Promise<Response>>) {
  const calls: Call[] = []
  const fetch = vi.fn(async (input: RequestInfo | URL, init?: RequestInit) => {
    if (String(input).endsWith('/company/calendar'))
      return answers['GET /api/identity/company/calendar']?.() ?? json(200, { timeZone: 'Asia/Baku', today: new Date().toISOString().slice(0, 10) })
    const url = new URL(String(input), 'http://localhost')
    const method = init?.method ?? 'GET'
    calls.push({ method, path: url.pathname, init })
    if (url.pathname === '/api/sales/price-rule') return json(200, { rule: 'free' })
    if (url.pathname === '/api/inventory/warehouses') return json(200, [{ id: 'w-1', name: 'Əsas anbar' }])
    const answer = answers[`${method} ${url.pathname}`]
    return answer ? answer() : json(404, { title: 'Not found' })
  })
  vi.stubGlobal('fetch', fetch)
  return { calls }
}

const wrap = (node: React.ReactNode) =>
  render(
    <IntlProvider locale="az" messages={az} defaultLocale="en">
      {node}
    </IntlProvider>,
  )

const bodyOf = (call: Call) => JSON.parse(String(call.init?.body)) as Record<string, unknown>

beforeEach(() => {
  resetUnsavedChanges()
  auth.permissions = ['sales.write', 'sales.post']
})
afterEach(() => {
  cleanup()
  vi.unstubAllGlobals()
})

/** Chooses the only warehouse in its selection window. */
async function chooseWarehouse() {
  fireEvent.click(screen.getByRole('button', { name: 'Anbar: siyahıdan seç' }))
  const dialog = await screen.findByRole('dialog', { name: 'Anbar: seçim' })
  fireEvent.doubleClick(await within(dialog).findByRole('row', { name: /Əsas anbar/ }))
}

/** A new document's date is the company's today, which arrives after the form; saved before it, the form only asks for the date. */
const dated = () =>
  waitFor(() => expect(screen.getByLabelText<HTMLInputElement>(az['form.field.issueDate']).value).not.toBe(''))

describe('the date of a new invoice', () => {
  const dates = () => [...document.querySelectorAll<HTMLInputElement>('input[type="date"]')].map((input) => input.value)
  const calendar = () => json(200, { timeZone: 'Asia/Baku', today: '2031-03-05' })

  it('is the date the company calendar answers, and the form is not marked changed', async () => {
    stubApi({ 'GET /api/identity/company/calendar': calendar })
    wrap(<InvoiceForm id={null} onClose={() => undefined} />)

    await waitFor(() => expect(dates().slice(0, 2)).toEqual(['2031-03-05', '2031-03-05']))
    expect(hasUnsavedChanges()).toBe(false)
  })

  it('keeps a date typed before a late answer', async () => {
    let answer: (response: Response) => void = () => undefined
    stubApi({ 'GET /api/identity/company/calendar': () => new Promise<Response>((resolve) => (answer = resolve)) })
    wrap(<InvoiceForm id={null} onClose={() => undefined} />)
    expect(dates().slice(0, 2)).toEqual(['', ''])

    fireEvent.change(document.querySelector('input[type="date"]')!, { target: { value: '2030-01-15' } })
    answer(calendar())

    await waitFor(() => expect(dates().slice(0, 2)).toEqual(['2030-01-15', '2031-03-05']))
    expect(hasUnsavedChanges()).toBe(true)
  })
})

describe('InvoiceForm', () => {
  it('keeps the customer on screen when a draft comes back with no buyer name, and looks it up on reopening', async () => {
    const unposted = stored({ buyerName: null })
    stubApi({
      'GET /api/sales/invoices/i-1': () => json(200, unposted),
      'PUT /api/sales/invoices/i-1': () => json(200, unposted),
      'GET /api/metadata/entities/customer': () => json(200, { name: 'customer', fields: [{ name: 'name', type: 'string' }] }),
      'GET /api/metadata/records/customer': () => json(200, { items: [{ id: 'c-1', data: { name: 'Demo Müştəri MMC' } }] }),
    })
    wrap(<InvoiceForm id="i-1" onClose={() => undefined} />)
    await screen.findByRole('button', { name: az['form.action.save'] })
    const customer = screen.getByRole('button', { name: az['form.field.customer'] })
    await waitFor(() => expect(customer.textContent).toBe('Demo Müştəri MMC'))

    fireEvent.click(screen.getByRole('button', { name: az['form.action.save'] }))
    await screen.findByText(az['form.saved'])
    expect(customer.textContent).toBe('Demo Müştəri MMC')
  })

  it('sends quantity, price and discount as strings with a dot, never as JSON numbers', async () => {
    const { calls } = stubApi({ 'POST /api/sales/invoices': () => json(201, stored()) })
    wrap(<InvoiceForm id={null} onClose={() => undefined} />)

    fireEvent.click(await screen.findByRole('button', { name: 'Müştəri' }))
    await chooseWarehouse()
    fireEvent.click(screen.getByRole('button', { name: 'Məhsul 1' }))
    fireEvent.change(screen.getByRole('textbox', { name: 'Miqdar 1' }), { target: { value: '2,5' } })
    fireEvent.change(screen.getByRole('textbox', { name: 'Qiymət 1' }), { target: { value: '10,40' } })
    await dated()
    fireEvent.click(screen.getByRole('button', { name: 'Yadda saxla' }))

    await waitFor(() => expect(calls.some((c) => c.method === 'POST')).toBe(true))
    const post = calls.find((c) => c.method === 'POST')!
    const body = bodyOf(post) as { lines: Record<string, unknown>[] }
    expect(body.lines[0].quantity).toBe('2.5')
    expect(typeof body.lines[0].quantity).toBe('string')
    expect(body.lines[0].unitPrice).toBe('10.40')
    expect(typeof body.lines[0].discountPercent).toBe('string')
    expect(new Headers(post.init?.headers).get('Idempotency-Key')).toBeTruthy()
  })

  it('shows a dash for amounts while nothing is priced, then the saved server amounts', async () => {
    stubApi({ 'POST /api/sales/invoices': () => json(201, stored()) })
    wrap(<InvoiceForm id={null} onClose={() => undefined} />)
    const totals = () => document.querySelector('.document-totals')!.textContent
    expect(totals()).toContain('—')
    await chooseWarehouse()
    fireEvent.click(screen.getByRole('button', { name: 'Müştəri' }))
    fireEvent.click(screen.getByRole('button', { name: 'Məhsul 1' }))
    fireEvent.change(screen.getByRole('textbox', { name: 'Qiymət 1' }), { target: { value: '10' } })
    await dated()
    fireEvent.click(screen.getByRole('button', { name: 'Yadda saxla' }))
    await screen.findByText('Yadda saxlandı.')
    expect(totals()).toContain('24')
  })

  it('posts only after the confirmation, with an Idempotency-Key, and Təsdiqlə və bağla returns to the journal', async () => {
    const { calls } = stubApi({
      'GET /api/sales/invoices/i-1': () => json(200, stored()),
      'POST /api/sales/invoices/i-1/post': () => json(200, {}),
    })
    const onClose = vi.fn()
    wrap(<InvoiceForm id="i-1" onClose={onClose} />)
    await screen.findByRole('heading', { name: 'Qaimə (qaralama)' })

    fireEvent.click(screen.getByRole('button', { name: 'Təsdiqlə və bağla' }))
    expect(calls.some((c) => c.path.endsWith('/post'))).toBe(false)
    fireEvent.click(within(await screen.findByRole('alertdialog')).getByRole('button', { name: 'Bəli' }))

    await waitFor(() => expect(onClose).toHaveBeenCalled())
    const post = calls.find((c) => c.path.endsWith('/post'))!
    expect(new Headers(post.init?.headers).get('Idempotency-Key')).toBeTruthy()
    // The version on screen: an invoice changed elsewhere since is not posted unseen (decision 122).
    expect(bodyOf(post)).toEqual({ version: 3 })
    // Nothing changed, so there was no save before the post.
    expect(calls.some((c) => c.method === 'PUT')).toBe(false)
  })

  it('names the invoice by date and buyer and says both ways out when the books are closed (decision 224)', async () => {
    stubApi({
      'GET /api/sales/invoices/i-1': () => json(200, stored()),
      'POST /api/sales/invoices/i-1/post': () => json(409, { title: 'Refused.', code: 'identity.period_closed', closedUntil: '2026-12-31' }),
    })
    wrap(<InvoiceForm id="i-1" onClose={() => undefined} />)
    fireEvent.click(await screen.findByRole('button', { name: 'Təsdiqlə' }))
    fireEvent.click(within(await screen.findByRole('alertdialog')).getByRole('button', { name: 'Bəli' }))

    const said = az['form.postClosed.sale'].replace('{of}', '05.12.2026, Demo Müştəri MMC').replace('{closed}', '31.12.2026')
    await waitFor(() => expect(document.body.textContent).toContain(said))
  })

  it.each(['return', 'price'] as const)('names a %s credit note draft by date and buyer when the books are closed (ERPCO-1070)', async (creditKind) => {
    // Posting a return needs the right to credit too (GH #1204), and a price note the right to change prices.
    auth.permissions = [...auth.permissions, 'sales.credit', 'sales.credit_price']
    stubApi({
      'GET /api/sales/invoices/i-1': () => json(200, stored({ kind: 'credit_note', creditKind })),
      'POST /api/sales/invoices/i-1/post': () =>
        json(409, { title: 'Refused.', code: 'sales.credit_note_period_closed', closedUntil: '2026-12-31' }),
    })
    wrap(<InvoiceForm id="i-1" onClose={() => undefined} />)
    fireEvent.click(await screen.findByRole('button', { name: 'Təsdiqlə' }))
    fireEvent.click(within(await screen.findByRole('alertdialog')).getByRole('button', { name: 'Bəli' }))

    const said = az['form.postClosed.return'].replace('{of}', '05.12.2026, Demo Müştəri MMC').replace('{closed}', '31.12.2026')
    await waitFor(() => expect(document.body.textContent).toContain(said))
    expect(document.body.textContent).not.toContain(az['refusal.sales.credit_note_period_closed'])
    // A price note brought no goods back, so the words are those both kinds can say.
    expect(said).not.toContain('Qaytarma')
  })

  it('keeps the refusal’s own words when it is the day of the money that is closed (decision 224)', async () => {
    stubApi({
      'GET /api/sales/invoices/i-1': () => json(200, stored()),
      'POST /api/sales/invoices/i-1/post': () =>
        json(400, { title: 'Refused.', code: 'identity.period_closed', closedUntil: '2026-12-31', errors: { '/payment/date': ['Refused.'] } }),
    })
    wrap(<InvoiceForm id="i-1" onClose={() => undefined} />)
    fireEvent.click(await screen.findByRole('button', { name: 'Təsdiqlə' }))
    fireEvent.click(within(await screen.findByRole('alertdialog')).getByRole('button', { name: 'Bəli' }))

    const own = az['refusalFacts.identity.period_closed'].replace('{date}', '31.12.2026')
    await waitFor(() => expect(document.body.textContent).toContain(own))
    const sale = az['form.postClosed.sale'].replace('{of}', '05.12.2026, Demo Müştəri MMC').replace('{closed}', '31.12.2026')
    expect(document.body.textContent).not.toContain(sale)
  })

  // The server marks the date too: what stands under the field must not advise the wrong fix either. A changed sale is
  // saved before it is posted, and that save is what refuses it.
  it.each([
    ['the post itself', 'POST /api/sales/invoices/i-1/post', false],
    ['the save before the post', 'PUT /api/sales/invoices/i-1', true],
  ] as const)('says the same under the date when %s is refused for a closed period', async (_, route, change) => {
    stubApi({
      'GET /api/sales/invoices/i-1': () => json(200, stored()),
      [route]: () =>
        json(400, { title: 'Refused.', code: 'identity.period_closed', closedUntil: '2026-12-31', errors: { '/issueDate': ['Refused.'] } }),
    })
    wrap(<InvoiceForm id="i-1" onClose={() => undefined} />)
    await screen.findByRole('button', { name: 'Təsdiqlə' })
    if (change) fireEvent.change(screen.getByRole('textbox', { name: 'Şərh' }), { target: { value: 'x' } })
    fireEvent.click(screen.getByRole('button', { name: 'Təsdiqlə' }))
    fireEvent.click(within(await screen.findByRole('alertdialog')).getByRole('button', { name: 'Bəli' }))

    const said = az['form.postClosed.sale'].replace('{of}', '05.12.2026, Demo Müştəri MMC').replace('{closed}', '31.12.2026')
    await waitFor(() => expect(document.querySelector('.field-error')?.textContent).toBe(said))
    expect(document.body.textContent).not.toContain(az['refusal.identity.period_closed'])
    expect(document.body.textContent).not.toContain(az['refusalFacts.identity.period_closed'].replace('{date}', '31.12.2026'))
  })

  it.each(['sales.order_advance_customer_mismatch', 'sales.order_advance_other_shop'] as const)('says in the app language why the order’s money stops the posting: %s', async (code) => {
    stubApi({
      'GET /api/sales/invoices/i-1': () => json(200, stored()),
      'POST /api/sales/invoices/i-1/post': () => json(409, { title: 'Refused.', code }),
    })
    wrap(<InvoiceForm id="i-1" onClose={() => undefined} />)
    fireEvent.click(await screen.findByRole('button', { name: 'Təsdiqlə' }))
    fireEvent.click(within(await screen.findByRole('alertdialog')).getByRole('button', { name: 'Bəli' }))

    await waitFor(() => expect(document.body.textContent).toContain(az[`refusal.${code}`]))
    expect(document.body.textContent).not.toContain('Refused.')
  })

  it('says why the mark cannot be taken off an invoice of an order when its price is now under the limit', async () => {
    stubApi({
      'GET /api/sales/invoices/i-1': () => json(200, stored({ markedForDeletion: true })),
      'POST /api/sales/invoices/i-1/unmark-for-deletion': () =>
        json(409, { title: 'Refused.', code: 'sales.price_below_minimum', productName: 'Yağ filtri', lowestPrice: '12.5' }),
    })
    wrap(<InvoiceForm id="i-1" onClose={() => undefined} />)
    fireEvent.click(await screen.findByRole('button', { name: 'İşarəni götür' }))

    const dialog = await screen.findByRole('alertdialog')
    expect(dialog.textContent).toMatch(/«Yağ filtri» üçün ən aşağı qiymətiniz: 12,50?\./)
    expect(dialog.textContent).toContain('İşarəni administrator götürsün.')
  })

  it('names every line under the limit when the mark cannot be taken off', async () => {
    stubApi({
      'GET /api/sales/invoices/i-1': () => json(200, stored({ markedForDeletion: true })),
      'POST /api/sales/invoices/i-1/unmark-for-deletion': () =>
        json(409, {
          title: 'Refused.',
          code: 'sales.price_below_minimum',
          productName: 'Yağ filtri',
          lowestPrice: '12.5',
          priceLines: ['Yağ filtri', 'Çay'].map((productName, line) => ({
            line,
            code: 'sales.price_below_minimum',
            productName,
            lowestPrice: '12.5',
          })),
        }),
    })
    wrap(<InvoiceForm id="i-1" onClose={() => undefined} />)
    fireEvent.click(await screen.findByRole('button', { name: 'İşarəni götür' }))

    const dialog = await screen.findByRole('alertdialog')
    expect(dialog.textContent).toContain(az['refusalFacts.sales.price_below_minimum.unmark.several'])
    expect(within(dialog).getAllByRole('listitem').map((item) => item.textContent)).toEqual([
      'Sətir 1: «Yağ filtri» üçün ən aşağı qiymətiniz: 12,50.',
      'Sətir 2: «Çay» üçün ən aşağı qiymətiniz: 12,50.',
    ])
  })

  it('says which quantities the order no longer has, and asks no Admin, when the mark cannot be taken off', async () => {
    const lacking = ['Yağ filtri', 'Çay'].map((productName, line) => ({
      line,
      code: 'sales.order_quantity_exceeded',
      productName,
      holds: '10',
      left: '7',
    }))
    stubApi({
      'GET /api/sales/invoices/i-1': () => json(200, stored({ markedForDeletion: true })),
      'POST /api/sales/invoices/i-1/unmark-for-deletion': () =>
        json(409, {
          title: 'Refused.',
          code: 'sales.order_quantity_exceeded',
          productName: 'Yağ filtri',
          holds: '10',
          left: '7',
          priceLines: lacking,
        }),
    })
    wrap(<InvoiceForm id="i-1" onClose={() => undefined} />)
    fireEvent.click(await screen.findByRole('button', { name: 'İşarəni götür' }))

    const dialog = await screen.findByRole('alertdialog')
    expect(dialog.textContent).not.toContain(az['refusalFacts.sales.price_below_minimum.unmark.several'])
    const items = within(dialog).getAllByRole('listitem').map((item) => item.textContent)
    expect(items).toHaveLength(2)
    expect(items[0]).toContain('Yağ filtri')
    expect(items[1]).toContain('Çay')
  })

  it('saves a changed draft with its version before posting it', async () => {
    const { calls } = stubApi({
      'GET /api/sales/invoices/i-1': () => json(200, stored({ comment: 'Zəng edin' })),
      'PUT /api/sales/invoices/i-1': () => json(200, stored({ version: 4 })),
      'POST /api/sales/invoices/i-1/post': () => json(200, {}),
    })
    wrap(<InvoiceForm id="i-1" onClose={() => undefined} />)
    await screen.findByRole('heading', { name: 'Qaimə (qaralama)' })
    fireEvent.change(screen.getByRole('textbox', { name: 'Miqdar 1' }), { target: { value: '3' } })
    fireEvent.click(screen.getByRole('button', { name: 'Təsdiqlə' }))
    fireEvent.click(within(await screen.findByRole('alertdialog')).getByRole('button', { name: 'Bəli' }))
    await waitFor(() => expect(calls.some((c) => c.path.endsWith('/post'))).toBe(true))
    const put = calls.find((c) => c.method === 'PUT')!
    expect(bodyOf(put).version).toBe(3)
    // Posting freezes the comment, so the save before it must carry it.
    expect(bodyOf(put).comment).toBe('Zəng edin')
    expect(calls.indexOf(put)).toBeLessThan(calls.findIndex((c) => c.path.endsWith('/post')))
    // The version the save answered, not the one first read.
    expect(bodyOf(calls.find((c) => c.path.endsWith('/post'))!).version).toBe(4)
  })

  it.each([
    ['sends the stored comment back', null, 'Zəng edin'],
    ['sends the typed comment', ' Səhər çatdırın ', 'Səhər çatdırın'],
    ['leaves an emptied comment out, which clears it', '', undefined],
  ])('%s', async (_name, typed, sent) => {
    const { calls } = stubApi({
      'GET /api/sales/invoices/i-1': () => json(200, stored({ comment: 'Zəng edin' })),
      'PUT /api/sales/invoices/i-1': () => json(200, stored({ comment: 'Zəng edin', version: 4 })),
    })
    wrap(<InvoiceForm id="i-1" onClose={() => undefined} />)
    await screen.findByRole('heading', { name: 'Qaimə (qaralama)' })
    fireEvent.change(screen.getByRole('textbox', { name: 'Miqdar 1' }), { target: { value: '3' } })
    fireEvent.click(screen.getByRole('tab', { name: az['form.tab.extra'] }))
    const comment = screen.getByRole('textbox', { name: az['form.field.comment'] }) as HTMLTextAreaElement
    expect(comment.value).toBe('Zəng edin')
    expect(document.getElementById(comment.getAttribute('aria-describedby')!)?.textContent).toBe(az['form.field.comment.hint'])
    if (typed !== null) fireEvent.change(comment, { target: { value: typed } })
    fireEvent.click(screen.getByRole('button', { name: az['form.action.save'] }))

    await waitFor(() => expect(calls.some((c) => c.method === 'PUT')).toBe(true))
    expect(bodyOf(calls.find((c) => c.method === 'PUT')!).comment).toBe(sent)
  })

  it('shows a post failure and stays on the form', async () => {
    stubApi({
      'GET /api/sales/invoices/i-1': () => json(200, stored()),
      'POST /api/sales/invoices/i-1/post': () => json(409, { title: 'Stok çatmır' }),
    })
    const onClose = vi.fn()
    wrap(<InvoiceForm id="i-1" onClose={onClose} />)
    await screen.findByRole('heading', { name: 'Qaimə (qaralama)' })
    fireEvent.click(screen.getByRole('button', { name: 'Təsdiqlə' }))
    fireEvent.click(within(await screen.findByRole('alertdialog')).getByRole('button', { name: 'Bəli' }))
    expect((await screen.findByRole('alertdialog', { name: 'Xəta' })).textContent).toContain('Stok çatmır')
    expect(onClose).not.toHaveBeenCalled()
  })

  it('marks every short line of a refused post and goes to the first', async () => {
    const second = { ...line, id: 'l-2', lineNo: 2, productId: 'p-2', productName: 'Yağ' }
    const short = (at: number, productId: string, productName: string) => ({
      productId,
      productCode: productId.toUpperCase(),
      productName,
      available: '1',
      requested: '2',
      line: at,
    })
    // The server's list need not follow the table: each item goes to its own row.
    const shortages = [short(1, 'p-2', 'Yağ'), short(0, 'p-1', 'Süd 1 L')]
    stubApi({
      'GET /api/sales/invoices/i-1': () => json(200, stored({ lines: [line, second] })),
      'POST /api/sales/invoices/i-1/post': () =>
        json(409, {
          title: 'Refused',
          code: 'inventory.insufficient_stock',
          errors: { '/lines/1/quantity': ['Refused'], '/lines/0/quantity': ['Refused'] },
          ...shortages[0],
          shortages,
        }),
    })
    wrap(<InvoiceForm id="i-1" onClose={() => undefined} />)
    await screen.findByRole('heading', { name: 'Qaimə (qaralama)' })
    fireEvent.click(screen.getByRole('button', { name: 'Təsdiqlə' }))
    fireEvent.click(within(await screen.findByRole('alertdialog')).getByRole('button', { name: 'Bəli' }))
    const box = (name: string) => screen.getByRole('textbox', { name })
    await waitFor(() => expect(box('Miqdar 1').getAttribute('aria-invalid')).toBe('true'))
    expect(box('Miqdar 2').getAttribute('aria-invalid')).toBe('true')
    // No window: the first short line of the table takes the focus (ERPCO-993).
    await waitFor(() => expect(document.activeElement).toBe(box('Miqdar 1')))
    expect(screen.queryByRole('alertdialog')).toBeNull()

    // Correcting one line leaves the other marked.
    fireEvent.change(box('Miqdar 2'), { target: { value: '1' } })
    expect(box('Miqdar 2').getAttribute('aria-invalid')).toBeNull()
    expect(box('Miqdar 1').getAttribute('aria-invalid')).toBe('true')
  })

  it('says which product is short when posting is refused for stock', async () => {
    stubApi({
      'GET /api/sales/invoices/i-1': () => json(200, stored()),
      'POST /api/sales/invoices/i-1/post': () =>
        json(409, {
          title: 'Only 1.5 of P-1 Süd in stock; 2 requested.',
          code: 'inventory.insufficient_stock',
          productCode: 'P-1',
          productName: 'Süd',
          available: '1.5',
          requested: '2',
        }),
    })
    wrap(<InvoiceForm id="i-1" onClose={vi.fn()} />)
    await screen.findByRole('heading', { name: 'Qaimə (qaralama)' })
    fireEvent.click(screen.getByRole('button', { name: 'Təsdiqlə' }))
    fireEvent.click(within(await screen.findByRole('alertdialog')).getByRole('button', { name: 'Bəli' }))

    expect((await screen.findByRole('alertdialog', { name: 'Xəta' })).textContent).toContain(
      'Süd (P-1): anbarda kifayət qədər yoxdur. Mövcud: 1,5, tələb olunan: 2.',
    )
  })

  it('opens a posted invoice read-only: fields disabled, save and post say why, print is live', async () => {
    stubApi({ 'GET /api/sales/invoices/i-1': () => json(200, stored({ status: 'posted', number: 'INV/2026/000001' })) })
    wrap(<InvoiceForm id="i-1" onClose={() => undefined} />)
    await screen.findByRole('heading', { name: 'Qaimə INV/2026/000001' })
    expect((screen.getByRole('textbox', { name: 'Miqdar 1' }) as HTMLInputElement).disabled).toBe(true)
    expect(screen.getByRole('button', { name: 'Yadda saxla' }).getAttribute('aria-disabled')).toBe('true')
    expect(screen.queryByRole('button', { name: /Sətri sil/ })).toBeNull()
    expect(screen.getByRole('button', { name: 'Çap: Qaimə' }).getAttribute('aria-disabled')).toBeNull()
  })

  it('keeps Çap: Qaimə as "Əvvəlcə təsdiqləyin" on a draft', async () => {
    stubApi({ 'GET /api/sales/invoices/i-1': () => json(200, stored()) })
    wrap(<InvoiceForm id="i-1" onClose={() => undefined} />)
    await screen.findByRole('heading', { name: 'Qaimə (qaralama)' })
    const print = screen.getByRole('button', { name: 'Çap: Qaimə' })
    expect(print.getAttribute('aria-disabled')).toBe('true')
  })

  it('asks before leaving with unsaved changes; Qal keeps the form, Çıx leaves', async () => {
    stubApi({ 'GET /api/sales/invoices/i-1': () => json(200, stored()) })
    const onClose = vi.fn()
    wrap(<InvoiceForm id="i-1" onClose={onClose} />)
    await screen.findByRole('heading', { name: 'Qaimə (qaralama)' })
    fireEvent.click(screen.getByRole('button', { name: 'Bağla' }))
    expect(onClose).toHaveBeenCalledTimes(1)
    onClose.mockClear()

    fireEvent.change(screen.getByRole('textbox', { name: 'Miqdar 1' }), { target: { value: '9' } })
    fireEvent.click(screen.getByRole('button', { name: 'Bağla' }))
    expect(onClose).not.toHaveBeenCalled()
    fireEvent.click(within(screen.getByRole('alertdialog')).getByRole('button', { name: 'Qal' }))
    expect(screen.queryByRole('alertdialog')).toBeNull()
    fireEvent.click(screen.getByRole('button', { name: 'Bağla' }))
    fireEvent.click(within(screen.getByRole('alertdialog')).getByRole('button', { name: 'Çıx' }))
    expect(onClose).toHaveBeenCalledTimes(1)
  })

  it('removes a line with a label that names the product', async () => {
    stubApi({ 'GET /api/sales/invoices/i-1': () => json(200, stored()) })
    wrap(<InvoiceForm id="i-1" onClose={() => undefined} />)
    await screen.findByRole('heading', { name: 'Qaimə (qaralama)' })
    fireEvent.click(screen.getByRole('button', { name: 'Sətri sil: Süd 1 L' }))
    expect(screen.queryByRole('textbox', { name: 'Miqdar 1' })).toBeNull()
  })

  it('shows the shared VAT percent in the header once the server has answered', async () => {
    stubApi({ 'GET /api/sales/invoices/i-1': () => json(200, stored()) })
    wrap(<InvoiceForm id="i-1" onClose={() => undefined} />)
    await screen.findByRole('heading', { name: 'Qaimə (qaralama)' })
    expect(screen.getByRole('columnheader', { name: /ƏDV 23\s?%/ })).toBeTruthy()
  })

  it('switches tabs and keeps the due date in the Əlavə tab', async () => {
    stubApi({ 'GET /api/sales/invoices/i-1': () => json(200, stored({ dueDate: '2026-12-20' })) })
    wrap(<InvoiceForm id="i-1" onClose={() => undefined} />)
    await screen.findByRole('heading', { name: 'Qaimə (qaralama)' })
    fireEvent.click(screen.getByRole('tab', { name: 'Əlavə' }))
    expect((screen.getByLabelText('Ödəniş tarixi') as HTMLInputElement).value).toBe('2026-12-20')
  })
})

describe('InvoiceForm safeguards', () => {
  const fillNew = () => {
    fireEvent.click(screen.getByRole('button', { name: 'Müştəri' }))
    fireEvent.click(screen.getByRole('button', { name: 'Məhsul 1' }))
    fireEvent.change(screen.getByRole('textbox', { name: 'Qiymət 1' }), { target: { value: '10' } })
  }

  it('names the missing fields and sends nothing', async () => {
    const { calls } = stubApi({})
    wrap(<InvoiceForm id={null} onClose={() => undefined} />)
    fireEvent.change(screen.getByRole('textbox', { name: 'Miqdar 1' }), { target: { value: '4' } })

    fireEvent.click(screen.getByRole('button', { name: 'Təsdiqlə' }))

    const box = screen.getByRole('alert')
    for (const name of ['Müştəri', 'Anbar', 'Məhsul (sətir 1)', 'Qiymət (sətir 1)']) expect(box.textContent).toContain(name)
    expect(screen.queryByRole('alertdialog')).toBeNull()
    expect(wrote(calls)).toBe(false)
  })

  it('asks before posting in a modal window that holds the page, and Escape cancels', async () => {
    const { calls } = stubApi({ 'POST /api/sales/invoices': () => json(201, stored()) })
    wrap(<InvoiceForm id={null} onClose={() => undefined} />)
    await chooseWarehouse()
    fillNew()
    await dated()
    fireEvent.click(screen.getByRole('button', { name: 'Təsdiqlə' }))

    const box = await screen.findByRole('alertdialog', { name: 'Sənəd təsdiqlənsin?' })
    expect(screen.queryByRole('button', { name: 'Yadda saxla' })).toBeNull()
    await waitFor(() => expect(document.activeElement).toBe(within(box).getByRole('button', { name: 'Xeyr' })))
    fireEvent.keyDown(document.activeElement!, { key: 'Escape' })
    await waitFor(() => expect(screen.queryByRole('alertdialog')).toBeNull())
    expect(wrote(calls)).toBe(false)
  })

  it('retries a create whose answer was lost with the same Idempotency-Key', async () => {
    let attempt = 0
    const { calls } = stubApi({
      'POST /api/sales/invoices': () => {
        attempt += 1
        return attempt === 1 ? Promise.reject(new TypeError('network')) : json(201, stored())
      },
    })
    wrap(<InvoiceForm id={null} onClose={() => undefined} />)
    await chooseWarehouse()
    fillNew()
    await dated()
    fireEvent.click(screen.getByRole('button', { name: 'Yadda saxla' }))
    const box = await screen.findByRole('alertdialog', { name: 'Xəta' })
    fireEvent.click(within(box).getByRole('button', { name: 'Tamam' }))
    fireEvent.click(screen.getByRole('button', { name: 'Yadda saxla' }))
    await screen.findByText('Yadda saxlandı.')

    const keys = calls
      .filter((c) => c.method === 'POST' && c.path === '/api/sales/invoices')
      .map((c) => new Headers(c.init?.headers).get('Idempotency-Key'))
    expect(keys).toHaveLength(2)
    expect(keys[1]).toBe(keys[0])
  })

  it('turns read-only after a post even when reading the document back fails', async () => {
    let reads = 0
    stubApi({
      'GET /api/sales/invoices/i-1': () => (++reads === 1 ? json(200, stored()) : json(500, { title: 'boom' })),
      'POST /api/sales/invoices/i-1/post': () => json(200, {}),
    })
    wrap(<InvoiceForm id="i-1" onClose={() => undefined} />)
    await screen.findByRole('heading', { name: 'Qaimə (qaralama)' })
    fireEvent.click(screen.getByRole('button', { name: 'Təsdiqlə' }))
    fireEvent.click(within(await screen.findByRole('alertdialog')).getByRole('button', { name: 'Bəli' }))

    const box = await screen.findByRole('alertdialog', { name: 'Xəta' })
    expect(box.textContent).toContain(az['form.loadFailed'].split('{')[0])
    fireEvent.click(within(box).getByRole('button', { name: 'Tamam' }))
    expect(screen.getByRole('button', { name: 'Yadda saxla' }).getAttribute('aria-disabled')).toBe('true')
  })

  it('shows numbers in the locale format until a field is being edited', async () => {
    stubApi({ 'GET /api/sales/invoices/i-1': () => json(200, stored({ lines: [{ ...line, unitPrice: '10.5000' }] })) })
    wrap(<InvoiceForm id="i-1" onClose={() => undefined} />)
    await screen.findByRole('heading', { name: 'Qaimə (qaralama)' })
    const price = () => screen.getByRole('textbox', { name: 'Qiymət 1' }) as HTMLInputElement
    expect(price().value).toBe('10,50')
    // Closed until it is known that this member may type prices (GH #841).
    await waitFor(() => expect(price().readOnly).toBe(false))
    fireEvent.focus(price())
    expect(price().value).toBe('10.5000')
  })
})

describe('SalesDocuments', () => {
  it('Kopyala opens a new draft filled from the selected invoice, with no number and a POST on save', async () => {
    const { calls } = stubApi({
      'GET /api/sales/invoices': () => json(200, [stored({ status: 'posted', number: 'INV/2026/000001' })]),
      'GET /api/sales/invoices/i-1': () => json(200, stored({ status: 'posted', number: 'INV/2026/000001' })),
      'POST /api/sales/invoices': () => json(201, stored({ id: 'i-2' })),
    })
    wrap(
      <InWindows>
        <SalesDocuments kind="invoice" />
      </InWindows>,
    )
    await screen.findByText('INV/2026/000001')
    fireEvent.click(screen.getAllByRole('row')[1])
    fireEvent.click(screen.getByRole('button', { name: 'Kopyala' }))
    await screen.findByRole('heading', { name: 'Yeni qaimə' })
    expect((screen.getByRole('textbox', { name: 'Miqdar 1' }) as HTMLInputElement).value).toBe('2')
    await dated()
    fireEvent.click(screen.getByRole('button', { name: 'Yadda saxla' }))
    await waitFor(() => expect(calls.some((c) => c.method === 'POST')).toBe(true))
    expect(calls.some((c) => c.method === 'PUT')).toBe(false)
  })
})

describe('InvoiceForm availability warning (ERPCO-289)', () => {
  const PATH = '/api/sales/invoices/i-1/availability'
  const availability = (short: boolean) =>
    json(200, {
      invoiceId: 'i-1',
      warehouseId: 'w-1',
      short,
      lines: [
        { productId: 'p-1', productName: 'Süd 1 L', requested: '5', onHand: '4', reservedByOthers: '1.5', free: '2.5', short },
        { productId: 'p-2', productName: 'Çörək', requested: '1', onHand: '9', reservedByOthers: '0', free: '9', short: false },
      ],
    })
  const asked = (calls: Call[]) => calls.filter((call) => call.path === PATH)
  const warning = () => document.querySelector('.availability-warning')

  it('names the goods of a draft that ask for more than is free, and only those', async () => {
    stubApi({ 'GET /api/sales/invoices/i-1': () => json(200, stored()), [`GET ${PATH}`]: () => availability(true) })
    wrap(<InvoiceForm id="i-1" onClose={() => undefined} />)

    await waitFor(() => expect(warning()).not.toBeNull())
    expect(warning()!.getAttribute('role')).toBe('status')
    expect(warning()!.textContent).toContain('Anbarda mal çatmır')
    expect([...warning()!.querySelectorAll('li')].map((item) => item.textContent)).toEqual([
      'Süd 1 L: anbarda 4 L var, bu sənəddə 5 L tələb olunur.',
    ])
  })

  it('says a refused post once: under the line, with no window and no warning beside it', async () => {
    stubApi({
      'GET /api/sales/invoices/i-1': () => json(200, stored()),
      [`GET ${PATH}`]: () => availability(true),
      'POST /api/sales/invoices/i-1/post': () =>
        json(409, {
          title: 'Only 4 of P-1 Süd in stock; 5 requested.',
          code: 'inventory.insufficient_stock',
          productId: 'p-1',
          productCode: 'P-1',
          productName: 'Süd 1 L',
          available: '4',
          requested: '5',
        }),
    })
    wrap(<InvoiceForm id="i-1" onClose={() => undefined} />)
    await waitFor(() => expect(warning()).not.toBeNull())

    fireEvent.click(screen.getByRole('button', { name: 'Təsdiqlə' }))
    fireEvent.click(within(await screen.findByRole('alertdialog')).getByRole('button', { name: 'Bəli' }))
    await waitFor(() => expect(document.querySelector('.line-short p')?.textContent).toContain('Anbarda 4'))
    expect(screen.queryByRole('alertdialog')).toBeNull()
    expect(warning()).toBeNull()
  })

  it('waits while the draft has unsaved changes and asks again after the save', async () => {
    let short = true
    const { calls } = stubApi({
      'GET /api/sales/invoices/i-1': () => json(200, stored()),
      'PUT /api/sales/invoices/i-1': () => json(200, stored({ version: 4 })),
      [`GET ${PATH}`]: () => availability(short),
    })
    wrap(<InvoiceForm id="i-1" onClose={() => undefined} />)
    await waitFor(() => expect(warning()).not.toBeNull())

    fireEvent.change(screen.getByRole('textbox', { name: 'Miqdar 1' }), { target: { value: '1' } })
    expect(warning()).toBeNull()

    short = false
    fireEvent.click(screen.getByRole('button', { name: az['form.action.save'] }))
    await screen.findByText(az['form.saved'])
    await waitFor(() => expect(asked(calls)).toHaveLength(2))
    expect(warning()).toBeNull()
  })

  it('shows nothing, and no error, to a user who may not read stock', async () => {
    const refused = json(403, { title: 'Forbidden' })
    const read = vi.spyOn(refused, 'json')
    stubApi({ 'GET /api/sales/invoices/i-1': () => json(200, stored()), [`GET ${PATH}`]: () => refused })
    wrap(<InvoiceForm id="i-1" onClose={() => undefined} />)

    // Handled means the refusal's body was read and everything that follows from it has run, however late it arrives.
    await waitFor(() => expect(read).toHaveBeenCalled())
    await act(async () => {
      await read.mock.results[0].value
      await new Promise((resolve) => setTimeout(resolve, 0))
    })
    expect(warning()).toBeNull()
    expect(screen.queryByRole('alert')).toBeNull()
    expect(screen.queryByRole('alertdialog')).toBeNull()
  })

  it.each([
    ['a posted invoice', { status: 'posted', number: 'FV/2026/0001' }],
    ['a credit note draft', { kind: 'credit_note' }],
  ] as const)('does not ask for %s', async (_name, patch) => {
    const { calls } = stubApi({ 'GET /api/sales/invoices/i-1': () => json(200, stored(patch)) })
    wrap(<InvoiceForm id="i-1" onClose={() => undefined} />)
    await screen.findByRole('button', { name: az['form.action.save'] })
    await new Promise((resolve) => setTimeout(resolve, 20))

    expect(asked(calls)).toHaveLength(0)
  })
})
