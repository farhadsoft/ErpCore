import { act, cleanup, fireEvent, getDefaultNormalizer, render, screen, waitFor, within } from '@testing-library/react'
import { IntlProvider } from 'react-intl'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { DisplayFormatProvider } from '../i18n/displayFormat'
import { formatMoney, type DisplayFormat } from '../i18n/format'
import { PRESETS } from '../i18n/presets'
import az from '../locales/az.json'
import en from '../locales/en.json'
import uk from '../locales/uk.json'
import type { InvoiceSummary } from '../sales/api'
import { DocumentJournal } from './DocumentJournal'

// Nobody holds a permission unless a test gives one; only the short-stock advice asks here.
// Without sales.write the list offers no Create, Copy or deletion mark (GH #1178).
const WRITER = ['sales.write', 'sales.post']
const signedIn = vi.hoisted(() => ({ permissions: ['sales.write', 'sales.post'] }))
vi.mock('../auth/AuthProvider', () => ({ useAuth: () => ({ user: signedIn }) }))

const postedInvoice: InvoiceSummary = {
  id: 'i-0001',
  kind: 'invoice',
  status: 'posted',
  number: 'INV/2026/000001',
  issueDate: '2026-12-01',
  currency: 'AZN',
  gross: '1234.56',
  buyerName: 'Demo Müştəri MMC',
  warehouseId: 'w-0001',
}

const postedCreditNote: InvoiceSummary = {
  id: 'c-0001',
  kind: 'credit_note',
  status: 'posted',
  number: 'CN/2026/000001',
  issueDate: '2026-12-03',
  currency: 'AZN',
  gross: '49.20',
  buyerName: 'Demo Müştəri MMC',
}

const draft: InvoiceSummary = {
  id: 'd-0001',
  kind: 'invoice',
  status: 'draft',
  number: null,
  issueDate: '2026-12-05',
  currency: 'AZN',
  gross: '50.00',
  buyerName: null,
}

const json = (status: number, body: unknown) =>
  new Response(JSON.stringify(body), { status, headers: { 'Content-Type': 'application/json' } })

const pdf = (fileName: string) =>
  new Response('%PDF-1.7 test', {
    status: 200,
    headers: {
      'Content-Type': 'application/pdf',
      'Content-Disposition': `attachment; filename=${fileName}; filename*=UTF-8''${fileName}`,
    },
  })

type Calls = { url: URL; init?: RequestInit }[]

const line = (lineNo: number, productName: string, quantity: string, unitCode: string, gross: string) => ({
  id: `l-${lineNo}`,
  lineNo,
  productId: `p-${lineNo}`,
  productName,
  unitCode,
  quantity,
  unitPrice: '1.00',
  discountPercent: '0',
  vatRateCode: 'STD',
  vatPercent: '18',
  net: gross,
  vat: '0.00',
  gross,
})

/** The draft as its own read answers it. */
const detail = (patch: object = {}) => ({
  ...draft,
  customerId: 'cu-1',
  saleDate: draft.issueDate,
  dueDate: null,
  warehouseId: 'w-0001',
  net: '50.00',
  vat: '0.00',
  exemptionBasis: null,
  lines: [line(1, 'Antifriz G12', '4.000', 'C62', '20.00'), line(2, 'Yağ 5W-30', '1.500', 'LTR', '30.00')],
  version: 1,
  ...patch,
})

/** Answers the post question's "Bəli" once the lines are there. */
async function confirmPost(catalog: Record<string, string> = az) {
  const yes = within(screen.getByRole('alertdialog')).getByRole('button', { name: catalog['journal.confirm.yes'] })
  await waitFor(() => expect((yes as HTMLButtonElement).disabled).toBe(false))
  fireEvent.click(yes)
}

/** Answers the list from `pages` in order, the warehouses from `warehouses`, a pdf with `pdfAnswer` and a post with `postAnswer`. */
function stubApi(
  pages: Array<InvoiceSummary[] | Response>,
  options: {
    pdfAnswer?: () => Promise<Response>
    postAnswer?: () => Promise<Response>
    warehouses?: Response
    markAnswer?: () => Promise<Response>
    members?: Response
    /** The names alone, which the audit log's right gives. */
    names?: Response
    /** One invoice by id, which the post question reads for its lines. */
    detailAnswer?: () => Promise<Response>
  } = {},
) {
  const queue = [...pages]
  const calls: Calls = []
  const fetch = vi.fn(async (input: RequestInfo | URL, init?: RequestInit) => {
    if (String(input).endsWith('/company/calendar')) return new Response(JSON.stringify({ timeZone: 'Asia/Baku', today: new Date().toISOString().slice(0, 10) }))
    const url = new URL(String(input), 'http://localhost')
    calls.push({ url, init })
    if (url.pathname === '/api/inventory/warehouses') {
      return options.warehouses ?? json(200, [{ id: 'w-0001', code: 'MAIN', name: 'Əsas anbar', isActive: true, version: 1 }])
    }
    // The customer filter reads its definition; `pages` are the list's alone.
    if (url.pathname.startsWith('/api/metadata/')) return json(404, { title: 'Not found' })
    if (url.pathname === '/api/identity/members') return options.members ?? json(200, [{ userId: 'u-9', email: 'seller@example.com' }])
    if (url.pathname === '/api/identity/members/names') return options.names ?? json(403, { title: 'Forbidden' })
    // The journal's question whether this member may export; `pages` are the list's alone.
    if (url.pathname.endsWith('/export')) return json(403, { title: 'Forbidden' })
    if (url.pathname.endsWith('/pdf')) return (options.pdfAnswer ?? (async () => pdf('x.pdf')))()
    if (url.pathname.endsWith('-for-deletion')) return (options.markAnswer ?? (async () => json(200, {})))()
    if (url.pathname.endsWith('/post')) return (options.postAnswer ?? (async () => json(200, {})))()
    if (/^\/api\/sales\/invoices\/[^/]+$/.test(url.pathname)) return (options.detailAnswer ?? (async () => json(200, detail())))()
    const next = queue.shift() ?? []
    return next instanceof Response || next instanceof Promise ? next : json(200, next)
  })
  vi.stubGlobal('fetch', fetch)
  return { fetch, calls, lists: () => calls.filter(({ url }) => url.pathname === '/api/sales/invoices') }
}

/** The customer catalog behind `api`: the only place a changed customer's name comes from. */
function nameCustomers(api: ReturnType<typeof stubApi>, names: Record<string, string>) {
  const others = api.fetch.getMockImplementation()!
  let asked = 0
  let broken = false
  let gate = Promise.resolve()
  let open = () => {}
  api.fetch.mockImplementation(async (input, init) => {
    const url = new URL(String(input), 'http://localhost')
    if (url.pathname === '/api/metadata/entities/customer') {
      return json(200, { name: 'customer', label: { en: 'Customer' }, fields: [{ name: 'name', type: 'string', label: { en: 'Name' } }] })
    }
    if (url.pathname === '/api/metadata/records/customer') {
      asked += 1
      await gate
      if (broken) return json(500, { title: 'Broken.' })
      return json(200, { items: Object.entries(names).map(([id, name]) => ({ id, version: 1, data: { name } })), nextCursor: null })
    }
    return others(input, init)
  })
  return {
    asked: () => asked,
    hold: () => void (gate = new Promise<void>((resolve) => (open = resolve))),
    release: () => open(),
    fail: () => void (broken = true),
    mend: () => void (broken = false),
  }
}

function renderPage(
  locale: 'en' | 'az' = 'az',
  kind: 'invoice' | 'credit_note' = 'invoice',
  props: { userId?: string; onOpen?: (row: InvoiceSummary) => void; onOpenOrder?: (orderId: string) => void } = {},
) {
  render(
    <IntlProvider locale={locale} messages={locale === 'az' ? az : en} defaultLocale="en">
      <DocumentJournal kind={kind} {...props} />
    </IntlProvider>,
  )
}

// The header and the body; the page totals under them are not a document.
const rows = () => screen.getAllByRole('row').filter((row) => !row.closest('tfoot'))
const body = () => within(document.querySelector('tbody')!)
const states = () => Array.from(document.querySelectorAll('tbody .state'), (state) => state.getAttribute('data-state'))
const columns = () =>
  within(rows()[0])
    .getAllByRole('columnheader')
    .map((cell) => cell.textContent)
const text = (...keys: string[]) => keys.map((key) => (az as Record<string, string>)[key])
const openChooser = () => fireEvent.click(screen.getByRole('button', { name: az['journal.columns'] }))
const toggle = (key: keyof typeof az) => fireEvent.click(screen.getByRole('checkbox', { name: az[key] }))

const action = (key: string, catalog: Record<string, string> = az) =>
  screen.getByRole('button', { name: new RegExp(`^(\\+ )?${catalog[key]}$`) })
