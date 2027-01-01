import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react'
import axe from 'axe-core'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import App from '../App'
import { LocaleProvider } from '../i18n/LocaleProvider'
import { PRESETS } from '../i18n/presets'
import en from '../locales/en.json'
import { hasUnsavedChanges, resetUnsavedChanges } from '../unsaved'

// This file renders the whole shell, which takes 0.3 to 1.7 s a test alone and several times that on a machine busy with other work;
// the default 5 s limit then cut off tests that were only slow, not stuck. Only the files that do this say so.
vi.setConfig({ testTimeout: 15_000 })

/*
 * Settings, tabs Company, Formats, Tax and Warehouse settings, through the real shell. The server is a fake that holds
 * what was saved and applies the VAT rules of `VatRateSettingsService`, so a wrong order of saves fails here as it would there.
 */

const session = vi.hoisted(() => ({ tenantId: 't-a', permissions: ['*'] }))

vi.mock('../auth/AuthProvider', () => ({
  AuthProvider: ({ children }: { children: React.ReactNode }) => <>{children}</>,
  useAuth: () => ({ user: { userId: 'u-1', email: 'admin@demo.example.com', tenantId: session.tenantId, permissions: session.permissions } }),
}))
vi.mock('../auth/TenantSwitcher', () => ({ TenantSwitcher: () => null }))
vi.mock('../pages/DashboardPage', () => ({ DashboardPage: () => <p>page:dashboard</p> }))
vi.mock('../pages/StudioPage', () => ({ StudioPage: () => <p>page:studio</p> }))

const NBSP = ' '

type Rate = {
  code: string
  percent: number
  category: string
  label: string | null
  validFrom: string
  validTo: string | null
  isEnabled: boolean
  isDefault: boolean
}

type Company = Record<string, string | boolean | number | null>

const rate = (code: string, percent: number, over: Partial<Rate> = {}): Rate => ({
  code,
  percent,
  category: 'Taxable',
  label: code,
  validFrom: '2026-01-01',
  validTo: null,
  isEnabled: true,
  isDefault: false,
  ...over,
})

type Server = {
  companies: Record<string, Company>
  formats: Record<string, unknown>
  rates: Rate[]
  inventory: { allowNegativeStock: boolean; requireTransferReceipt: boolean; useCharacteristics: boolean }
  /** How many transfers the on-the-way list answers. */
  onTheWay: number
  /** The session lifetime in hours of each company, and the bounds the server answers (not the ones the real server holds). */
  lifetimes: Record<string, number>
  lifetimeBounds: { minHours: number; maxHours: number }
  closedUntil: string | null
  /** The code a logo is refused with. */
  logoRefusal?: string
  /** The ledger postings that failed and are not resolved. */
  postingFailures: unknown[]
  /** What is still open when the books are closed: how many of each (ERPCO-1049). */
  stillOpen: { differences: number; salesDrafts: number; stockDrafts: number; counts: number; unposted: number }
  /** Check 1's figures are held back from this member: it comes without an answer. */
  withheld: boolean
  /** Reads answered 500, as their path. */
  broken: Set<string>
  /** Requests answered 403, as `METHOD path`. */
  denied: Set<string>
  calls: { method: string; path: string; body: unknown }[]
}

let server: Server

const company = (name: string): Company => ({
  name,
  taxId: '1234567891',
  addressLine1: 'Nizami 1',
  addressLine2: null,
  city: 'Baku',
  postalCode: 'AZ1000',
  email: 'office@example.com',
  phone: null,
  hasLogo: false,
  iban: null,
  secondTaxId: null,
  legalForm: null,
  issueEQaime: true,
  baseCurrency: 'AZN',
})

const json = (body: unknown, status = 200) =>
  new Response(JSON.stringify(body), { status, headers: { 'Content-Type': 'application/json' } })
const noContent = () => new Response(null, { status: 204 })
const problem = (status: number, title: string, code?: string) => json({ title, code }, status)

/** The open receipts, and one saved after the closing day, which is not counted (ERPCO-1048). */
function stockDrafts(kind: string | null): Response {
  if (server.broken.has('/api/inventory/documents/drafts')) return problem(500, 'Something failed.')
  const days = kind === 'receipt' ? [...Array<string>(server.stillOpen.stockDrafts).fill('2026-11-30'), '2026-12-05'] : []
  return json({ items: days.map((savedOn, n) => ({ id: `sd-${n}`, kind, savedOn, deletionMarked: false })), nextCursor: null })
}

