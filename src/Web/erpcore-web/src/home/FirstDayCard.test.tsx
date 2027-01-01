import { act, cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { DocumentsContext } from '../components/documentWindows'
import { readKept } from './firstDay'
import { LocaleProvider } from '../i18n/LocaleProvider'
import az from '../locales/az.json'
import en from '../locales/en.json'
import { HomePage } from '../pages/HomePage'

/* The first-day list on Home (ERPCO-761): each line is done by what the company's data says. */

const session = vi.hoisted(() => ({ permissions: ['*'], restrictLocations: false }))
vi.mock('../auth/AuthProvider', () => ({
  useAuth: () => ({
    user: {
      userId: 'u-1',
      email: 'a@example.com',
      tenantId: 't-a',
      permissions: session.permissions,
      restrictLocations: session.restrictLocations,
    },
  }),
}))

const messages = { ...en, ...az }

type Data = {
  company: Record<string, string>
  vatPayer: boolean
  warehouses: { id: string; kind: string; isActive: boolean }[]
  products: number
  lists: { id: string; standardKind: string | null }[]
  /** The price lists that have a price. */
  priced: string[]
  tooMany: boolean
  opening: { status: string; cancelledAt?: string }[][]
  receipt: { status: string; cancelledAt?: string }[][]
  members: string[]
  invoices: number
  country: string
  retailBuyers: string[]
  customers: string[][]
  debts: number
  supplierDebts: number
  money: { reversesId: string | null; reversedById: string | null }[]
  failing?: string
}

const nothing = (): Data => ({
  company: { name: 'Şəfəq' },
  vatPayer: false,
  warehouses: [{ id: 'w1', kind: 'warehouse', isActive: true }],
  products: 0,
  lists: [
    { id: 'cost', standardKind: 'cost' },
    { id: 'sale', standardKind: 'sale' },
  ],
  priced: [],
  tooMany: false,
  opening: [[]],
  receipt: [[]],
  members: ['Active'],
  invoices: 0,
  country: 'AZ',
  // The buyer the server made for the shop is nobody the company added.
  retailBuyers: ['retail'],
  customers: [['retail']],
  debts: 0,
  supplierDebts: 0,
  money: [],
})

const everything = (): Data => ({
  ...nothing(),
  company: { name: 'Şəfəq', addressLine1: 'Nizami 1', city: 'Bakı', phone: '012' },
  warehouses: [{ id: 'w2', kind: 'shop', isActive: true }],
  products: 1,
  priced: ['sale'],
  opening: [[{ status: 'posted' }]],
  members: ['Active', 'Invited'],
  invoices: 1,
})

let data = nothing()
let asked: string[] = []

function answer(url: URL): unknown {
  const path = url.pathname
  if (path === '/api/identity/company/calendar') return { today: '2026-12-27' }
  if (path === '/api/identity/company') return { countryCode: data.country, ...data.company }
  if (path === '/api/parties/retail-buyers') return data.retailBuyers.map((id) => ({ id }))
  if (path === '/api/metadata/records/customer') {
    const page = Number(url.searchParams.get('cursor') ?? 0)
    return { items: data.customers[page].map((id) => ({ id })), nextCursor: page + 1 < data.customers.length ? String(page + 1) : null }
  }
  if (path === '/api/payments/opening-debts') return { rows: Array.from({ length: data.debts }, () => ({})) }
  if (path === '/api/payments/supplier-opening-debts') return { rows: Array.from({ length: data.supplierDebts }, () => ({})) }
  if (path === '/api/payments/openings') return { startDate: null, currency: 'AZN', rows: data.money }
  if (path === '/api/sales/vat-status') return { today: '2026-12-27', isVatPayer: data.vatPayer }
  if (path === '/api/inventory/warehouses') return data.warehouses
  if (path === '/api/metadata/records/product') return { items: Array.from({ length: data.products }, () => ({})), nextCursor: null }
  if (path === '/api/catalog/price-lists') return data.lists
  if (path === '/api/catalog/price-setting/fill') {
    return { products: data.priced.includes(url.searchParams.get('fromListId')!) ? [{}] : [] }
  }
  if (path === '/api/inventory/documents') {
    const pages = data[url.searchParams.get('kind') as 'opening' | 'receipt']
    const page = Number(url.searchParams.get('cursor') ?? 0)
    return { items: pages[page], nextCursor: page + 1 < pages.length ? String(page + 1) : null }
  }
  if (path === '/api/identity/members') return data.members.map((status) => ({ status }))
  if (path === '/api/reporting/dashboard/day') return { today: '2026-12-27', currency: 'AZN', day: { sales: '0', money: '0', shops: [] } }
  if (path === '/api/sales/invoices') return Array.from({ length: data.invoices }, () => ({}))
  throw new Error(`not mocked: ${path}`)
}

function json(body: unknown, status = 200) {
  return new Response(JSON.stringify(body), { status, headers: { 'Content-Type': 'application/json' } })
}

const documents = { open: vi.fn() }

function renderHome(onOpen = vi.fn()) {
  render(
    <LocaleProvider initialLocale="az" initialMessages={messages}>
      <DocumentsContext.Provider value={documents as never}>
        <HomePage userId="u-1" tenantId="t-a" onOpen={onOpen} />
      </DocumentsContext.Provider>
    </LocaleProvider>,
  )
  return onOpen
}

const TITLE = 'Satışa hazırlıq'
const card = () => screen.findByRole('region', { name: TITLE })
const queryCard = () => screen.queryByRole('region', { name: TITLE })
/** The seven that are counted: the first list of the card. */
const lines = async () => within(within(await card()).getAllByRole('list')[0]).getAllByRole('listitem')
const names = async () => (await lines()).map((line) => line.querySelector('.home-first-name')?.textContent)
const ticked = async () => (await lines()).map((line) => line.hasAttribute('data-done'))
const line = async (title: string) => (await lines()).find((one) => one.querySelector('.home-first-name')?.textContent === title)!
/** Home has drawn the company's day, so the card has started whatever it was going to read. */
const dated = () => waitFor(() => expect(document.querySelector('.home-date')?.textContent).toBeTruthy())
/** What this list asked for: Home asks for its date, and "Today" above the sections for the day, the tills and whether there is VAT. */
const HOMES_OWN = ['/api/identity/company/calendar', '/api/reporting/dashboard/day', '/api/payments/tills', '/api/sales/vat-status']
const reads = () => asked.filter((path) => !HOMES_OWN.includes(path))

const ALL = [
  'Şirkətin ünvanını və telefonunu yazın',
  'Mağaza əlavə edin',
  'Məhsulları əlavə edin',
  'Satış qiymətlərini yazın',
  'Malın qalığını daxil edin',
  'Kassiri dəvət edin',
  'İlk satışı edin',
]

const MORE = ['Müştəriləri əlavə edin', 'Köhnə borcları yazın', 'Başlanğıc pulu yazın']
const moreTitle = 'İstəyə görə: köhnə proqramdan və ya dəftərdən keçid edirsinizsə'
const moreList = async () => within(await card()).findByRole('list', { name: moreTitle })
const queryMore = () => screen.queryByRole('list', { name: moreTitle })
const moreLines = async () => within(await moreList()).getAllByRole('listitem')
const moreNames = async () => (await moreLines()).map((one) => one.querySelector('.home-first-name')?.textContent)
const moreTicked = async () => (await moreLines()).map((one) => one.hasAttribute('data-done'))
/** Every read is answered at once: one turn of the event loop draws all there is to draw. */
const settled = () => act(() => new Promise((resolve) => setTimeout(resolve)))

beforeEach(() => {
  data = nothing()
  asked = []
  vi.stubGlobal('fetch', async (input: RequestInfo | URL) => {
    const url = new URL(String(input instanceof Request ? input.url : input), 'http://localhost')
    asked.push(url.pathname)
    if (url.pathname === data.failing) return json({ title: 'broken' }, 500)
    if (data.tooMany && url.pathname === '/api/catalog/price-setting/fill') {
      return json({ title: 'x', code: 'catalog.price_setting.invalid', errors: { '/': ['too many'] } }, 422)
    }
    return json(answer(url))
  })
})

afterEach(() => {
  cleanup()
  localStorage.clear()
  documents.open.mockClear()
  vi.unstubAllGlobals()
  session.permissions = ['*']
  session.restrictLocations = false
})

describe('the first-day list on Home (ERPCO-761)', () => {
  it('shows a new company seven lines, none done, each with its short line', async () => {
    renderHome()

    expect(await names()).toEqual(ALL)
    expect(await ticked()).toEqual([false, false, false, false, false, false, false])
    expect(within(await card()).getByText('Hazır: 0 / 7')).toBeTruthy()
    expect(within(await line(ALL[1])).getByText('anbarın növü «Mağaza»')).toBeTruthy()
    // A company that does not pay VAT is asked for no tax number.
    expect((await line(ALL[0])).querySelector('.home-first-hint')).toBeNull()
  })

  it('opens the screen of each line, and a new invoice for the first sale', async () => {
    const onOpen = renderHome()

    for (const [index, target] of [
      ['settings', 'settings.company'],
      ['warehouse', 'warehouse.warehouses'],
      ['sales', 'sales.products'],
      ['sales', 'sales.priceSetting'],
      ['warehouse', 'warehouse.opening'],
      ['settings', 'settings.users'],
    ].entries()) {
      fireEvent.click(within((await lines())[index]).getByRole('button'))
      expect(onOpen).toHaveBeenLastCalledWith(...target)
    }
    fireEvent.click(within((await lines())[6]).getByRole('button'))
    expect(documents.open).toHaveBeenCalledWith({ type: 'invoice', id: null })
  })

  it('opens the new warehouse form from the shop line while there is no warehouse at all', async () => {
    data = { ...nothing(), warehouses: [] }
    const onOpen = renderHome()

    fireEvent.click(within((await lines())[1]).getByRole('button'))

    expect(onOpen).toHaveBeenLastCalledWith('warehouse', 'warehouse.warehouses', 'new')
  })

  it('ticks a line from the company’s data, and drops its short line', async () => {
    data = { ...everything(), invoices: 0 }
    renderHome()

    expect(await ticked()).toEqual([true, true, true, true, true, true, false])
    expect(within(await card()).getByText('Hazır: 6 / 7')).toBeTruthy()
    expect((await line(ALL[1])).querySelector('.home-first-hint')).toBeNull()
    expect(within(await line(ALL[1])).getByText('hazırdır')).toBeTruthy()
  })

  it('asks a VAT payer for the tax number too', async () => {
    data = { ...everything(), vatPayer: true, invoices: 0 }
    renderHome()

    expect((await line(ALL[0])).hasAttribute('data-done')).toBe(false)
    expect(within(await line(ALL[0])).getByText('ƏDV ödəyicisi üçün VÖEN də lazımdır')).toBeTruthy()

    cleanup()
    data.company = { ...data.company, taxId: '1234567891' }
    renderHome()

    expect((await line(ALL[0])).hasAttribute('data-done')).toBe(true)
  })

  it('does not count a draft or a cancelled stock document, and reads on to a posted one', async () => {
    data = { ...everything(), invoices: 0, opening: [[{ status: 'draft' }, { status: 'posted', cancelledAt: '2026-12-20' }]] }
    renderHome()

    expect((await line(ALL[4])).hasAttribute('data-done')).toBe(false)

    cleanup()
    data.receipt = [[{ status: 'draft' }], [{ status: 'posted' }]]
    renderHome()

    expect((await line(ALL[4])).hasAttribute('data-done')).toBe(true)
  })

  it('takes a cost price for no selling price', async () => {
    data = { ...everything(), priced: ['cost'], invoices: 0 }
    renderHome()

    expect((await line(ALL[3])).hasAttribute('data-done')).toBe(false)
  })

  it('takes a list too long to be read at once for a priced one', async () => {
    data = { ...everything(), tooMany: true, invoices: 0 }
    renderHome()

    expect((await line(ALL[3])).hasAttribute('data-done')).toBe(true)
  })

  it('reads the prices only until one was found', async () => {
    data = { ...everything(), invoices: 0 }
    renderHome()
    await card()

    cleanup()
    asked = []
    renderHome()

    expect((await line(ALL[3])).hasAttribute('data-done')).toBe(true)
    expect(asked).not.toContain('/api/catalog/price-setting/fill')
  })

  it('is never shown to a company that has everything, and is not read for it again', async () => {
    data = everything()
    renderHome()
    await waitFor(() => expect(readKept('u-1', 't-a').closed).toBe(true))
    expect(queryCard()).toBeNull()

    cleanup()
    asked = []
    renderHome()
    await dated()

    expect(queryCard()).toBeNull()
    expect(reads()).toEqual([])
  })

  it('goes when closed, and stays away', async () => {
    renderHome()
    fireEvent.click(within(await card()).getByRole('button', { name: 'Bağla' }))
    expect(queryCard()).toBeNull()

    cleanup()
    renderHome()
    await dated()

    expect(queryCard()).toBeNull()
  })

  it('leaves out what the member may not do, and counts the rest', async () => {
    session.permissions = ['catalog.read', 'catalog.write', 'catalog.prices.post', 'inventory.read', 'inventory.write']
    renderHome()

    expect(await names()).toEqual([ALL[1], ALL[2], ALL[3]])
    expect(within(await card()).getByText('Hazır: 0 / 3')).toBeTruthy()
    expect(asked).not.toContain('/api/identity/members')
  })

  // The starter Accountant and Warehouse roles draft prices and may not post them.
  it('asks no one to post a price or a sale who may only draft it', async () => {
    // With the sales report the accountant has: without it, a seller gets the cashier's own Home (GH #1640).
    session.permissions = ['catalog.read', 'catalog.write', 'sales.read', 'sales.write', 'reporting.sales']
    renderHome()

    expect(await names()).toEqual([ALL[2]])
  })

  it('takes a closed shop for none, and a disabled member for no cashier', async () => {
    data = {
      ...everything(),
      warehouses: [{ id: 'w2', kind: 'shop', isActive: false }],
      members: ['Active', 'Disabled'],
      invoices: 0,
    }
    renderHome()

    expect((await line(ALL[1])).hasAttribute('data-done')).toBe(false)
    expect((await line(ALL[5])).hasAttribute('data-done')).toBe(false)
  })

  it.each([
    // The cashier's own Home reads the warehouses, for the shop's name (GH #1640).
    ['a cashier', ['sales.read', 'sales.write', 'sales.post', 'catalog.read', 'inventory.read'], false, ['/api/inventory/warehouses']],
    ['a member limited to a shop', ['*'], true, []],
  ])('shows no list to %s, and reads nothing for it', async (_, permissions, limited, own) => {
    session.permissions = permissions
    session.restrictLocations = limited
    renderHome()
    await dated()

    expect(queryCard()).toBeNull()
    await waitFor(() => expect(reads()).toEqual(own))
  })

  it('shows no list when a read fails, and does not remember that', async () => {
    data.failing = '/api/inventory/warehouses'
    renderHome()
    await waitFor(() => expect(asked).toContain('/api/inventory/warehouses'))
    // The other reads are answered at once: one turn of the event loop draws all there is to draw.
    await act(() => new Promise((resolve) => setTimeout(resolve)))
    expect(queryCard()).toBeNull()

    cleanup()
    data.failing = undefined
    renderHome()

    expect(await names()).toEqual(ALL)
  })
})

describe('the optional lines under the first-day list (ERPCO-962)', () => {
  it('shows three lines that are not counted, each with its short line', async () => {
    renderHome()

    expect(await moreNames()).toEqual(MORE)
    expect(await moreTicked()).toEqual([false, false, false])
    expect(within(await moreList()).getByText('əvvəlcə müştəri və təchizatçıları əlavə edin')).toBeTruthy()
    expect(within(await card()).getByText('Hazır: 0 / 7')).toBeTruthy()
  })

  it('opens Customers, the money screen at its debts, and the money screen', async () => {
    const onOpen = renderHome()

    for (const [index, target] of [
      ['sales', 'sales.customers'],
      ['cash', 'cash.openingMoney', 'debts'],
      ['cash', 'cash.openingMoney'],
    ].entries()) {
      fireEvent.click(within((await moreLines())[index]).getByRole('button'))
      expect(onOpen).toHaveBeenLastCalledWith(...target)
    }
  })

  it('ticks them by what the company has, reading on past the retail buyers', async () => {
    data = {
      ...nothing(),
      customers: [['retail'], ['c-1']],
      debts: 1,
      money: [{ reversesId: null, reversedById: null }],
    }
    renderHome()

    expect(await moreTicked()).toEqual([true, true, true])
    expect(within(await card()).getByText('Hazır: 0 / 7')).toBeTruthy()
  })

  it('takes a supplier’s old debt for an old debt', async () => {
    data.supplierDebts = 1
    renderHome()

    expect(await moreTicked()).toEqual([false, true, false])
  })

  it('takes opening money that was taken back for none', async () => {
    data.money = [
      { reversesId: null, reversedById: 'm-2' },
      { reversesId: 'm-1', reversedById: null },
    ]
    renderHome()

    expect(await moreTicked()).toEqual([false, false, false])
  })

  it('leaves the old debts out for a VAT payer, until there is one', async () => {
    data.vatPayer = true
    renderHome()

    expect(await moreNames()).toEqual([MORE[0], MORE[2]])

    cleanup()
    data.debts = 1
    renderHome()

    expect(await moreNames()).toEqual(MORE)
  })

  it('speaks of suppliers alone where customers bring no old debts', async () => {
    data.country = 'PL'
    renderHome()

    expect(await moreNames()).toEqual(MORE)
    expect((await moreLines())[1].querySelector('.home-first-hint')?.textContent).toBe('əvvəlcə təchizatçıları əlavə edin')

    cleanup()
    data.supplierDebts = 1
    renderHome()

    expect(await moreTicked()).toEqual([false, true, false])
  })

  it('has no old debts line there for a member who does not see costs', async () => {
    data.country = 'PL'
    session.permissions = ['catalog.read', 'catalog.write', 'parties.read', 'parties.write', 'payments.read', 'payments.out', 'payments.opening']
    renderHome()

    expect(await moreNames()).toEqual([MORE[0], MORE[2]])
    expect(asked).not.toContain('/api/payments/supplier-opening-debts')
  })

  it.each([
    '/api/metadata/records/customer',
    '/api/payments/opening-debts',
    '/api/payments/openings',
  ])('leaves the group out, and the seven in place, when %s cannot be read', async (path) => {
    data.failing = path
    renderHome()
    await waitFor(() => expect(asked).toContain(path))
    await settled()

    expect(await names()).toEqual(ALL)
    expect(queryMore()).toBeNull()
  })

  it('shows a member only the lines they may do', async () => {
    session.permissions = ['catalog.read', 'catalog.write', 'parties.read', 'parties.write']
    renderHome()

    expect(await moreNames()).toEqual([MORE[0]])
    expect(asked).not.toContain('/api/payments/opening-debts')
    expect(asked).not.toContain('/api/payments/openings')
  })

  it('asks nothing of a member who sees the screens and may only read them', async () => {
    session.permissions = ['catalog.read', 'catalog.write', 'parties.read', 'payments.read', 'payments.out']
    renderHome()
    await card()
    await settled()

    expect(queryMore()).toBeNull()
    expect(asked).not.toContain('/api/parties/retail-buyers')
    expect(asked).not.toContain('/api/payments/openings')
  })

  it('has no second group for a member who may do none of the three', async () => {
    session.permissions = ['catalog.read', 'catalog.write']
    renderHome()
    await card()
    await settled()

    expect(queryMore()).toBeNull()
    expect(asked).not.toContain('/api/parties/retail-buyers')
  })

  it('goes with the card when the seven are done, whatever the three say', async () => {
    data = everything()
    renderHome()
    await waitFor(() => expect(readKept('u-1', 't-a').closed).toBe(true))

    expect(queryCard()).toBeNull()
  })
})