const enabled = (button: HTMLElement) => button.getAttribute('aria-disabled') !== 'true' && !(button as HTMLButtonElement).disabled
const select = (number: string) => fireEvent.click(screen.getByRole('button', { name: number }))

let saved: { download: string; href: string }[]
let createObjectURL: ReturnType<typeof vi.fn>
let revokeObjectURL: ReturnType<typeof vi.fn>

describe('DocumentJournal', () => {
  beforeEach(() => {
    saved = []
    createObjectURL = vi.fn(() => 'blob:http://localhost/pdf-1')
    revokeObjectURL = vi.fn()
    // jsdom has no blob URLs; they exist for each test only.
    Object.defineProperty(URL, 'createObjectURL', { value: createObjectURL, configurable: true, writable: true })
    Object.defineProperty(URL, 'revokeObjectURL', { value: revokeObjectURL, configurable: true, writable: true })
    // jsdom would try to navigate; the click only records what the browser would save.
    vi.spyOn(HTMLAnchorElement.prototype, 'click').mockImplementation(function (this: HTMLAnchorElement) {
      saved.push({ download: this.download, href: this.getAttribute('href') ?? '' })
    })
  })

  afterEach(async () => {
    cleanup()
    signedIn.permissions = WRITER
    // saveBlob revokes on a 0 ms timer; let it run before the stubs go.
    await new Promise((resolve) => setTimeout(resolve, 0))
    vi.restoreAllMocks()
    vi.unstubAllGlobals()
    localStorage.clear()
    delete (URL as unknown as Record<string, unknown>).createObjectURL
    delete (URL as unknown as Record<string, unknown>).revokeObjectURL
  })

  it('says under the toolbar what to select, and a key pressed then is answered (GH #820)', async () => {
    stubApi([[postedInvoice, draft]])
    renderPage('az')
    await screen.findByText('INV/2026/000001')
    const line = () => document.querySelector('.off-reasons')!.textContent
    expect(line()).toContain(`${az['journal.reason.select'].replace(/\.$/, '')}: `)
    expect(line()).toContain(az['journal.action.post'])

    fireEvent.keyDown(screen.getByRole('button', { name: 'INV/2026/000001' }), { key: 'Delete' })
    expect(document.querySelector('.off-bubble')?.textContent).toBe(az['journal.reason.select'])

    select('INV/2026/000001')
    await waitFor(() => expect(line()).not.toContain(az['journal.reason.select'].replace(/\.$/, '')))
    // What a posted invoice still cannot do is said instead.
    expect(line()).toContain(az['journal.reason.onlyDraft'].replace(/\.$/, ''))
  })

  it('lists documents with status, number, date, customer, warehouse, amount and status word', async () => {
    stubApi([[postedInvoice, draft]])
    renderPage('az')

    await screen.findByText('INV/2026/000001')
    const listed = rows()
    // The header row plus two documents, in the order the API sent them.
    expect(listed).toHaveLength(3)
    const headers = within(listed[0]).getAllByRole('columnheader').map((cell) => cell.textContent)
    expect(headers).toEqual(
      ['journal.column.status', 'journal.column.date', 'journal.column.number', 'journal.column.customer', 'journal.column.warehouse', 'journal.column.amount', 'journal.column.currency', 'journal.column.order', 'journal.column.comment', 'journal.column.employee', 'journal.column.responsible'].map(
        (key) => (az as Record<string, string>)[key],
      ),
    )
    const [invoiceRow, draftRow] = listed.slice(1).map((row) => within(row))

    expect(invoiceRow.getByText('INV/2026/000001')).toBeTruthy()
    expect(invoiceRow.getByText('01.12.2026')).toBeTruthy()
    expect(invoiceRow.getByText('Demo Müştəri MMC')).toBeTruthy()
    await waitFor(() => expect(invoiceRow.getByText('Əsas anbar')).toBeTruthy())
    // The az money pattern groups with a no-break space; the default matcher would fold it into a plain one.
    const exact = { normalizer: getDefaultNormalizer({ collapseWhitespace: false }) }
    expect(formatMoney('1234.56', 'AZN', PRESETS.az)).toBe('1 234,56 ₼')
    expect(invoiceRow.getByText('1 234,56 ₼', exact)).toBeTruthy()
    expect(invoiceRow.getByText(az['sales.status.posted'])).toBeTruthy()

    // A draft has no number, no buyer, no warehouse and no order: "—" for each.
    expect(draftRow.getAllByText(az['sales.missing'])).toHaveLength(7)
    expect(draftRow.getByText(az['sales.status.draft'])).toBeTruthy()
    expect(screen.getByText('2 sənəd')).toBeTruthy()
    expect(screen.getByText(az['journal.hint.open'])).toBeTruthy()
  })

  it('shows the comment and the creator’s email, and a dash for one it cannot name', async () => {
    stubApi([
      [
        { ...postedInvoice, comment: 'Günortadan əvvəl çatdırın', createdBy: 'u-9' },
        { ...draft, createdBy: 'u-unknown' },
      ],
    ])
    renderPage('az')

    const comment = await screen.findByText('Günortadan əvvəl çatdırın')
    expect(comment.title).toBe('Günortadan əvvəl çatdırın')
    await screen.findByText('seller@example.com')
    expect(screen.queryByText('u-unknown')).toBeNull()
  })

  it('names who entered a sale to a member who reads the audit log but not the members (decision 224)', async () => {
    stubApi([[{ ...postedInvoice, createdBy: 'u-9' }]], {
      members: json(403, { title: 'Forbidden' }),
      names: json(200, [{ userId: 'u-9', email: 'seller@example.com' }]),
    })
    renderPage('az')

    expect(await screen.findByText('seller@example.com')).toBeTruthy()
  })

  it('shows the dash as the creator to a user who may not read the members', async () => {
    const api = stubApi([[{ ...postedInvoice, createdBy: 'u-9' }]], { members: json(403, { title: 'Forbidden' }) })
    renderPage('az')
    await screen.findByText('INV/2026/000001')
    await waitFor(() => expect(api.calls.some(({ url }) => url.pathname === '/api/identity/members')).toBe(true))

    expect(screen.queryByText('u-9')).toBeNull()
    expect(screen.queryByRole('alert')).toBeNull()
  })

  it('shows each row’s currency and links only a row that has an order', async () => {
    const onOpenOrder = vi.fn()
    const onOpen = vi.fn()
    stubApi([[{ ...postedInvoice, orderId: 'o-0007' }, { ...draft, currency: 'EUR' }]])
    renderPage('az', 'invoice', { onOpenOrder, onOpen })
    await screen.findByText('INV/2026/000001')

    const [ordered, plain] = rows().slice(1).map((row) => within(row))
    expect(ordered.getByText('AZN')).toBeTruthy()
    expect(plain.getByText('EUR')).toBeTruthy()
    expect(plain.queryByRole('button', { name: az['journal.column.order'] })).toBeNull()

    const link = ordered.getByRole('button', { name: az['journal.column.order'] })
    fireEvent.click(link)
    fireEvent.keyDown(link, { key: 'Enter' })
    expect(onOpenOrder.mock.calls).toEqual([['o-0007']])
    // The order opens instead of the invoice, not along with it.
    expect(onOpen).not.toHaveBeenCalled()
  })

  it('shows the number of the order an invoice was made from as its link (ERPCO-584)', async () => {
    const onOpenOrder = vi.fn()
    stubApi([[{ ...postedInvoice, orderId: 'o-0007', orderNumber: 'SF/2026/0007' }]])
    renderPage('az', 'invoice', { onOpenOrder })

    fireEvent.click(await screen.findByRole('button', { name: 'SF/2026/0007' }))
    expect(onOpenOrder.mock.calls).toEqual([['o-0007']])
  })

  it('keeps a hidden column hidden for that user only, and never offers to hide number or date', async () => {
    stubApi([[postedInvoice], [postedInvoice], [postedInvoice]])
    renderPage('az', 'invoice', { userId: 'u-1' })
    await screen.findByText('INV/2026/000001')

    openChooser()
    expect(screen.getAllByRole('checkbox').map((box) => box.parentElement?.textContent)).toEqual(
      text(
        'journal.column.customer',
        'journal.column.warehouse',
        'journal.column.amount',
        'journal.column.currency',
        'journal.column.order',
        'journal.column.status',
        'journal.column.comment',
        'journal.column.employee',
        'journal.column.responsible',
      ),
    )
    toggle('journal.column.customer')
    toggle('journal.column.amount')
    const kept = text(
      'journal.column.status',
      'journal.column.date',
      'journal.column.number',
      'journal.column.warehouse',
      'journal.column.currency',
      'journal.column.order',
      'journal.column.comment',
      'journal.column.employee',
      'journal.column.responsible',
    )
    expect(columns()).toEqual(kept)
    expect(screen.queryByText('Demo Müştəri MMC')).toBeNull()

    cleanup()
    renderPage('az', 'invoice', { userId: 'u-1' })
    await screen.findByText('INV/2026/000001')
    expect(columns()).toEqual(kept)

    cleanup()
    renderPage('az', 'invoice', { userId: 'u-2' })
    await screen.findByText('INV/2026/000001')
    expect(columns()).toHaveLength(11)
  })

  it('has no Order column on returns and remembers their columns apart from sales', async () => {
    stubApi([[postedInvoice], [postedCreditNote]])
    renderPage('az', 'invoice', { userId: 'u-1' })
    await screen.findByText('INV/2026/000001')
    openChooser()
    toggle('journal.column.warehouse')

    cleanup()
    renderPage('az', 'credit_note', { userId: 'u-1' })
    await screen.findByText('CN/2026/000001')
    expect(columns()).toEqual(
      text(
        'journal.column.status',
        'journal.column.date',
        'journal.column.number',
        'journal.column.customer',
        'journal.column.warehouse',
        'journal.column.amount',
        'journal.column.currency',
        'journal.column.employee',
        'journal.column.responsible',
      ),
    )
    openChooser()
    expect(screen.queryByRole('checkbox', { name: az['journal.column.order'] })).toBeNull()
    expect(screen.queryByRole('checkbox', { name: az['journal.column.comment'] })).toBeNull()
  })

  it('shows every column when the browser storage is broken or blocked, and still lets one be hidden', async () => {
    localStorage.setItem('erpcore.journal.columns.invoice.u-1', '{not json')
    stubApi([[postedInvoice], [postedInvoice]])
    renderPage('az', 'invoice', { userId: 'u-1' })
    await screen.findByText('INV/2026/000001')
    expect(columns()).toHaveLength(11)

    cleanup()
    const blocked = () => {
      throw new Error('blocked')
    }
    vi.stubGlobal('localStorage', { getItem: blocked, setItem: blocked, removeItem: blocked, clear: () => undefined })
    renderPage('az', 'invoice', { userId: 'u-1' })
    await screen.findByText('INV/2026/000001')
    expect(columns()).toHaveLength(11)
    openChooser()
    // The state keeps its column: hiding it leaves the icon, with the name for a screen reader.
    toggle('journal.column.status')
    expect(columns()).toHaveLength(11)
    const mark = document.querySelector('tbody .state')!
    expect(mark.getAttribute('title')).toBe(az['sales.status.posted'])
    expect(mark.querySelector('.visually-hidden')!.textContent).toBe(az['sales.status.posted'])
  })

  it('asks the server for one kind and shows an unknown warehouse as a dash', async () => {
    const api = stubApi([[postedInvoice]], { warehouses: json(403, { title: 'Forbidden' }) })
    renderPage('az')

    await screen.findByText('INV/2026/000001')
    expect(api.lists()[0].url.searchParams.get('kind')).toBe('invoice')
    expect(within(rows()[1]).getAllByText(az['sales.missing'])).toHaveLength(5) // the warehouse, the order, the comment and the responsible
  })

  it('shows credit notes read-only under Qaytarmalar, with the tag', async () => {
    const api = stubApi([[postedCreditNote]])
    renderPage('az', 'credit_note')

    await screen.findByText('CN/2026/000001')
    expect(api.lists()[0].url.searchParams.get('kind')).toBe('credit_note')
    expect(screen.getByRole('heading', { name: az['journal.title.credit_note'] })).toBeTruthy()
    expect(screen.getByText(az['sales.kind.creditNote'])).toBeTruthy()
    for (const key of ['journal.action.create', 'journal.action.copy', 'journal.action.post'] as const) {
      expect(screen.queryByRole('button', { name: az[key] })).toBeNull()
    }
    select('CN/2026/000001')
    expect(enabled(action('journal.action.print'))).toBe(true)
  })

  it('offers Çap on a selected posted document only', async () => {
    stubApi([[postedInvoice, draft]])
    renderPage('az')
    await screen.findByText('INV/2026/000001')

    expect(enabled(action('journal.action.print'))).toBe(false)
    select('INV/2026/000001')
    expect(enabled(action('journal.action.print'))).toBe(true)
    fireEvent.click(rows()[2])
    expect(enabled(action('journal.action.print'))).toBe(false)
  })

  it('downloads the pdf through the api and saves it under the server name without leaving the page', async () => {
    const api = stubApi([[postedInvoice]], { pdfAnswer: async () => pdf('INV-2026-000001.pdf') })
    renderPage('az')
    await screen.findByText('INV/2026/000001')
    select('INV/2026/000001')

    fireEvent.click(action('journal.action.print'))

    await waitFor(() => expect(saved).toHaveLength(1))
    expect(saved[0]).toEqual({ download: 'INV-2026-000001.pdf', href: 'blob:http://localhost/pdf-1' })
    const pdfCalls = api.calls.filter(({ url }) => url.pathname.endsWith('/pdf'))
    expect(pdfCalls).toHaveLength(1)
    expect(pdfCalls[0].url.pathname).toBe('/api/sales/invoices/i-0001/pdf')
    expect(await ((createObjectURL.mock.calls[0] as unknown[])[0] as Blob).text()).toBe('%PDF-1.7 test')
    await waitFor(() => expect(revokeObjectURL).toHaveBeenCalledWith('blob:http://localhost/pdf-1'))
    expect(document.querySelectorAll('a[href^="/api/"]')).toHaveLength(0)
    expect(screen.queryByRole('alert')).toBeNull()
  })

  it.each([
    ['a conflict', async () => json(409, { title: 'A draft has no document yet.', code: 'sales.invoice_not_posted' }), az['refusal.sales.invoice_not_posted']],
    ['access denied', async () => json(403, { title: 'Forbidden' }), az['sales.forbidden']],
  ])('shows %s in the page, saves nothing and lets the user try again', async (_case, answer, reason) => {
    stubApi([[postedInvoice]], { pdfAnswer: answer })
    renderPage('az')
    await screen.findByText('INV/2026/000001')
    select('INV/2026/000001')

    fireEvent.click(action('journal.action.print'))

    const alert = await screen.findByRole('alert')
    expect(alert.textContent).toContain(reason)
    expect(alert.textContent).toContain('INV/2026/000001')
    expect(saved).toHaveLength(0)
    expect(createObjectURL).not.toHaveBeenCalled()
    await waitFor(() => expect(enabled(action('journal.action.print'))).toBe(true))
  })

  it('shows the pdf over the app on a phone instead of downloading it (GH #895)', async () => {
    vi.stubGlobal('matchMedia', (query: string) => ({
      matches: query === 'screen and (max-width: 600px)',
      addEventListener: () => undefined,
      removeEventListener: () => undefined,
    }))
    const downloaded = vi.spyOn(HTMLAnchorElement.prototype, 'click').mockImplementation(() => undefined)
    stubApi([[postedInvoice]], { pdfAnswer: async () => pdf('INV-2026-000001.pdf') })
    renderPage('az')
    await screen.findByText('INV/2026/000001')
    select('INV/2026/000001')

    fireEvent.click(action('journal.action.print'))

    expect(await screen.findByRole('dialog', { name: 'Qaimə INV/2026/000001' })).toBeTruthy()
    expect(downloaded).not.toHaveBeenCalled()
    downloaded.mockRestore()
  })

  it('disables the button while its download runs', async () => {
    let answer: (response: Response) => void = () => {}
    stubApi([[postedInvoice]], { pdfAnswer: () => new Promise<Response>((resolve) => (answer = resolve)) })
    renderPage('az')
    await screen.findByText('INV/2026/000001')
    select('INV/2026/000001')

    fireEvent.click(action('journal.action.print'))

    await waitFor(() => expect((action('journal.action.print') as HTMLButtonElement).disabled).toBe(true))
    answer(pdf('INV-2026-000001.pdf'))
    await waitFor(() => expect((action('journal.action.print') as HTMLButtonElement).disabled).toBe(false))
    expect(saved).toHaveLength(1)
    await waitFor(() => expect(revokeObjectURL).toHaveBeenCalledWith('blob:http://localhost/pdf-1'))
  })

  it('posts a selected draft only after the confirmation, with an Idempotency-Key', async () => {
    const api = stubApi([[draft], [{ ...draft, status: 'posted', number: 'INV/2026/000009' }]])
    renderPage('az')
    await screen.findByText('50,00 ₼', { exact: false, normalizer: getDefaultNormalizer({ collapseWhitespace: false }) }).catch(() => null)
    await waitFor(() => expect(rows()).toHaveLength(2))
    expect(enabled(action('journal.action.post'))).toBe(false)
    fireEvent.click(rows()[1])
    expect(enabled(action('journal.action.post'))).toBe(true)

    fireEvent.click(action('journal.action.post'))

    const dialog = screen.getByRole('alertdialog')
    expect(within(dialog).getByText(az['journal.post.confirm'])).toBeTruthy()
    expect(api.calls.some(({ url }) => url.pathname.endsWith('/post'))).toBe(false)

    await confirmPost()

    await screen.findByText('INV/2026/000009')
    const posts = api.calls.filter(({ url }) => url.pathname.endsWith('/post'))
    expect(posts).toHaveLength(1)
    expect(posts[0].url.pathname).toBe('/api/sales/invoices/d-0001/post')
    expect(posts[0].init?.method).toBe('POST')
    expect(new Headers(posts[0].init?.headers).get('Idempotency-Key')).toMatch(/^[0-9a-f-]{36}$/)
  })

  it('posts the version its question showed (decision 122)', async () => {
    const api = stubApi([[draft]], { detailAnswer: async () => json(200, detail({ version: 7 })) })
    renderPage('az')
    await waitFor(() => expect(rows()).toHaveLength(2))
    fireEvent.click(rows()[1])
    fireEvent.click(action('journal.action.post'))
    await confirmPost()

    const posts = () => api.calls.filter(({ url }) => url.pathname.endsWith('/post'))
    await waitFor(() => expect(posts()).toHaveLength(1))
    expect(JSON.parse(String(posts()[0].init?.body))).toMatchObject({ version: 7 })
  })

  it('asks about the date, customer and warehouse of the document as read, not of the row (decision 122)', async () => {
    const changed = { issueDate: '2026-03-09', customerId: 'cu-2', buyerName: null, warehouseId: 'w-0002' }
    const api = stubApi([[{ ...draft, customerId: 'cu-1' }]], {
      warehouses: json(200, [
        { id: 'w-0001', code: 'MAIN', name: 'Əsas anbar', isActive: true, version: 1 },
        { id: 'w-0002', code: 'SHOP', name: 'Mağaza anbarı', isActive: true, version: 1 },
      ]),
      detailAnswer: async () => json(200, detail(changed)),
    })
    nameCustomers(api, { 'cu-2': 'Yeni Müştəri' })
    renderPage('az')
    await waitFor(() => expect(rows()).toHaveLength(2))
    fireEvent.click(rows()[1])
    fireEvent.click(action('journal.action.post'))

    const dialog = screen.getByRole('alertdialog')
    await waitFor(() => expect(dialog.textContent).toContain('Yeni Müştəri'))
    expect(dialog.textContent).toContain('09.03.2026')
    expect(dialog.textContent).toContain('Mağaza anbarı')
    expect(dialog.textContent).not.toContain('Əsas anbar')
  })

  it('waits for the name of another customer before Yes, and never shows the row one', async () => {
    const api = stubApi([[{ ...draft, customerId: 'cu-1', customerName: 'Köhnə Müştəri' }]], {
      detailAnswer: async () => json(200, detail({ customerId: 'cu-3', issueDate: '2026-03-09' })),
    })
    const named = nameCustomers(api, { 'cu-3': 'Başqa Müştəri' })
    named.hold()
    renderPage('az')
    await waitFor(() => expect(rows()).toHaveLength(2))
    fireEvent.click(rows()[1])
    fireEvent.click(action('journal.action.post'))

    const dialog = screen.getByRole('alertdialog')
    const yes = () => within(dialog).getByRole('button', { name: az['journal.confirm.yes'] }) as HTMLButtonElement
    await waitFor(() => expect(named.asked()).toBe(1))
    expect(yes().disabled).toBe(true)

    named.release()
    await waitFor(() => expect(yes().disabled).toBe(false))
    expect(dialog.textContent).toContain('Başqa Müştəri')
    expect(dialog.textContent).not.toContain('Köhnə Müştəri')
  })

  it('keeps Yes waiting when the other customer cannot be read, and reads again on the retry', async () => {
    const api = stubApi([[{ ...draft, customerId: 'cu-1' }]], { detailAnswer: async () => json(200, detail({ customerId: 'cu-4' })) })
    const named = nameCustomers(api, { 'cu-4': 'Üçüncü Müştəri' })
    named.fail()
    renderPage('az')
    await waitFor(() => expect(rows()).toHaveLength(2))
    fireEvent.click(rows()[1])
    fireEvent.click(action('journal.action.post'))

    const dialog = screen.getByRole('alertdialog')
    const retry = await within(dialog).findByRole('button', { name: az['journal.retry'] })
    expect((within(dialog).getByRole('button', { name: az['journal.confirm.yes'] }) as HTMLButtonElement).disabled).toBe(true)

    named.mend()
    fireEvent.click(retry)
    await waitFor(() => expect(dialog.textContent).toContain('Üçüncü Müştəri'))
  })

  it("names the same customer from the row, without asking the catalog", async () => {
    const api = stubApi([[{ ...draft, customerId: 'cu-1', customerName: 'Köhnə Müştəri' }]])
    const named = nameCustomers(api, {})
    renderPage('az')
    await waitFor(() => expect(rows()).toHaveLength(2))
    fireEvent.click(rows()[1])
    fireEvent.click(action('journal.action.post'))

    const dialog = screen.getByRole('alertdialog')
    await within(dialog).findByText('Antifriz G12', { exact: false })
    expect(dialog.textContent).toContain('Köhnə Müştəri')
    expect(named.asked()).toBe(0)
  })

  it('reads the list again when the post finds the document changed elsewhere', async () => {
    const api = stubApi([[draft], [{ ...draft, gross: '999.00' }]], {
      postAnswer: async () => json(409, { title: 'Changed.', code: 'sales.stale_version' }),
    })
    renderPage('az')
    await waitFor(() => expect(rows()).toHaveLength(2))
    fireEvent.click(rows()[1])
    fireEvent.click(action('journal.action.post'))
    await confirmPost()

    await screen.findByText(az['refusal.sales.stale_version'], { exact: false })
    fireEvent.click(screen.getByRole('button', { name: az['dialog.ok'] }))
    await waitFor(() => expect(rows()[1].textContent).toContain('999,00'))
    expect(api.calls.filter(({ url }) => url.pathname.endsWith('/post'))).toHaveLength(1)
  })

  it('takes a new Idempotency-Key when the draft changed after a lost answer, and keeps it when it did not', async () => {
    let version = 1
    const api = stubApi([[draft]], {
      detailAnswer: async () => json(200, detail({ version })),
      postAnswer: async () => {
        throw new TypeError('Failed to fetch')
      },
    })
    renderPage('az')
    await waitFor(() => expect(rows()).toHaveLength(2))
    fireEvent.click(rows()[1])
    const posts = () => api.calls.filter(({ url }) => url.pathname.endsWith('/post'))
    const post = async (nth: number) => {
      fireEvent.click(action('journal.action.post'))
      await confirmPost()
      await waitFor(() => expect(posts()).toHaveLength(nth))
      // The failure is said in its own dialog, which is closed before the next try.
      const said = await screen.findByRole('alertdialog')
      fireEvent.click(within(said).getAllByRole('button').at(-1)!)
      await waitFor(() => expect(screen.queryByRole('alertdialog')).toBeNull())
      return new Headers(posts()[nth - 1].init?.headers).get('Idempotency-Key')
    }
    const first = await post(1)
    expect(await post(2)).toBe(first)

    version = 2
    expect(await post(3)).not.toBe(first)
  })

  it('reads the list again instead of posting an invoice that is posted already', async () => {
    const api = stubApi([[draft], [{ ...draft, status: 'posted', number: 'INV/2026/000009' }]], {
      detailAnswer: async () => json(200, detail({ status: 'posted', version: 2 })),
    })
    renderPage('az')
    await waitFor(() => expect(rows()).toHaveLength(2))
    fireEvent.click(rows()[1])
    fireEvent.click(action('journal.action.post'))
    await confirmPost()

    await screen.findByText('INV/2026/000009')
    expect(api.calls.some(({ url }) => url.pathname.endsWith('/post'))).toBe(false)
  })

  it('does not post when the confirmation is cancelled', async () => {
    const api = stubApi([[draft]])
    renderPage('az')
    await waitFor(() => expect(rows()).toHaveLength(2))
    fireEvent.click(rows()[1])
    fireEvent.click(action('journal.action.post'))

    fireEvent.click(within(screen.getByRole('alertdialog')).getByRole('button', { name: az['journal.confirm.no'] }))

    expect(screen.queryByRole('alertdialog')).toBeNull()
    expect(api.calls.some(({ url }) => url.pathname.endsWith('/post'))).toBe(false)
  })

  it('shows the reason when a post is refused', async () => {
    stubApi([[draft]], { postAnswer: async () => json(409, { title: 'The stock is short.' }) })
    renderPage('az')
    await waitFor(() => expect(rows()).toHaveLength(2))
    fireEvent.click(rows()[1])
    fireEvent.click(action('journal.action.post'))
    await confirmPost()

    expect((await screen.findByRole('alertdialog')).textContent).toContain('The stock is short.')
  })

  const shortage = {
    title: 'Only 1234.5 of P-1 Süd in stock; 2000 requested.',
    code: 'inventory.insufficient_stock',
    productId: 'p-1',
    productCode: 'P-1',
    productName: 'Süd',
    available: '1234.5',
    requested: '2000',
  }

  /** Posts the one draft, the server refuses with `problem`, and returns what the screen says (no-break spaces as spaces). */
  async function refusedPost(problem: object, locale: 'en' | 'az' | 'uk' = 'az', companyFormat: DisplayFormat | null = null) {
    const catalog = { az, en, uk }[locale]
    stubApi([[draft]], { postAnswer: async () => json(409, problem) })
    render(
      <IntlProvider locale={locale} messages={catalog} defaultLocale="en">
        <DisplayFormatProvider companyFormat={companyFormat}>
          <DocumentJournal kind="invoice" />
        </DisplayFormatProvider>
      </IntlProvider>,
    )
    await waitFor(() => expect(rows()).toHaveLength(2))
    fireEvent.click(rows()[1])
    fireEvent.click(action('journal.action.post', catalog))
    await confirmPost(catalog)
    return (await screen.findByRole('alertdialog')).textContent!.replaceAll('\u00a0', ' ')
  }

  it.each([
    ['az', 'Süd (P-1): anbarda kifayət qədər yoxdur. Mövcud: 1 234,5 Ədəd, tələb olunan: 2 000 Ədəd.'],
    ['en', 'Not enough stock of Süd (P-1): 1,234.5 Piece available, 2,000 Piece requested.'],
    ['uk', 'Недостатньо товару Süd (P-1): є 1 234,5 Штука, потрібно 2 000 Штука.'],
  ] as const)('says a stock shortage in %s, with the quantities in that format', async (locale, sentence) => {
    const said = await refusedPost(shortage, locale)

    expect(said).toContain(sentence)
    expect(said).not.toContain('Only 1234.5')
  })

  it('names the sale by its date and says both ways out when the books are closed (decision 224)', async () => {
    const said = await refusedPost({ title: 'Refused.', code: 'identity.period_closed', closedUntil: '2026-12-31' })

    expect(said).toContain(az['form.postClosed.sale'].replace('{of}', '05.12.2026').replace('{closed}', '31.12.2026'))
  })

  it('prints the shortage quantities in the company display format, not the language preset', async () => {
    const companyFormat: DisplayFormat = { ...PRESETS.en, number: { decimal: ',', group: "'" } }

    const said = await refusedPost(shortage, 'en', companyFormat)

    expect(said).toContain("1'234,5 Piece available, 2'000 Piece requested")
  })

  it.each(['productCode', 'productName', 'available', 'requested'])(
    'says the code\'s own sentence, not the server\'s title, when the shortage carries no %s',
    async (field) => {
      const said = await refusedPost({ ...shortage, [field]: null })

      expect(said).toContain(az['refusal.inventory.insufficient_stock'])
      expect(said).not.toContain(shortage.title)
    },
  )

  /** What a problem body carries: a W3C traceparent, of which the page keeps the trace id. */
  const TRACE = '4bf92f3577b34da6a3ce929d0e0e4736'
  const traceId = `00-${TRACE}-00f067aa0ba902b7-01`
  const part = (selector: string) => document.querySelector(selector)?.textContent?.replaceAll('\u00a0', ' ')
  const sentenceOf = () =>
    screen.getByRole('alertdialog').querySelector('.confirm-text p')!.firstChild!.textContent!.replaceAll('\u00a0', ' ')

  it.each([
    [
      'az',
      'Sənəd təsdiqlənmədi (sətir 2): Yağ 5W-30 (P-2): anbarda kifayət qədər yoxdur. Mövcud: 2 Litr, tələb olunan: 5 Litr.',
      'Miqdarı azaldın və ya başqa anbar seçin. Mal gəlibsə, əvvəlcə onu anbara mədaxil etmək lazımdır.',
      `Dəstək üçün: inventory.insufficient_stock · ${TRACE}`,
    ],
    [
      'en',
      'The document was not posted (line 2): Not enough stock of Yağ 5W-30 (P-2): 2 Litre available, 5 Litre requested.',
      'Reduce the quantity or choose another warehouse. If the goods have arrived, receive them into stock first.',
      `For support: inventory.insufficient_stock · ${TRACE}`,
    ],
  ] as const)('says a refused post in %s as the document does: the unit, the next step, the reference apart', async (locale, sentence, next, reference) => {
    signedIn.permissions = [...WRITER, 'inventory.write']
    await refusedPost(
      { ...shortage, productId: 'p-2', productCode: 'P-2', productName: 'Yağ 5W-30', available: '2.0000', requested: '5.0000', traceId },
      locale,
    )

    expect(sentenceOf()).toBe(sentence)
    expect(part('.problem-next')).toBe(`${locale === 'az' ? az['form.keptAsDraft'] : en['form.keptAsDraft']} ${next}`)
    expect(part('.problem-reference')).toBe(reference)
    expect(screen.getByRole('alertdialog').textContent).not.toContain('[')
    expect(screen.queryByRole('alert')).toBeNull()
  })

  it.each([
    ['az', 'Qaralama qaimə (27.12.2026), Acme MMC: «Əsas anbar» anbarında Yağ 5W-30 (P-2) 2 Litr var, 5 Litr tələb olunur.'],
    ['en', 'Draft invoice of 2026-12-27, Acme MMC: warehouse “Əsas anbar” has 2 Litre of Yağ 5W-30 (P-2); 5 Litre requested.'],
  ] as const)('names the sale in %s when the server sends it (decision 174)', async (locale, sentence) => {
    await refusedPost(
      {
        ...shortage, productId: 'p-2', productCode: 'P-2', productName: 'Yağ 5W-30', available: '2.0000', requested: '5.0000',
        issueDate: '2026-12-27', warehouseName: 'Əsas anbar', customerName: 'Acme MMC',
      },
      locale,
    )

    expect(sentenceOf()).toContain(sentence)
  })

  it('asks a member who may not receive goods to ask someone who may (GH #1139)', async () => {
    signedIn.permissions = ['sales.read', 'sales.post']
    await refusedPost({ ...shortage, traceId }, 'en')

    expect(part('.problem-next')).toBe(`${en['form.keptAsDraft']} ${en['form.availability.next.noReceipt']}`)
  })

  it('names the line a refusal points at, gives no next step for another refusal, and closes on OK', async () => {
    await refusedPost({ title: 'Server title.', code: 'sales.product_invalid', errors: { '/lines/1/productId': ['Server field.'] }, traceId })

    expect(sentenceOf()).toBe(
      'Sənəd təsdiqlənmədi (sətir 2): Yağ 5W-30: Bu məhsul aktiv deyil və ya silinməyə işarəlidir. Başqa məhsul seçin və ya sətri silin.',
    )
    // No advice of its own: only where the sale stayed.
    expect(part('.problem-next')).toBe(az['form.keptAsDraft'])
    fireEvent.click(within(screen.getByRole('alertdialog')).getByRole('button', { name: az['dialog.ok'] }))
    expect(screen.queryByRole('alertdialog')).toBeNull()
  })

  it('offers no Yarat or Kopyala where no form takes them', async () => {
    stubApi([[postedInvoice]])
    renderPage('az')
    await screen.findByText('INV/2026/000001')

    for (const key of ['journal.action.create', 'journal.action.copy'] as const) {
      expect(screen.queryByRole('button', { name: az[key] })).toBeNull()
    }
  })

  it('asks the server for the period, the whole of it in one page', async () => {
    const inRange = [postedInvoice, postedCreditNote]
    // One answer for the list as opened, one for "from" alone, one for the whole range.
    const api = stubApi([[draft, ...inRange], inRange, inRange])
    renderPage('az')
    await waitFor(() => expect(rows()).toHaveLength(4))

    fireEvent.click(screen.getByRole('button', { name: /^Dövr:/ }))
    const dialog = screen.getByRole('dialog', { name: az['journal.period.dialog'] })
    fireEvent.change(within(dialog).getByLabelText(az['journal.period.from']), { target: { value: '2026-12-01' } })
    fireEvent.change(within(dialog).getByLabelText(az['journal.period.to']), { target: { value: '2026-12-31' } })

    await waitFor(() => expect(rows()).toHaveLength(3))
    expect(screen.getByRole('button', { name: 'Dövr: 01.12.2026 – 31.12.2026' })).toBeTruthy()
    expect(screen.getByText('2 sənəd')).toBeTruthy()
    const last = api.lists().at(-1)!.url.searchParams
    expect(last.get('from')).toBe('2026-12-01')
    expect(last.get('to')).toBe('2026-12-31')
    expect(last.get('kind')).toBe('invoice')
  })

  it('searches and filters on the server, says when nothing matches, and clears it all', async () => {
    const both = [postedInvoice, draft]
    const api = stubApi([both, [postedInvoice], [], both, [draft], [draft]])
    renderPage('az')
    await screen.findByText('INV/2026/000001')

    const filters = () => within(screen.getByRole('group', { name: az['journal.filter.dialog'] }))
    const search = () => filters().getByLabelText(az['journal.filter.text']) as HTMLInputElement
    fireEvent.change(search(), { target: { value: ' 000001 ' } })
    await waitFor(() => expect(rows()).toHaveLength(2))
    expect(api.lists().at(-1)!.url.searchParams.get('q')).toBe('000001')

    fireEvent.change(search(), { target: { value: 'yoxdur-belə-söz' } })
    expect(await screen.findByText(az['journal.empty.filtered'])).toBeTruthy()

    fireEvent.click(filters().getByRole('button', { name: az['journal.filter.clear'] }))
    await waitFor(() => expect(rows()).toHaveLength(3))
    expect(api.lists().at(-1)!.url.searchParams.has('q')).toBe(false)
    expect(search().value).toBe('')

    fireEvent.change(filters().getByLabelText(az['journal.filter.status']), { target: { value: 'draft' } })
    await waitFor(() => expect(api.lists().at(-1)!.url.searchParams.get('status')).toBe('draft'))
    fireEvent.change(filters().getByLabelText(az['journal.column.warehouse']), { target: { value: 'w-0001' } })
    await waitFor(() => expect(api.lists().at(-1)!.url.searchParams.get('warehouseId')).toBe('w-0001'))
  })

  it('filters by the chosen customer and forgets it once the text is changed', async () => {
    const api = stubApi([[draft]])
    const list = api.fetch.getMockImplementation()!
    api.fetch.mockImplementation(async (input, init) => {
      if (String(input).endsWith('/company/calendar')) return new Response(JSON.stringify({ timeZone: 'Asia/Baku', today: new Date().toISOString().slice(0, 10) }))
      const url = new URL(String(input), 'http://localhost')
      if (url.pathname === '/api/metadata/entities/customer') {
        return json(200, { name: 'customer', label: { en: 'Customer' }, fields: [{ name: 'name', type: 'string', label: { en: 'Name' } }] })
      }
      if (url.pathname === '/api/metadata/records/customer') {
        return json(200, { items: [{ id: 'k-1', version: 1, data: { name: 'Bakı MMC' } }], nextCursor: null })
      }
      return list(input, init)
    })
    renderPage('az')
    await screen.findByText('50,00 ₼', { exact: false }).catch(() => null)

    const customer = screen.getByRole('combobox', { name: az['journal.filter.customer'] })
    fireEvent.change(customer, { target: { value: 'Bak' } })
    fireEvent.click(await screen.findByRole('option', { name: /Bakı MMC/ }))
    await waitFor(() => expect(api.lists().at(-1)!.url.searchParams.get('customerId')).toBe('k-1'))

    fireEvent.change(customer, { target: { value: 'x' } })
    await waitFor(() => expect(api.lists().at(-1)!.url.searchParams.has('customerId')).toBe(false))
  })

  const fiftyDrafts = () =>
    Array.from({ length: 50 }, (_, index) => ({ ...draft, id: `d-${String(index + 1).padStart(4, '0')}` }))
  const pager = (key: 'records.pager.next' | 'records.pager.previous') =>
    screen.getByRole('button', { name: az[key] }) as HTMLButtonElement

  it('turns to the next page after the last row, and back', async () => {
    const full = fiftyDrafts()
    const api = stubApi([full, [postedInvoice, postedCreditNote], full])
    renderPage('az')
    await screen.findByRole('button', { name: az['records.pager.next'] })
    expect(pager('records.pager.previous').disabled).toBe(true)
    expect(screen.getByText('1–50')).toBeTruthy()

    fireEvent.click(pager('records.pager.next'))

    await screen.findByText('CN/2026/000001')
    const listCalls = api.lists().map(({ url }) => url)
    expect(listCalls).toHaveLength(2)
    expect(listCalls[0].searchParams.has('cursor')).toBe(false)
    expect(listCalls[1].searchParams.get('cursor')).toBe('d-0050')
    expect(rows()).toHaveLength(3)
    expect(screen.getByText('51–52')).toBeTruthy()
    expect(screen.getByText('52 sənəd')).toBeTruthy()
    expect(pager('records.pager.next').disabled).toBe(true)

    fireEvent.click(pager('records.pager.previous'))

    await waitFor(() => expect(rows()).toHaveLength(51))
    expect(api.lists().at(-1)!.url.searchParams.has('cursor')).toBe(false)
  })

  it('starts at the first page again, and not loading, when the filter changes while the next page is on its way', async () => {
    let release: (response: Response) => void = () => undefined
    const next = new Promise<Response>((resolve) => (release = resolve))
    const api = stubApi([fiftyDrafts(), next as unknown as Response, [postedInvoice]])
    renderPage('az')
    fireEvent.click(await screen.findByRole('button', { name: az['records.pager.next'] }))

    fireEvent.change(screen.getByLabelText(az['journal.filter.status']), { target: { value: 'posted' } })
    await screen.findByText('INV/2026/000001')
    release(json(200, []))

    await waitFor(() => expect(screen.queryByText(az['sales.list.loading'])).toBeNull())
    expect(api.lists().at(-1)!.url.searchParams.has('cursor')).toBe(false)
    expect(screen.getByText('INV/2026/000001')).toBeTruthy()
  })

  it('counts "n+" while pages come back full, and shows no pager for a short list', async () => {
    stubApi([fiftyDrafts()])
    renderPage('az')
    expect(await screen.findByText('50+ sənəd')).toBeTruthy()
    cleanup()

    stubApi([[postedInvoice]])
    renderPage('az')
    await screen.findByText('INV/2026/000001')
    expect(screen.queryByRole('button', { name: az['records.pager.next'] })).toBeNull()
  })

  it('says it is loading while the first page is on its way', async () => {
    stubApi([[postedInvoice]])
    renderPage('az')

    expect(screen.getByText(az['sales.list.loading'])).toBeTruthy()
    expect(document.querySelector('[aria-busy="true"]')).not.toBeNull()
    await screen.findByText('INV/2026/000001')
    expect(document.querySelector('[aria-busy="true"]')).toBeNull()
  })

  it('says when the list could not be loaded and tries again', async () => {
    const api = stubApi([json(500, { title: 'Something broke.', code: 'journal.broke' }), [postedInvoice]])
    renderPage('az')

    const alert = await screen.findByRole('alert')
    expect(alert.textContent).toContain('Something broke.')
    fireEvent.click(within(alert).getByRole('button', { name: az['journal.retry'] }))

    await screen.findByText('INV/2026/000001')
    expect(api.lists()).toHaveLength(2)
  })

  it('says when there are no documents yet', async () => {
    stubApi([[]])
    renderPage('az')

    expect(await screen.findByText(az['journal.empty.title'])).toBeTruthy()
    expect(screen.getByText(az['journal.empty.hint'])).toBeTruthy()
  })

  it('opens a document from the number, a double click or Enter, and a click only selects', async () => {
    stubApi([[postedInvoice]])
    const open = vi.fn()
    render(
      <IntlProvider locale="az" messages={az} defaultLocale="en">
        <DocumentJournal kind="invoice" onOpen={open} />
      </IntlProvider>,
    )
    const row = (await screen.findByText('INV/2026/000001')).closest('tr')!

    fireEvent.click(row)
    expect(open).not.toHaveBeenCalled()
    expect(row.getAttribute('aria-current')).toBe('true')
    fireEvent.doubleClick(row)
    fireEvent.keyDown(row, { key: 'Enter' })
    fireEvent.click(screen.getByRole('button', { name: 'INV/2026/000001' }))

    expect(open).toHaveBeenCalledTimes(3)
    expect(open).toHaveBeenCalledWith(postedInvoice)
  })

  it('renders the English catalog under en', async () => {
    stubApi([[postedInvoice, draft]])
    renderPage('en')

    expect(await screen.findByRole('heading', { name: en['journal.title.invoice'] })).toBeTruthy()
    // The heading stands before the rows are read.
    await screen.findByText('Documents: 2')
    expect(body().getByText(en['sales.status.posted'])).toBeTruthy()
    expect(body().getByText(en['sales.status.draft'])).toBeTruthy()
    expect(screen.getByText('2026-12-01')).toBeTruthy()
    expect(screen.getByText('Documents: 2')).toBeTruthy()
  })

  it('names the document in the post confirmation, holds the page behind it, and drops it on Escape', async () => {
    const second: InvoiceSummary = { ...draft, id: 'd-0002', issueDate: '2026-12-06', buyerName: 'İkinci MMC', gross: '70.00' }
    const { calls } = stubApi([[draft, second]])
    renderPage()
    await screen.findByText('İkinci MMC')
    fireEvent.click(rows()[2])
    fireEvent.click(action('journal.action.post'))
    expect(screen.getByRole('alertdialog').textContent).toContain('İkinci MMC')
    // Another row cannot be chosen under the question.
    expect(screen.queryByRole('row')).toBeNull()

    await waitFor(() => expect(screen.getByRole('alertdialog').contains(document.activeElement)).toBe(true))
    fireEvent.keyDown(document.activeElement!, { key: 'Escape' })

    await waitFor(() => expect(screen.queryByRole('alertdialog')).toBeNull())
    expect(calls.some(({ url }) => url.pathname.endsWith('/post'))).toBe(false)
  })

  it('does not act on a selected row that a filter has hidden', async () => {
    stubApi([[draft, postedInvoice], [postedInvoice]])
    renderPage()
    await screen.findByText(postedInvoice.number!)
    fireEvent.click(rows()[1])
    expect(action('journal.action.post').getAttribute('aria-disabled')).toBeNull()

    fireEvent.change(screen.getByRole('searchbox'), { target: { value: postedInvoice.number } })
    await waitFor(() => expect(rows()).toHaveLength(2))

    expect(action('journal.action.post').getAttribute('aria-disabled')).toBe('true')
  })

  it('names a draft customer from the list itself, in the row and the post confirmation', async () => {
    const api = stubApi([[{ ...draft, customerName: 'Qaralama Alıcı' }]])
    renderPage()
    expect(await screen.findByRole('cell', { name: 'Qaralama Alıcı' })).toBeTruthy()

    fireEvent.click(rows()[1])
    fireEvent.click(action('journal.action.post'))

    expect(screen.getAllByText('Qaralama Alıcı')).toHaveLength(2)
    expect(api.calls.some(({ url }) => url.pathname.startsWith('/api/metadata/records'))).toBe(false)
  })
})