function answer(method: string, path: string, body: unknown): Response {
  if (server.denied.has(`${method} ${path}`)) return problem(403, 'Forbidden')
  if (server.broken.has(path)) return problem(500, 'Something failed.')
  const tenant = session.tenantId

  const checks = (numbers: number[], differing: number) =>
    numbers.map((number, index) => ({
      number,
      key: `check-${number}`,
      documents: '10.00',
      journal: '10.00',
      difference: '0.00',
      matches: index >= differing,
    }))
  if (path === '/api/reporting/month-end') {
    const answered = checks([1, 2, 3, 4], server.stillOpen.differences)
    return json({ currency: 'AZN', checks: answered.map((check) => (server.withheld && check.number === 1 ? { ...check, matches: null } : check)) })
  }
  if (path === '/api/payments/month-end') {
    return json({ currency: 'AZN', checks: checks([5, 6, 7], 0), tillsBelowZero: [], counts: { total: 0, differing: [] } })
  }
  if (path === '/api/sales/invoices/drafts/count') return json({ count: server.stillOpen.salesDrafts })
  if (path === '/api/ledger/unposted') return json({ total: server.stillOpen.unposted, documents: [] })
  if (path === '/api/inventory/counts') {
    return json(
      Array.from({ length: server.stillOpen.counts }, (_, n) => ({
        id: `cn-${n}`,
        number: null,
        status: 'draft',
        warehouseId: 'w-1',
        createdAt: '2026-11-30T10:00:00Z',
        documentDate: null,
        lineCount: 1,
        employeeName: null,
      })),
    )
  }

  if (path === '/api/identity/company') {
    if (method === 'GET') return json(server.companies[tenant])
    const next = body as Company
    if (!next.name || next.name === 'Taken') return problem(400, next.name ? 'The company name is already taken.' : 'The company name is required.')
    if (next.email === 'office@') return problem(400, 'The email address is not valid.', 'identity.company_invalid')
    if (String(next.name).includes('\t')) return problem(400, 'The company name has a control character.', 'identity.company_invalid')
    // The profile request holds its eight fields only: the logo and the legal details stay as they are.
    server.companies[tenant] = { ...server.companies[tenant], ...next }
    return noContent()
  }
  if (path === '/api/identity/company/legal') {
    const next = body as Company
    // The server drops the spaces of a printed IBAN and upper-cases it.
    const iban = typeof next.iban === 'string' ? next.iban.replace(/\s/g, '').toUpperCase() : null
    if (iban === 'AZ00') return problem(400, 'The IBAN is not valid.', 'identity.company_invalid')
    server.companies[tenant] = { ...server.companies[tenant], ...next, iban }
    return noContent()
  }
  if (path === '/api/identity/company/logo') {
    if (server.logoRefusal) return problem(400, 'Refused by the server.', server.logoRefusal)
    server.companies[tenant] = { ...server.companies[tenant], hasLogo: true }
    return noContent()
  }
  if (path === '/api/identity/company/display-format') {
    if (method === 'GET') return json({ format: server.formats[tenant] ?? null })
    server.formats[tenant] = (body as { format: unknown }).format
    return noContent()
  }
  if (path === '/api/identity/company/session-lifetime') {
    const { minHours, maxHours } = server.lifetimeBounds
    if (method === 'GET') return json({ hours: server.lifetimes[tenant], minHours, maxHours })
    const hours = (body as { hours: number | null }).hours
    if (!Number.isInteger(hours) || hours! < minHours || hours! > maxHours) {
      return problem(400, `The session lifetime must be a whole number of hours from ${minHours} to ${maxHours}.`, 'identity.session_lifetime_invalid')
    }
    server.lifetimes[tenant] = hours!
    return noContent()
  }
  if (path === '/api/catalog/vat-rates') return json(server.rates)
  if (path.startsWith('/api/catalog/vat-rates/')) {
    const code = path.split('/').pop()
    const wanted = body as { isEnabled: boolean; isDefault: boolean }
    const target = server.rates.find((candidate) => candidate.code === code)!
    if (wanted.isDefault && !wanted.isEnabled) return problem(422, 'The default rate must be offered.')
    if (target.isDefault && !wanted.isEnabled) return problem(409, 'The default rate cannot be switched off.')
    if (!wanted.isEnabled && server.rates.filter((other) => other.isEnabled && other !== target).length === 0) {
      return problem(409, 'At least one rate must stay offered.', 'catalog.vat_last_rate')
    }
    if (wanted.isDefault) server.rates.forEach((other) => (other.isDefault = false))
    Object.assign(target, wanted)
    return json(target)
  }
  if (path === '/api/identity/company/calendar') {
    return json({ timeZone: 'Asia/Baku', today: '2026-12-23', closedUntil: server.closedUntil })
  }
  if (path === '/api/identity/company/payment-term') {
    server.companies[tenant] = { ...server.companies[tenant], paymentTermDays: (body as { days: number | null }).days }
    return noContent()
  }
  if (path === '/api/identity/company/closed-until') {
    server.closedUntil = (body as { closedUntil: string | null }).closedUntil
    return noContent()
  }
  if (path === '/api/ledger/posting-failures') return json(server.postingFailures)
  // The VAT status card above the rates (`vatStatus.test.tsx` covers it): nothing recorded.
  if (path === '/api/sales/vat-status') return json({ today: '2026-12-23', isVatPayer: true, since: null, nextChange: null })
  if (path === '/api/inventory/settings') {
    // As the server does: a field the body does not name stays as it is.
    if (method === 'PUT') server.inventory = { ...server.inventory, ...(body as Partial<Server['inventory']>) }
    return json(server.inventory)
  }
  if (path === '/api/inventory/documents') return json({ items: Array.from({ length: server.onTheWay }, () => ({})) })
  return json([])
}

function memoryStorage(): Storage {
  const items = new Map<string, string>()
  return {
    get length() {
      return items.size
    },
    clear: () => items.clear(),
    getItem: (key) => items.get(key) ?? null,
    key: (index) => [...items.keys()][index] ?? null,
    removeItem: (key) => void items.delete(key),
    setItem: (key, value) => void items.set(key, String(value)),
  }
}

const app = () => (
  <LocaleProvider initialLocale="en" initialMessages={en} storage={memoryStorage()}>
    <App />
  </LocaleProvider>
)

beforeEach(() => {
  resetUnsavedChanges()
  session.tenantId = 't-a'
  session.permissions = ['*']
  server = {
    companies: { 't-a': company('Demo MMC'), 't-b': company('Second MMC') },
    formats: {},
    rates: [rate('VAT18', 18, { isDefault: true }), rate('VAT0', 0), rate('EXEMPT', 0, { isEnabled: false })],
    inventory: { allowNegativeStock: false, requireTransferReceipt: false, useCharacteristics: true },
    onTheWay: 0,
    lifetimes: { 't-a': 24, 't-b': 48 },
    lifetimeBounds: { minHours: 2, maxHours: 100 },
    closedUntil: null,
    postingFailures: [],
    stillOpen: { differences: 0, salesDrafts: 0, stockDrafts: 0, counts: 0, unposted: 0 },
    withheld: false,
    broken: new Set(),
    denied: new Set(),
    calls: [],
  }
  vi.stubGlobal(
    'matchMedia',
    () => ({ matches: false, addEventListener: vi.fn(), removeEventListener: vi.fn(), addListener: vi.fn(), removeListener: vi.fn() }),
  )
  vi.stubGlobal(
    'fetch',
    vi.fn(async (input: string, init: RequestInit = {}) => {
      const method = init.method ?? 'GET'
      const path = input.split('?')[0]
      const body = typeof init.body === 'string' ? (JSON.parse(init.body) as unknown) : init.body
      if (method !== 'GET') server.calls.push({ method, path, body })
      if (path === '/api/inventory/documents/drafts') return stockDrafts(new URLSearchParams(input.split('?')[1]).get('kind'))
      return answer(method, path, body)
    }),
  )
})
afterEach(() => {
  cleanup()
  vi.unstubAllGlobals()
})

const click = (name: string) => fireEvent.click(screen.getByRole('button', { name }))
const openTab = (name: string) => fireEvent.click(screen.getByRole('tab', { name }))
const save = () => click('Save')
const input = (name: string) => screen.getByRole<HTMLInputElement>('textbox', { name })
const select = (name: string) => screen.getByRole<HTMLSelectElement>('combobox', { name })
const box = (name: string) => screen.getByRole<HTMLInputElement>('checkbox', { name })
const radio = (name: string) => screen.getByRole<HTMLInputElement>('radio', { name })
const change = (element: Element, value: string) => fireEvent.change(element, { target: { value } })
// A message can be on screen a moment before the effect that drops the unsaved flag has run; a click then still asks to leave.
const settled = () => waitFor(() => expect(hasUnsavedChanges()).toBe(false))
const saved = async () => {
  await screen.findByText('Saved.')
  await settled()
}
const preview = (name: string) => screen.getByText(name, { selector: 'dt' }).nextElementSibling!.textContent