describe('the journal pattern (ERPCO-301)', () => {
  afterEach(() => {
    cleanup()
    vi.unstubAllGlobals()
  })
  const totals = () => Array.from(document.querySelectorAll('tfoot .journal-total'), (line) => line.textContent!.replace(/\s/g, ' '))
  const loaded = (count: number) => waitFor(() => expect(document.querySelectorAll('tbody tr')).toHaveLength(count))

  it('adds the page totals exactly, one line for each currency', async () => {
    stubApi([
      [
        { ...postedInvoice, gross: '0.10' },
        { ...postedInvoice, id: 'i-4', gross: '0.20' },
        // A draft is not a sale yet: it is in no total (ERPCO-801).
        { ...draft, gross: '5.00' },
        { ...postedInvoice, id: 'i-2', gross: '9007199254740993.01', currency: 'EUR' },
        { ...postedInvoice, id: 'i-3', gross: '0.02', currency: 'EUR' },
      ],
    ])
    renderPage()
    await loaded(5)

    expect(within(document.querySelector('tfoot')!).getByRole('rowheader').textContent).toBe('Səhifə üzrə cəmi')
    // 0.10 + 0.20 is 0.30, not 0.30000000000000004; the euros are past what a float holds.
    const money = (amount: string, currency: string) => formatMoney(amount, currency, PRESETS.az).replace(/\s/g, ' ')
    expect(totals()).toEqual([money('0.30', 'AZN'), money('9007199254740993.03', 'EUR')])
  })

  it('tells each state by an icon and a word, and explains them under the table', async () => {
    stubApi([[postedInvoice, draft, { ...draft, id: 'd-2', markedForDeletion: true }]])
    renderPage()
    await loaded(3)

    expect(states()).toEqual(['posted', 'draft', 'marked'])
    const marks = Array.from(document.querySelectorAll('tbody .state'))
    expect(marks.map((mark) => mark.textContent)).toEqual([az['sales.status.posted'], az['sales.status.draft'], az['journal.state.marked']])
    expect(marks.every((mark) => mark.querySelector('svg[aria-hidden="true"]'))).toBe(true)
    expect(document.querySelector('.journal-legend')!.textContent).toContain(az['journal.legend.marked'])
  })

  it('runs Ins, F9 and Del from the keyboard, Del only after the question', async () => {
    const onCreate = vi.fn()
    const onCopy = vi.fn()
    const api = stubApi([[draft, postedInvoice]])
    render(
      <IntlProvider locale="az" messages={az} defaultLocale="en">
        <DocumentJournal kind="invoice" onCreate={onCreate} onCopy={onCopy} />
      </IntlProvider>,
    )
    await loaded(2)
    const [first] = Array.from(document.querySelectorAll<HTMLElement>('tbody tr'))

    fireEvent.keyDown(window, { key: 'F9' })
    expect(onCopy).not.toHaveBeenCalled()

    act(() => first.focus())
    expect(first.getAttribute('aria-current')).toBe('true')
    fireEvent.keyDown(first, { key: 'Insert' })
    fireEvent.keyDown(first, { key: 'F9' })
    expect(onCreate).toHaveBeenCalledTimes(1)
    expect(onCopy).toHaveBeenCalledWith(draft)

    fireEvent.keyDown(first, { key: 'Delete' })
    expect(screen.getByRole('alertdialog').textContent).toContain(az['journal.mark.title'])
    expect(api.calls.some(({ url }) => url.pathname.endsWith('/mark-for-deletion'))).toBe(false)
    // While the question is up, no other key acts behind it.
    fireEvent.keyDown(window, { key: 'Insert' })
    expect(onCreate).toHaveBeenCalledTimes(1)
  })

  it('leaves the keys to a field that is being typed in', async () => {
    const onCreate = vi.fn()
    stubApi([[draft]])
    render(
      <IntlProvider locale="az" messages={az} defaultLocale="en">
        <DocumentJournal kind="invoice" onCreate={onCreate} />
      </IntlProvider>,
    )
    await loaded(1)

    fireEvent.keyDown(screen.getByRole('searchbox'), { key: 'Insert' })
    fireEvent.keyDown(window, { key: 'Insert', ctrlKey: true })

    expect(onCreate).not.toHaveBeenCalled()
  })

  it('moves along the rows with the arrows, selecting as it goes', async () => {
    stubApi([[draft, postedInvoice]])
    renderPage()
    await loaded(2)
    const [first, second] = Array.from(document.querySelectorAll<HTMLElement>('tbody tr'))

    act(() => first.focus())
    act(() => {
      fireEvent.keyDown(first, { key: 'ArrowDown' })
    })
    expect(document.activeElement).toBe(second)
    expect(second.getAttribute('aria-current')).toBe('true')
    expect(enabled(action('journal.action.print'))).toBe(true)

    act(() => {
      fireEvent.keyDown(second, { key: 'ArrowUp' })
    })
    expect(document.activeElement).toBe(first)
  })
})