/** Settings, through the sidebar, on the tab named. */
async function openSettings(tab: 'Company' | 'Legal details' | 'Formats' | 'Tax' | 'Warehouse settings' | 'Sessions') {
  const view = render(app())
  click('Settings')
  click(tab === 'Formats' ? 'Formats' : 'Company')
  if (tab === 'Legal details' || tab === 'Tax' || tab === 'Warehouse settings' || tab === 'Sessions') openTab(tab)
  return view
}

/** A reload of the page: everything mounts again and asks the server again. */
async function reload(tab: Parameters<typeof openSettings>[0]) {
  cleanup()
  resetUnsavedChanges()
  return openSettings(tab)
}

const loaded = {
  Company: () => screen.findByRole('textbox', { name: 'Name' }),
  'Legal details': () => screen.findByRole('textbox', { name: 'IBAN' }),
  Formats: () => screen.findByRole('radio', { name: 'One format for the company' }),
  Tax: () => screen.findByRole('checkbox', { name: 'VAT0: offered' }),
  'Warehouse settings': () => screen.findByRole('checkbox', { name: 'Allow stock to go below zero' }),
  Sessions: () => screen.findByRole('textbox', { name: 'Session lifetime (hours)' }),
}

describe('Company tab', () => {
  it('shows the base currency read-only, says when it is set and never sends it (GH #769)', async () => {
    server.companies['t-a'].baseCurrency = 'PLN'
    await openSettings('Company')
    await screen.findByDisplayValue('1234567891')

    const currency = input('Base currency')
    expect(currency.value).toBe('PLN')
    expect(currency.readOnly).toBe(true)
    const hint = document.getElementById(currency.getAttribute('aria-describedby') ?? '')
    expect(hint?.textContent).toBe('Set when the company is created; reports and the ledger use it.')

    fireEvent.change(input('Name'), { target: { value: 'Renamed' } })
    fireEvent.submit(input('Name').closest('form')!)
    await screen.findByText('Saved.')
    const sent = server.calls.find((call) => call.method === 'PUT' && call.path === '/api/identity/company')!
    expect(sent.body).not.toHaveProperty('baseCurrency')
  })

  const termBox = () => screen.findByLabelText<HTMLInputElement>('Payment term, days', { selector: 'input' })
  const saveTerm = () => screen.getByRole<HTMLButtonElement>('button', { name: 'Save payment term' })

  it('saves the payment term with its own button, and an empty box puts the 14 days back (GH #74)', async () => {
    server.companies['t-a'] = { ...server.companies['t-a'], paymentTermDays: 45 }
    await openSettings('Company')
    const days = await termBox()
    await waitFor(() => expect(days.value).toBe('45'))
    expect(saveTerm().disabled).toBe(true)

    expect(screen.queryByText('Saved.')).toBeNull()

    change(days, '0')
    fireEvent.click(saveTerm())
    expect(await screen.findByText('Saved.')).toBeTruthy()
    await waitFor(() => expect(saveTerm().disabled).toBe(true))
    await waitFor(() => expect(days.disabled).toBe(false))
    change(days, '')
    // The message is about what was stored, so it goes as soon as the box is changed.
    expect(screen.queryByText('Saved.')).toBeNull()
    fireEvent.click(saveTerm())
    await waitFor(() => expect(saveTerm().disabled).toBe(true))
    await waitFor(() => expect(days.disabled).toBe(false))
    expect(days.value).toBe('')
    expect(server.calls.map((call) => [call.path, call.body])).toEqual([
      ['/api/identity/company/payment-term', { days: 0 }],
      ['/api/identity/company/payment-term', { days: null }],
    ])
  })

  it.each(['366', '-1', '7.5', '30 days'])('keeps a payment term of %s in the box and says what to enter (GH #74)', async (typed) => {
    await openSettings('Company')
    const days = await termBox()
    change(days, typed)
    fireEvent.click(saveTerm())

    expect((await screen.findByRole('alert')).textContent).toContain(`“${typed}” is not accepted. Enter whole days from 0 to 365`)
    expect(days.value).toBe(typed)
    expect(server.calls).toEqual([])
  })

  const closingBox = () => screen.findByLabelText<HTMLInputElement>('Books closed until', { selector: 'input' })
  const unresolvedWarning = /Some ledger postings have failed/

  it('closes the books with its own button, up to yesterday, and reopens them (GH #786)', async () => {
    await openSettings('Company')
    const day = await closingBox()
    expect(day.max).toBe('2026-12-22')
    const button = screen.getByRole<HTMLButtonElement>('button', { name: 'Save closing date' })
    expect(button.disabled).toBe(true)

    change(day, '2026-11-30')
    expect(server.calls).toEqual([])
    fireEvent.click(button)
    await waitFor(() => expect(server.closedUntil).toBe('2026-11-30'))
    await waitFor(() => expect(button.disabled).toBe(true))
    expect(await screen.findByText('Saved.')).toBeTruthy()
    change(day, '2026-11-29')
    expect(screen.queryByText('Saved.')).toBeNull()
    change(day, '2026-11-30')

    // Reopen appears with the stored date, which is shown after the save is over.
    await screen.findByRole('button', { name: 'Reopen all days' })
    click('Reopen all days')
    expect(await screen.findByText(/Reopen all days\? Documents can then be dated/)).toBeTruthy()
    click('No')
    expect(server.closedUntil).toBe('2026-11-30')
    expect(screen.queryByText(/Reopen all days\? Documents/)).toBeNull()

    click('Reopen all days')
    await screen.findByText(/Reopen all days\? Documents can then be dated/)
    expect(server.closedUntil).toBe('2026-11-30')
    click('Yes')
    await waitFor(() => expect(server.closedUntil).toBeNull())
    await waitFor(() => expect(day.value).toBe(''))
    expect(screen.queryByRole('button', { name: 'Reopen all days' })).toBeNull()
    expect(server.calls.map((call) => call.body)).toEqual([{ closedUntil: '2026-11-30' }, { closedUntil: null }])
  })

  it('never reopens from an empty date box, which is what a half-typed date is (GH #786)', async () => {
    server.closedUntil = '2026-11-30'
    await openSettings('Company')
    const day = await closingBox()

    change(day, '')
    const button = screen.getByRole<HTMLButtonElement>('button', { name: 'Save closing date' })
    expect(button.disabled).toBe(true)
    fireEvent.click(button)
    expect(server.calls).toEqual([])
    expect(server.closedUntil).toBe('2026-11-30')
  })

  it('asks before the closing date moves back, which opens days again, and not when it moves forward', async () => {
    server.closedUntil = '2026-11-30'
    await openSettings('Company')
    const day = await closingBox()

    change(day, '2026-10-31')
    click('Save closing date')
    expect(await screen.findByText(/Move the closing date back to 2026-10-31\?/)).toBeTruthy()
    click('No')
    expect(server.calls).toEqual([])
    expect(day.value).toBe('2026-10-31')

    click('Save closing date')
    await screen.findByText(/Move the closing date back to/)
    click('Yes')
    await waitFor(() => expect(server.closedUntil).toBe('2026-10-31'))

    // The date box is held until the save is over.
    await waitFor(() => expect(day.disabled).toBe(false))
    change(day, '2026-12-01')
    click('Save closing date')
    await waitFor(() => expect(server.closedUntil).toBe('2026-12-01'))
    expect(screen.queryByText(/Move the closing date back to/)).toBeNull()
  })

  it('asks by the closing date that is stored now, not by the one read when the page opened', async () => {
    server.closedUntil = '2026-11-30'
    await openSettings('Company')
    const day = await closingBox()
    server.closedUntil = '2026-12-15' // somebody else saved a later date meanwhile
    change(day, '2026-12-05')
    click('Save closing date')

    expect(await screen.findByText(/Move the closing date back to 2026-12-05\?/)).toBeTruthy()
    click('No')
    expect(server.calls).toEqual([])
    expect(server.closedUntil).toBe('2026-12-15')
  })

  it('warns about an unresolved posting failure before closing, and not without one (GH #786)', async () => {
    await openSettings('Company')
    await closingBox()
    expect(screen.queryByText(unresolvedWarning)).toBeNull()

    server.postingFailures = [{ id: 'f-1' }]
    await reload('Company')
    expect(await screen.findByText(unresolvedWarning)).toBeTruthy()
  })

  it('asks for no posting failures without the right to read the ledger, and still saves the date (GH #786)', async () => {
    session.permissions = ['identity.company.manage']
    server.postingFailures = [{ id: 'f-1' }]
    await openSettings('Company')

    change(await closingBox(), '2026-11-30')
    click('Save closing date')
    // Nothing of what may be open can be read with this right alone, so the question says so (ERPCO-1049).
    expect(await screen.findByText('Not everything could be checked.')).toBeTruthy()
    click('Yes')

    await waitFor(() => expect(server.closedUntil).toBe('2026-11-30'))
    expect(screen.queryByText(unresolvedWarning)).toBeNull()
    expect(vi.mocked(fetch).mock.calls.map(([url]) => String(url)).join()).not.toContain('posting-failures')
  })

  const asked = () => vi.mocked(fetch).mock.calls.map(([url]) => String(url))
  /** The question's lines without their links. */
  const openLines = (question: HTMLElement) => Array.from(question.querySelectorAll('li > span:first-child'), (line) => line.textContent)

  /** Asks to close up to 30 November with something of every kind open. */
  async function askToClose(stillOpen: Partial<Server['stillOpen']> = {}) {
    server.stillOpen = { differences: 2, salesDrafts: 4, stockDrafts: 2, counts: 1, unposted: 1, ...stillOpen }
    await openSettings('Company')
    const day = await closingBox()
    change(day, '2026-11-30')
    click('Save closing date')
    return { day, question: await screen.findByRole('alertdialog') }
  }

  it('lists what is still open before closing and asks, the safe answer first (ERPCO-1049)', async () => {
    const { day, question } = await askToClose()

    expect(openLines(question)).toEqual([
      'November 2026: checks with a difference: 2',
      'Draft sales documents: 4',
      'Draft stock documents: 2',
      'Unfinished stock counts: 1',
      'Not in the journal: 1',
    ])
    expect(within(question).getByText(/Nothing can then be dated on 2026-11-30 or earlier\. Close anyway\?/)).toBeTruthy()
    expect(within(question).queryByText('Not everything could be checked.')).toBeNull()
    await waitFor(() => expect(document.activeElement?.textContent).toMatch(/^No/))
    expect(asked()).toContain('/api/reporting/month-end?month=2026-11')
    expect(asked()).toContain('/api/payments/month-end?month=2026-11')
    expect(asked()).toContain('/api/sales/invoices/drafts/count?to=2026-11-30')
    expect(asked()).toContain('/api/inventory/counts?status=draft&to=2026-11-30')

    click('No')
    expect(server.calls).toEqual([])
    expect(day.value).toBe('2026-11-30')

    await waitFor(() => expect(day.disabled).toBe(false))
    click('Save closing date')
    await screen.findByRole('alertdialog')
    click('Yes')
    await waitFor(() => expect(server.closedUntil).toBe('2026-11-30'))
    expect(await screen.findByText('Saved.')).toBeTruthy()
  })

  it.each([
    ['a difference', { differences: 1 }, 'November 2026: checks with a difference: 1'],
    ['a sales draft', { salesDrafts: 1 }, 'Draft sales documents: 1'],
    ['a stock draft', { stockDrafts: 1 }, 'Draft stock documents: 1'],
    ['an unfinished count', { counts: 1 }, 'Unfinished stock counts: 1'],
    ['an entry missing from the journal', { unposted: 1 }, 'Not in the journal: 1'],
  ])('asks when %s is all that is open (ERPCO-1049)', async (_, one, line) => {
    const { question } = await askToClose({ differences: 0, salesDrafts: 0, stockDrafts: 0, counts: 0, unposted: 0, ...one })

    expect(openLines(question)).toEqual([line])
    expect(server.calls).toEqual([])
  })

  it('asks, and does not save by itself, when a check cannot be read (ERPCO-1049)', async () => {
    server.broken.add('/api/sales/invoices/drafts/count')
    const { question } = await askToClose({ differences: 0, salesDrafts: 0, stockDrafts: 0, counts: 0, unposted: 0 })

    expect(within(question).getByText('Not everything could be checked.')).toBeTruthy()
    expect(within(question).getByRole('button', { name: 'Month end' })).toBeTruthy()
    expect(server.calls).toEqual([])
    click('Yes')
    await waitFor(() => expect(server.closedUntil).toBe('2026-11-30'))
  })

  it('asks when the figures of a check are held back, though nothing else is open (ERPCO-1049)', async () => {
    server.withheld = true
    const { question } = await askToClose({ differences: 0, salesDrafts: 0, stockDrafts: 0, counts: 0, unposted: 0 })

    expect(within(question).getByText('Not everything could be checked.')).toBeTruthy()
    expect(openLines(question)).toEqual([])
    expect(server.calls).toEqual([])
  })

  it('saves nothing when the page is left while the stored date is read (ERPCO-1049)', async () => {
    await openSettings('Company')
    change(await closingBox(), '2026-11-30')
    let release = () => {}
    const answered = vi.mocked(fetch).getMockImplementation()!
    vi.mocked(fetch).mockImplementationOnce(
      (...request) =>
        new Promise((resolve) => {
          release = () => resolve(answered(...request))
        }),
    )
    click('Save closing date')
    cleanup()
    release()
    await new Promise((resolve) => setTimeout(resolve, 100))

    expect(server.calls).toEqual([])
  })

  it.each([
    ['Sales documents', '/api/sales/invoices?', ['kind=invoice', 'status=draft', 'to=2026-11-30']],
    ['Returns', '/api/sales/invoices?', ['kind=credit_note', 'status=draft', 'to=2026-11-30']],
    ['Stocktaking', '/api/inventory/counts?', ['status=draft', 'to=2026-11-30', 'limit=']],
    ['Month end', '/api/reporting/month-end?', ['month=2026-11']],
  ])('leads from the question to %s and saves nothing (ERPCO-1049)', async (name, path, query) => {
    const { question } = await askToClose()
    vi.mocked(fetch).mockClear()
    fireEvent.click(within(question).getByRole('button', { name }))

    await waitFor(() => expect(asked().some((url) => url.startsWith(path) && query.every((part) => url.includes(part)))).toBe(true))
    expect(screen.queryByRole('alertdialog')).toBeNull()
    expect(server.calls).toEqual([])
  })

  it('shows the saved profile, saves every field and shows it after a reload', async () => {
    await openSettings('Company')
    await loaded.Company()
    expect(input('Name').value).toBe('Demo MMC')
    expect(input('Address, second line').value).toBe('')

    change(input('Name'), 'Demo Holding')
    change(input('Phone'), '+994 12 000 00 00')
    save()
    await saved()

    expect(server.calls).toEqual([
      {
        method: 'PUT',
        path: '/api/identity/company',
        body: {
          name: 'Demo Holding',
          taxId: '1234567891',
          addressLine1: 'Nizami 1',
          addressLine2: null,
          city: 'Baku',
          postalCode: 'AZ1000',
          email: 'office@example.com',
          phone: '+994 12 000 00 00',
        },
      },
    ])
    await reload('Company')
    await loaded.Company()
    expect(input('Name').value).toBe('Demo Holding')
    expect(input('Phone').value).toBe('+994 12 000 00 00')
  })

  it('shows the server reason and keeps the typed values when a save is refused', async () => {
    await openSettings('Company')
    await loaded.Company()

    change(input('Name'), 'Taken')
    fireEvent.submit(input('Name').closest('form')!)

    expect((await screen.findByRole('alert')).textContent).toContain('The company name is already taken.')
    expect(input('Name').value).toBe('Taken')
  })

  it('names the company name, not the good email, when a pasted tab in the name is refused', async () => {
    await openSettings('Company')
    await loaded.Company()

    change(input('Name'), 'Demo\tHolding')
    fireEvent.submit(input('Name').closest('form')!)

    expect((await screen.findByRole('alert')).textContent).toBe(
      'Not saved: The company name has a tab or another hidden character. Delete it and type a space.',
    )
  })

  it('names the email address that was refused and what to write (GH #1655)', async () => {
    await openSettings('Company')
    await loaded.Company()

    change(input('Email'), 'office@')
    fireEvent.submit(input('Name').closest('form')!)

    expect((await screen.findByRole('alert')).textContent).toBe(
      'Not saved: The email address is not valid: office@. Write it like name@example.com.',
    )
  })

  it.each([
    ['identity.logo_too_large', 'larger than 512 KB. Choose a smaller file.'],
    ['identity.logo_format', 'cannot be read as a PNG or JPEG picture.'],
    ['identity.logo_dimensions', 'more than 2000 pixels wide or high.'],
  ])('says why a logo was refused and what to do: %s (GH #1655)', async (code, said) => {
    server.logoRefusal = code
    await openSettings('Company')
    await loaded.Company()

    fireEvent.change(document.querySelector('input[type="file"]')!, {
      target: { files: [new File(['x'], 'logo.png', { type: 'image/png' })] },
    })

    const alert = (await screen.findByRole('alert')).textContent
    expect(alert).toContain(said)
    expect(alert).not.toContain('Refused by the server.')
  })

  it('says a missing name in the app language before anything is sent (GH #771)', async () => {
    await openSettings('Company')
    await loaded.Company()

    change(input('Name'), '')
    fireEvent.submit(input('Name').closest('form')!)

    expect(screen.getByRole('alert').textContent).toBe(`${en['validation.summary.notSaved']} Name: ${en['validation.required']}`)
    expect(document.activeElement).toBe(input('Name'))
    expect(server.calls).toEqual([])
  })

  // The server answers an address only when it has both the first line and the city: half of one would be saved and never shown.
  it.each([
    ['City', 'Ganja'],
    ['Address', 'Nizami 2'],
    ['Postal code', 'AZ2000'],
    ['Address, second line', 'floor 3'],
  ])('does not save an address that has only %s', async (field, value) => {
    server.companies['t-a'] = { ...company('Demo MMC'), addressLine1: null, city: null, postalCode: null }
    await openSettings('Company')
    await loaded.Company()

    change(input(field), value)
    save()

    expect(server.calls).toEqual([])
    change(input('Address'), 'Nizami 2')
    change(input('City'), 'Ganja')
    save()
    await saved()
    expect(server.calls).toHaveLength(1)
  })

  it('checks a half address on Ctrl+S as the Save button does', async () => {
    server.companies['t-a'] = { ...company('Demo MMC'), addressLine1: null, city: null, postalCode: null }
    await openSettings('Company')
    await loaded.Company()
    const ctrlS = () => fireEvent.keyDown(input('Address'), { key: 's', ctrlKey: true })

    change(input('Address'), 'Nizami 2')
    ctrlS()

    expect(server.calls).toEqual([])
    change(input('City'), 'Ganja')
    ctrlS()
    await saved()
    expect(server.calls).toHaveLength(1)
  })

  it('saves a company with no address at all', async () => {
    server.companies['t-a'] = { ...company('Demo MMC'), addressLine1: null, city: null, postalCode: null }
    await openSettings('Company')
    await loaded.Company()

    change(input('Name'), 'Demo Holding')
    save()

    await saved()
    expect(server.calls).toHaveLength(1)
  })

  it('uploads a logo and says one is saved', async () => {
    await openSettings('Company')
    await loaded.Company()
    screen.getByText('No logo yet.')

    const file = new File(['x'], 'logo.png', { type: 'image/png' })
    const picker = screen.getByLabelText(en['settings.company.logo.choose'])
    // The browser's own button and "No file chosen" are in its language, not the app's: only our label shows (GH #887).
    expect(picker.classList.contains('visually-hidden')).toBe(true)
    fireEvent.change(picker, { target: { files: [file] } })

    await screen.findByText('A logo is saved.')
    expect(server.calls[0].path).toBe('/api/identity/company/logo')
    expect((server.calls[0].body as FormData).get('file')).toBeInstanceOf(File)
  })

  it('shows the company of the session after a company switch', async () => {
    const view = await openSettings('Company')
    await loaded.Company()

    session.tenantId = 't-b'
    view.rerender(app())

    await waitFor(() => expect(input('Name').value).toBe('Second MMC'))
  })
})

describe('Legal details tab', () => {
  const issues = () => box('The company issues e-qaimə')

  it('saves all four details in their own request and shows them as the server holds them', async () => {
    await openSettings('Legal details')
    await loaded['Legal details']()
    expect(input('IBAN').value).toBe('')
    expect(issues().checked).toBe(true)

    change(input('IBAN'), 'az21 nabz 0000 0000 1370 1000 1944')
    change(input('Second tax number'), ' 1234567891 ')
    change(input('Legal form'), 'MMC')
    fireEvent.click(issues())
    save()
    await saved()

    expect(server.calls).toEqual([
      {
        method: 'PUT',
        path: '/api/identity/company/legal',
        body: {
          iban: 'az21 nabz 0000 0000 1370 1000 1944',
          secondTaxId: '1234567891',
          legalForm: 'MMC',
          issueEQaime: false,
        },
      },
    ])
    expect(input('IBAN').value).toBe('AZ21NABZ00000000137010001944')
    await reload('Legal details')
    await loaded['Legal details']()
    expect(input('Legal form').value).toBe('MMC')
    expect(issues().checked).toBe(false)
  })

  it('sends an emptied box as no value and always says whether e-qaimə is issued', async () => {
    server.companies['t-a'] = { ...company('Demo MMC'), legalForm: 'MMC', issueEQaime: false }
    await openSettings('Legal details')
    await loaded['Legal details']()

    change(input('Legal form'), '  ')
    save()
    await saved()

    expect(server.calls[0].body).toEqual({ iban: null, secondTaxId: null, legalForm: null, issueEQaime: false })
  })

  it('shows the server reason and keeps the typed values when a save is refused', async () => {
    await openSettings('Legal details')
    await loaded['Legal details']()

    change(input('IBAN'), 'AZ00')
    save()

    expect((await screen.findByRole('alert')).textContent).toBe(
      "Not saved: The IBAN is not valid: AZ00. Compare it with the bank's document, character by character.",
    )
    expect(input('IBAN').value).toBe('AZ00')

    // The sentence keeps the IBAN that was refused while another is typed.
    change(input('IBAN'), 'AZ01')
    expect(screen.getByRole('alert').textContent).toContain('not valid: AZ00.')
  })

  it('reports no accessibility violation (axe)', async () => {
    const { container } = await openSettings('Legal details')
    await loaded['Legal details']()

    const result = await axe.run(container.querySelector('main')!, { rules: { 'color-contrast': { enabled: false } } })

    expect(result.violations.map((violation) => violation.id)).toEqual([])
  })
})