describe('the post question (GH #968)', () => {
  afterEach(() => {
    cleanup()
    vi.unstubAllGlobals()
  })

  async function ask(options: Parameters<typeof stubApi>[1] = {}) {
    const api = stubApi([[{ ...draft, warehouseId: 'w-0001' }]], options)
    renderPage('az')
    await waitFor(() => expect(rows()).toHaveLength(2))
    fireEvent.click(rows()[1])
    fireEvent.click(action('journal.action.post'))
    const dialog = screen.getByRole('alertdialog')
    const button = (key: keyof typeof az) => within(dialog).getByRole('button', { name: new RegExp(`^${az[key]}`) }) as HTMLButtonElement
    const said = () => dialog.textContent!.replaceAll('\u00a0', ' ')
    return { api, dialog, button, said }
  }

  it('reads the invoice when it opens: Yes waits for the lines, and Xeyr keeps the focus when they arrive', async () => {
    let answer!: (response: Response) => void
    const { api, button, said } = await ask({ detailAnswer: () => new Promise((resolve) => (answer = resolve)) })
    await screen.findByText('Sətirlər yüklənir…')
    expect(button('journal.confirm.yes').disabled).toBe(true)
    await waitFor(() => expect(document.activeElement).toBe(button('journal.confirm.no')))
    // What the list row already knows is there from the start.
    await waitFor(() => expect(said()).toContain('AnbarƏsas anbar'))
    expect(said()).toContain('Yekun məbləğ50,00 ₼')

    await act(async () => answer(json(200, detail())))

    await waitFor(() => expect(button('journal.confirm.yes').disabled).toBe(false))
    expect(document.activeElement).toBe(button('journal.confirm.no'))
    expect(screen.queryByText('Sətirlər yüklənir…')).toBeNull()
    expect(api.calls.filter(({ url }) => url.pathname === '/api/sales/invoices/d-0001')).toHaveLength(1)
    const list = screen.getByRole('group', { name: 'Sənədin sətirləri' })
    expect(within(list).getByText('Antifriz G12')).toBeTruthy()
    expect(list.textContent!.replaceAll('\u00a0', ' ')).toContain('30,00 ₼')
    expect(said()).toContain('Sətir sayı2')
    expect(said()).toContain('Cəmi miqdar4 Ədəd · 1,5 Litr')
    expect(said()).toContain('Yekun məbləğ50,00 ₼')
  })

  it('says when the lines could not be read, keeps Yes off, and reads them again', async () => {
    let attempts = 0
    const { api, button, said } = await ask({
      detailAnswer: async () => (++attempts === 1 ? json(500, { title: 'boom' }) : json(200, detail())),
    })
    await screen.findByText('Sətirlər yüklənmədi.')
    expect(button('journal.confirm.yes').disabled).toBe(true)
    expect(said()).toContain('Yekun məbləğ50,00 ₼')

    fireEvent.click(button('journal.retry'))

    expect(document.activeElement).toBe(button('journal.confirm.no'))
    await screen.findByRole('group', { name: 'Sənədin sətirləri' })
    expect(button('journal.confirm.yes').disabled).toBe(false)
    expect(api.calls.some(({ url }) => url.pathname.endsWith('/post'))).toBe(false)
  })

  it('reads again when the question is opened again', async () => {
    const { api, button } = await ask()
    await screen.findByRole('group', { name: 'Sənədin sətirləri' })
    fireEvent.click(button('journal.confirm.no'))
    fireEvent.click(action('journal.action.post'))
    expect(screen.getByText('Sətirlər yüklənir…')).toBeTruthy()
    await screen.findByRole('group', { name: 'Sənədin sətirləri' })
    expect(api.calls.filter(({ url }) => url.pathname === '/api/sales/invoices/d-0001')).toHaveLength(2)
  })
})