describe('Formats tab', () => {
  const custom = {
    ...PRESETS.en,
    number: { decimal: ',', group: '.' },
    percent: { gap: 'space' },
    date: { pattern: 'd/M/yy', hours: 12 },
  }

  it('shows the saved format in its controls and preview', async () => {
    server.formats['t-a'] = custom
    await openSettings('Formats')
    await loaded.Formats()

    expect(radio('One format for the company').checked).toBe(true)
    expect(select('Decimal separator').value).toBe(',')
    expect(select('Thousands separator').value).toBe('.')
    expect(select('Date order').value).toBe('dMy')
    expect(select('Date separator').value).toBe('/')
    expect(preview('Amount')).toBe(`AZN${NBSP}12.480,00`)
    expect(preview('Percent')).toBe(`18,5${NBSP}%`)
    expect(preview('Date')).toBe('5/3/26')
    expect(preview('Date and time')).toBe(`5/3/26 2:05${NBSP}PM`)
  })

  it('updates the preview on every edit without saving', async () => {
    await openSettings('Formats')
    await loaded.Formats()
    fireEvent.click(radio('One format for the company'))

    change(select('Negative amounts'), 'parentheses')
    change(select('Currency shown as'), 'symbol')
    change(select('Currency position'), 'after')
    change(select('Date order'), 'dMy')
    change(select('Date separator'), '.')

    expect(preview('Negative amount')).toContain(`(12,480.50${NBSP}₼)`)
    expect(preview('Zero')).toBe(`0.00${NBSP}₼`)
    expect(preview('Unit price')).toBe(`0.0525${NBSP}₼`)
    expect(preview('Date')).toBe('05.03.2026')
    expect(server.calls).toEqual([])
  })

  it('never lets the thousands separator equal the decimal separator', async () => {
    await openSettings('Formats')
    await loaded.Formats()
    fireEvent.click(radio('One format for the company'))

    change(select('Decimal separator'), ',')

    expect(select('Thousands separator').value).toBe('.')
    expect(within(select('Thousands separator')).getByRole<HTMLOptionElement>('option', { name: 'Comma ( , )' }).disabled).toBe(true)
  })

  it('warns that fewer decimals round on screen', async () => {
    await openSettings('Formats')
    await loaded.Formats()
    fireEvent.click(radio('One format for the company'))
    expect(screen.queryByText(en['settings.formats.rounding'])).toBeNull()

    change(select('Decimals'), '0')

    screen.getByText(en['settings.formats.rounding'])
    expect(preview('Unit price')).toBe(`AZN${NBSP}0`)
  })

  it('sends one PUT with the whole format, and every screen follows with no reload', async () => {
    await openSettings('Formats')
    await loaded.Formats()
    fireEvent.click(radio('One format for the company'))
    fireEvent.click(box('Space before %'))
    save()
    await saved()

    expect(server.calls).toEqual([
      {
        method: 'PUT',
        path: '/api/identity/company/display-format',
        body: { format: { ...PRESETS.en, percent: { gap: 'space' } } },
      },
    ])
    click('VAT rates')
    // The matcher reads the no-break space of the format as a plain one.
    await screen.findByText('18 %')
  })

  it('shows the saved format again after a reload', async () => {
    await openSettings('Formats')
    await loaded.Formats()
    fireEvent.click(radio('One format for the company'))
    fireEvent.click(box('Space before %'))
    save()
    await saved()

    await reload('Formats')
    await loaded.Formats()
    expect(box('Space before %').checked).toBe(true)
  })

  it('saves "follow each user\'s language" as no format', async () => {
    server.formats['t-a'] = custom
    await openSettings('Formats')
    await loaded.Formats()

    fireEvent.click(radio('Follow each user’s language'))
    expect(preview('Amount')).toBe(`AZN${NBSP}12,480.00`)
    save()
    await saved()

    expect(server.calls[0].body).toEqual({ format: null })
  })

  it('restores the saved format on Discard', async () => {
    server.formats['t-a'] = custom
    await openSettings('Formats')
    await loaded.Formats()

    change(select('Decimal separator'), '.')
    click('Discard changes')

    expect(select('Decimal separator').value).toBe(',')
    expect(select('Thousands separator').value).toBe('.')
    expect(server.calls).toEqual([])
  })

  it('forgets discarded choices when the company format is picked again', async () => {
    await openSettings('Formats')
    await loaded.Formats()
    fireEvent.click(radio('One format for the company'))
    change(select('Decimal separator'), ',')

    click('Discard changes')
    fireEvent.click(radio('One format for the company'))

    expect(select('Decimal separator').value).toBe('.')
  })

  it('loads the format of the company switched to, for the form and for every screen', async () => {
    server.formats['t-b'] = custom
    const view = await openSettings('Formats')
    await loaded.Formats()
    expect(radio('Follow each user’s language').checked).toBe(true)

    session.tenantId = 't-b'
    view.rerender(app())

    await waitFor(() => expect(radio('One format for the company').checked).toBe(true))
    click('VAT rates')
    // The matcher reads the no-break space of the format as a plain one.
    await screen.findByText('18 %')
  })

  it('reports no accessibility violation (axe)', async () => {
    server.formats['t-a'] = custom
    const { container } = await openSettings('Formats')
    await loaded.Formats()

    const result = await axe.run(container.querySelector('main')!, { rules: { 'color-contrast': { enabled: false } } })

    expect(result.violations.map((violation) => violation.id)).toEqual([])
  })
})

describe('Tax tab', () => {
  it('shows the VAT category of each rate, which is what tells the 0% rates apart', async () => {
    server.rates = [
      rate('0', 0, { isDefault: true }),
      rate('zw', 0, { category: 'Exempt' }),
      rate('np', 0, { category: 'NotSubject' }),
    ]
    await openSettings('Tax')
    await screen.findByRole('checkbox', { name: 'zw: offered' })

    const rows = screen
      .getAllByRole('row')
      .slice(1)
      .map((row) => {
        const cells = within(row).getAllByRole('cell')
        // Name, percent, category: the offered tick and the percent stand before the name.
        return [2, 1, 3].map((index) => cells[index].textContent)
      })
    expect(rows).toEqual([
      ['0', '0%', 'Taxable'],
      ['zw', '0%', 'Exempt'],
      ['np', '0%', 'Not subject to VAT'],
    ])
  })

  it('saves the open tab with Ctrl+S', async () => {
    await openSettings('Tax')
    await loaded.Tax()
    fireEvent.click(box('EXEMPT: offered'))

    fireEvent.keyDown(box('EXEMPT: offered'), { key: 's', ctrlKey: true })

    await saved()
  })

  it('says saved when only the read after the save fails', async () => {
    await openSettings('Tax')
    await loaded.Tax()

    fireEvent.click(box('EXEMPT: offered'))
    server.denied.add('GET /api/catalog/vat-rates')
    save()
    await saved()

    expect(screen.queryByRole('alert')).toBeNull()
    expect(box('EXEMPT: offered').checked).toBe(true)
  })

  it('moves the default, switches the old one off and offers another, in an order the server accepts', async () => {
    await openSettings('Tax')
    await loaded.Tax()
    expect(radio('VAT18: default').checked).toBe(true)
    expect(box('VAT18: offered').disabled).toBe(true)

    fireEvent.click(radio('VAT0: default'))
    fireEvent.click(box('VAT18: offered'))
    fireEvent.click(box('EXEMPT: offered'))
    save()
    await saved()

    await reload('Tax')
    await loaded.Tax()
    expect(radio('VAT0: default').checked).toBe(true)
    expect(box('VAT18: offered').checked).toBe(false)
    expect(box('EXEMPT: offered').checked).toBe(true)
  })

  it('offers a rate that is made the default', async () => {
    await openSettings('Tax')
    await loaded.Tax()

    fireEvent.click(radio('EXEMPT: default'))
    save()
    await saved()

    expect(server.rates.find((candidate) => candidate.code === 'EXEMPT')).toMatchObject({ isEnabled: true, isDefault: true })
  })

  it('shows the reason and what the server holds when a save is refused part way', async () => {
    server.rates.forEach((candidate) => (candidate.isDefault = false))
    await openSettings('Tax')
    await loaded.Tax()

    fireEvent.click(box('VAT18: offered'))
    fireEvent.click(box('VAT0: offered'))
    save()

    expect((await screen.findByRole('alert')).textContent).toContain('Not saved: At least one VAT rate must be offered. Keep at least one ticked.')
    // VAT18 is unticked before the values are read again too; VAT0 is what changes when the server's answer arrives.
    await waitFor(() => expect(box('VAT0: offered').checked).toBe(true))
    expect(box('VAT18: offered').checked).toBe(false)
  })

  it('stays locked after a refused save until what the server holds has been read again', async () => {
    server.rates.forEach((candidate) => (candidate.isDefault = false))
    await openSettings('Tax')
    await loaded.Tax()
    let release!: () => void
    const held = new Promise<void>((resolve) => (release = resolve))
    const answered = globalThis.fetch
    vi.stubGlobal(
      'fetch',
      vi.fn(async (input: string, init: RequestInit = {}) => {
        if ((init.method ?? 'GET') === 'GET' && input === '/api/catalog/vat-rates') await held
        return answered(input, init)
      }),
    )

    fireEvent.click(box('VAT18: offered'))
    fireEvent.click(box('VAT0: offered'))
    save()

    await screen.findByRole('alert')
    // Anything changed now would be overwritten by the answer. A field is disabled by the fieldset around it.
    expect(box('VAT0: offered').matches(':disabled')).toBe(true)
    release()
    await waitFor(() => expect(box('VAT0: offered').matches(':disabled')).toBe(false))
    expect(box('VAT0: offered').checked).toBe(true)
  })
})