describe('mark for deletion', () => {
  afterEach(() => {
    cleanup()
    vi.unstubAllGlobals()
  })
  const marked = { ...draft, markedForDeletion: true }
  const sent = (calls: Calls, suffix: string) => calls.filter(({ url }) => url.pathname.endsWith(suffix))

  const loaded = () => waitFor(() => expect(states()).toEqual(['draft']))
  const confirmMark = () =>
    fireEvent.click(within(screen.getByRole('alertdialog')).getByRole('button', { name: az['journal.confirm.yes'] }))

  it('marks the selected draft after the question and shows it marked', async () => {
    const api = stubApi([[draft], [marked]])
    renderPage()
    await loaded()
    fireEvent.click(document.querySelector('tbody tr')!)
    fireEvent.click(action('journal.action.markDeleted'))
    expect(sent(api.calls, '/mark-for-deletion')).toHaveLength(0)
    confirmMark()

    await waitFor(() => expect(states()).toEqual(['marked']))
    expect(sent(api.calls, '/d-0001/mark-for-deletion')[0].init?.method).toBe('POST')
    expect(body().getByText(az['journal.state.marked'])).toBeTruthy()
  })

  it('takes the mark off again without a question, and does not post a marked draft', async () => {
    const api = stubApi([[marked], [draft]])
    renderPage()
    await waitFor(() => expect(states()).toEqual(['marked']))
    fireEvent.click(document.querySelector('tbody tr')!)
    expect(enabled(action('journal.action.post'))).toBe(false)
    expect(screen.getByText('Silinməyə işarəli sənəd təsdiqlənmir.')).toBeTruthy()
    fireEvent.click(screen.getByRole('button', { name: 'İşarəni götür' }))
    await loaded()
    expect(sent(api.calls, '/d-0001/unmark-for-deletion')).toHaveLength(1)
  })

  it('says why the mark cannot be taken off an invoice of an order when its price is now under the limit', async () => {
    stubApi([[marked]], {
      markAnswer: async () =>
        json(409, { title: 'Refused.', code: 'sales.price_below_minimum', productName: 'Yağ filtri', lowestPrice: '12.5' }),
    })
    renderPage()
    await waitFor(() => expect(states()).toEqual(['marked']))
    fireEvent.click(document.querySelector('tbody tr')!)
    fireEvent.click(screen.getByRole('button', { name: 'İşarəni götür' }))

    expect(
      await screen.findByText(
        /«Yağ filtri» üçün ən aşağı qiymətiniz: 12,50?\. Sifarişdə qaimədəki qiymət və endirimlə bu miqdar artıq qalmayıb\./,
      ),
    ).toBeTruthy()
  })

  it('names every line under the limit when the mark cannot be taken off', async () => {
    stubApi([[marked]], {
      markAnswer: async () =>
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
    renderPage()
    await waitFor(() => expect(states()).toEqual(['marked']))
    fireEvent.click(document.querySelector('tbody tr')!)
    fireEvent.click(screen.getByRole('button', { name: 'İşarəni götür' }))

    const said = await screen.findByText(/Sətir 1: «Yağ filtri».*12,50\. Sətir 2: «Çay»/)
    expect(said.textContent).toContain(az['refusalFacts.sales.price_below_minimum.unmark.several'])
  })

  it('says why a mark was refused', async () => {
    stubApi([[draft]], { markAnswer: async () => json(409, { title: 'The document is posted.' }) })
    renderPage()
    await loaded()
    fireEvent.click(document.querySelector('tbody tr')!)
    fireEvent.click(action('journal.action.markDeleted'))
    confirmMark()
    await screen.findByText(/The document is posted\./)
  })

  it('can list the marked documents alone', async () => {
    const api = stubApi([[draft], [marked]])
    renderPage()
    await loaded()
    fireEvent.change(screen.getByLabelText(az['journal.filter.status']), { target: { value: 'marked' } })
    await waitFor(() => expect(api.lists().at(-1)!.url.searchParams.get('status')).toBe('marked'))
  })
})

describe('the payment column of the sales list (decision 183)', () => {
  afterEach(() => {
    cleanup()
    signedIn.permissions = WRITER
    vi.unstubAllGlobals()
    localStorage.clear()
  })

  const balance = (invoiceId: string, outstanding: string, paid: string) => ({
    invoiceId,
    gross: '23.60',
    credited: '0.00',
    paid,
    outstanding,
    currency: 'AZN',
  })

  function withBalances(answer: () => Response) {
    const posted = ['i-1', 'i-2', 'i-3'].map((id, index) => ({ ...postedInvoice, id, number: `FV/${index + 1}` }))
    const api = stubApi([[...posted, draft]])
    const others = api.fetch.getMockImplementation()!
    const asked: string[] = []
    api.fetch.mockImplementation(async (input, init) => {
      const url = new URL(String(input), 'http://localhost')
      if (url.pathname !== '/api/payments/receivables') return others(input, init)
      asked.push(url.search)
      return answer()
    })
    return asked
  }

  const cellOf = (number: string) =>
    screen
      .getByRole('button', { name: number })
      .closest('tr')!
      .querySelector(`td[data-label="${az['journal.column.payment']}"]`)!
      .textContent!.replace(/\u00a0/g, ' ')

  it('marks each posted row from one read of the page, and says nothing about a draft', async () => {
    signedIn.permissions = [...WRITER, 'payments.read']
    const asked = withBalances(() =>
      json(200, [balance('i-1', '23.60', '0.00'), balance('i-2', '13.60', '10.00'), balance('i-3', '0.00', '23.60')]),
    )
    renderPage()

    await screen.findByText(az['payment.state.paid'])
    expect(cellOf('FV/1')).toBe(az['payment.state.unpaid'])
    expect(cellOf('FV/2')).toBe('Qalıq 13,60 ₼')
    expect(cellOf('FV/3')).toBe(az['payment.state.paid'])
    expect(document.querySelectorAll(`td[data-label="${az['journal.column.payment']}"]`)[3].textContent).toBe(az['sales.missing'])
    expect(asked).toEqual(['?invoiceId=i-1&invoiceId=i-2&invoiceId=i-3'])
  })

  it('says the marks could not be read, and marks no row', async () => {
    signedIn.permissions = [...WRITER, 'payments.read']
    withBalances(() => json(500, { title: 'Broken.' }))
    renderPage()

    await screen.findByText(az['payment.state.unreadable'])
    expect(cellOf('FV/1')).toBe(az['sales.missing'])
  })

  it('has no column and asks nothing without the right to read money', async () => {
    const asked = withBalances(() => json(200, []))
    renderPage()
    await screen.findByRole('button', { name: 'FV/1' })

    expect(screen.queryByRole('columnheader', { name: az['journal.column.payment'] })).toBeNull()
    expect(asked).toEqual([])
  })
})