describe('Warehouse settings tab', () => {
  it('saves and shows the setting after a reload', async () => {
    await openSettings('Warehouse settings')
    await loaded['Warehouse settings']()

    fireEvent.click(box('Allow stock to go below zero'))
    save()
    await saved()

    expect(server.calls[0].body).toEqual({ allowNegativeStock: true, requireTransferReceipt: false })
    await reload('Warehouse settings')
    await loaded['Warehouse settings']()
    expect(box('Allow stock to go below zero').checked).toBe(true)
  })

  it('turns the second step of a transfer on', async () => {
    await openSettings('Warehouse settings')
    await loaded['Warehouse settings']()

    fireEvent.click(box('Receiving must be confirmed'))
    save()
    await saved()

    expect(server.calls[0].body).toEqual({ allowNegativeStock: false, requireTransferReceipt: true })
    expect(screen.queryByText(/Transfers on the way now/)).toBeNull()
  })

  it('says how many transfers stay on the way when the switch is turned off', async () => {
    server.onTheWay = 5
    await openSettings('Warehouse settings')

    expect((await screen.findByText(/Transfers on the way now: 5\./)).textContent).toBe(
      en['settings.inventory.requireReceipt.open'].replace('{n}', '5'),
    )
  })

  it('shows only the no-permission message when the setting may not be read', async () => {
    server.denied.add('GET /api/inventory/settings')
    await openSettings('Warehouse settings')

    expect((await screen.findByRole('alert')).textContent).toBe(en['settings.forbidden.view'])
    expect(screen.queryByRole('checkbox')).toBeNull()
  })
})

describe('No permission to change (403)', () => {
  const cases: [Parameters<typeof openSettings>[0], string, () => void, () => void][] = [
    [
      'Company',
      'PUT /api/identity/company',
      () => change(input('Name'), 'Mine'),
      () => expect(input('Name').value).toBe('Demo MMC'),
    ],
    [
      'Legal details',
      'PUT /api/identity/company/legal',
      () => change(input('Legal form'), 'MMC'),
      () => expect(input('Legal form').value).toBe(''),
    ],
    [
      'Formats',
      'PUT /api/identity/company/display-format',
      () => fireEvent.click(radio('One format for the company')),
      () => expect(radio('Follow each user’s language').checked).toBe(true),
    ],
    [
      'Tax',
      'PUT /api/catalog/vat-rates/VAT0',
      () => fireEvent.click(radio('VAT0: default')),
      () => expect(radio('VAT18: default').checked).toBe(true),
    ],
    [
      'Warehouse settings',
      'PUT /api/inventory/settings',
      () => fireEvent.click(box('Allow stock to go below zero')),
      () => expect(box('Allow stock to go below zero').checked).toBe(false),
    ],
  ]

  it.each(cases)('%s says so, locks the form and shows the saved values', async (tab, request, edit, restored) => {
    server.denied.add(request)
    await openSettings(tab)
    await loaded[tab]()

    edit()
    save()

    expect((await screen.findByRole('alert')).textContent).toBe(en['settings.forbidden'])
    restored()
    expect(screen.getByRole('button', { name: 'Save' }).closest('form')!.querySelector('fieldset')!.disabled).toBe(true)
    // Nothing is left unsaved, so leaving does not ask.
    await settled()
    click('Studio')
    expect(screen.queryByRole('alertdialog')).toBeNull()
    screen.getByText('page:studio')
  })
})

describe('Leaving with unsaved changes', () => {
  const answerDialog = (name: string) => fireEvent.click(within(screen.getByRole('alertdialog')).getByRole('button', { name }))

  it('does not ask on a click in the sidebar; the window keeps the edit (GH #477)', async () => {
    await openSettings('Company')
    await loaded.Company()
    change(input('Name'), 'Typed')

    click('Studio')
    expect(screen.queryByRole('alertdialog')).toBeNull()
    screen.getByText('page:studio')

    click('Company')
    expect(input('Name').value).toBe('Typed')
  })

  it('asks on another tab too', async () => {
    await openSettings('Formats')
    await loaded.Formats()
    fireEvent.click(radio('One format for the company'))

    openTab('Tax')
    answerDialog('Stay')
    expect(radio('One format for the company').checked).toBe(true)

    openTab('Tax')
    answerDialog('Leave')
    await loaded.Tax()
    openTab('Formats')
    await loaded.Formats()
    expect(radio('Follow each user’s language').checked).toBe(true)
  })

  it('does not ask after a save or a discard', async () => {
    await openSettings('Company')
    await loaded.Company()
    change(input('Name'), 'Typed')
    click('Discard changes')
    openTab('Tax')
    expect(screen.queryByRole('alertdialog')).toBeNull()

    openTab('Company')
    await loaded.Company()
    change(input('Name'), 'Typed again')
    save()
    await saved()
    openTab('Tax')
    expect(screen.queryByRole('alertdialog')).toBeNull()
  })
})

describe('Sessions tab', () => {
  it('shows the saved lifetime with the bounds the server sent, saves it and shows it after a reload', async () => {
    await openSettings('Sessions')
    await loaded.Sessions()
    expect(input('Session lifetime (hours)').value).toBe('24')
    // The bounds are the server's (2 to 100 here), not the real server's 1 to 720: nothing in the screen holds them.
    expect(screen.getByText(/Allowed: 2 to 100 hours/)).toBeTruthy()

    change(input('Session lifetime (hours)'), '48')
    save()
    await saved()

    expect(server.calls).toEqual([{ method: 'PUT', path: '/api/identity/company/session-lifetime', body: { hours: 48 } }])
    await reload('Sessions')
    await loaded.Sessions()
    expect(input('Session lifetime (hours)').value).toBe('48')
  })

  it('shows the server message and keeps the typed hours when the number is refused', async () => {
    await openSettings('Sessions')
    await loaded.Sessions()

    change(input('Session lifetime (hours)'), '500')
    save()

    expect((await screen.findByRole('alert')).textContent).toBe('Not saved: “500” is not accepted. Enter a whole number of hours from 2 to 100.')
    expect(input('Session lifetime (hours)').value).toBe('500')
    expect(server.lifetimes['t-a']).toBe(24)
  })

  it('does not send a box that is not a whole number of hours', async () => {
    await openSettings('Sessions')
    await loaded.Sessions()

    change(input('Session lifetime (hours)'), '12.5')
    save()

    expect((await screen.findByRole('alert')).textContent).toContain('whole number of hours')
    expect(server.calls).toEqual([{ method: 'PUT', path: '/api/identity/company/session-lifetime', body: { hours: null } }])
  })

  it('locks the form when the server refuses the save for lack of permission', async () => {
    await openSettings('Sessions')
    await loaded.Sessions()
    server.denied.add('PUT /api/identity/company/session-lifetime')

    change(input('Session lifetime (hours)'), '30')
    save()

    expect((await screen.findByRole('alert')).textContent).toContain('You do not have permission to change these settings')
    expect(input('Session lifetime (hours)').value).toBe('24')
  })

  it('is not offered to a member without the company permission', async () => {
    // Settings opens for a member who manages the formats; the session tab asks for the company permission.
    session.permissions = ['identity.formats.manage']
    await openSettings('Formats')
    await loaded.Formats()

    expect(screen.queryByRole('tab', { name: 'Sessions' })).toBeNull()
    expect(screen.getByRole('tab', { name: 'Warehouse settings' })).toBeTruthy()
    expect(server.calls).toEqual([])
  })
})
