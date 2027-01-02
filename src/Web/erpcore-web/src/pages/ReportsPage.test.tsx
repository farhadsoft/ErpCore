import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react'
import { IntlProvider } from 'react-intl'
import { afterEach, describe, expect, it, vi } from 'vitest'
import az from '../locales/az.json'
import en from '../locales/en.json'
import type { Reconciliation } from '../reporting/api'
import { ReportsPage } from './ReportsPage'

// This file renders the whole shell, which takes 0.3 to 1.7 s a test alone and several times that on a machine busy with other work;
// the default 5 s limit then cut off tests that were only slow, not stuck. Only the files that do this say so.
vi.setConfig({ testTimeout: 15_000 })

const session = vi.hoisted(() => ({ permissions: ['*'] }))
vi.mock('../auth/AuthProvider', () => ({ useAuth: () => ({ user: { permissions: session.permissions } }) }))

/* The Reports page was English in every language. The data below carries no English word, so any hit is the page's own. */

const ENGLISH =
  /\b(reports?|sales|stock|receivables|from|to|group by|as of|customer|product|month|net|vat|gross|quantity|value|total|current|credit balance|postings?|progress|documents?|sub-ledger|ledger|differ|failed|unfiltered|loaded|permission)\b/i

const matching: Reconciliation = {
  matches: true,
  subLedger: '0.00',
  ledger: '0.00',
  difference: '0.00',
  pendingPostings: 0,
  unresolvedFailures: 0,
  notPostedToLedger: '0.00',
  currency: 'AZN',
  note: null,
}

const bodies = (reconciliation: Reconciliation, groupBy: string) => ({
  sales: {
    groupBy,
    rows: [{ key: '1', label: 'Bakı MMC', net: '1.00', vat: '0.18', gross: '1.18', quantity: '1' }],
    totals: { net: '1.00', vat: '0.18', gross: '1.18', quantity: '1' },
    reconciliation,
  },
  stock: {
    groupBy: 'warehouse',
    rows: [{ warehouseId: '2', warehouseName: 'Əsas anbar', productId: '1', productName: 'Çay', quantity: '1', value: '1.00' }],
    groups: [{ id: '2', name: 'Əsas anbar', quantity: '1', value: '1.00' }],
    totalQuantity: '1',
    totalValue: '1.00',
  },
  receivables: {
    rows: [],
    oldAdvances: { total: '130.00', rows: [{ customerId: '7', customerName: 'Sahil Market', amount: '130.00' }] },
    totals: { current: '0', days1To30: '0', days31To60: '0', days61To90: '0', over90: '0', creditBalance: '0', total: '0' },
    reconciliation,
  },
})

function stubReports(reconciliation: Reconciliation = matching, status = 200) {
  vi.stubGlobal(
    'fetch',
    vi.fn(async (input: RequestInfo | URL) => {
      const url = new URL(String(input), 'http://localhost')
      const [, , , report] = url.pathname.split('/')
      if (url.pathname === '/api/inventory/warehouses') return new Response('[]', { status: 200 })
      if (url.pathname === '/api/reporting/stock/reconciliation') return new Response(JSON.stringify({ reconciliation }), { status: 200 })
      const all = bodies(reconciliation, url.searchParams.get('groupBy') ?? 'customer')
      const body = status === 200 ? all[report as keyof typeof all] : { title: 'Xəta', code: 'reports.failed' }
      return new Response(JSON.stringify(body), { status, headers: { 'Content-Type': 'application/problem+json' } })
    }),
  )
}

function open(onOpenCustomer?: (customerId: string) => void) {
  render(
    <IntlProvider locale="az" messages={az} defaultLocale="en">
      <ReportsPage onOpenCustomer={onOpenCustomer} />
    </IntlProvider>,
  )
}

/** Everything a sighted or a screen-reader user meets: the text, and the attributes that are read aloud or shown on hover. */
function shown(): string {
  const attributes = [...document.body.querySelectorAll('[aria-label], [title], [placeholder], [alt]')].flatMap((element) =>
    ['aria-label', 'title', 'placeholder', 'alt'].map((name) => element.getAttribute(name) ?? ''),
  )
  const walker = document.createTreeWalker(document.body, NodeFilter.SHOW_TEXT)
  const texts: string[] = []
  while (walker.nextNode()) texts.push(walker.currentNode.textContent ?? '')
  return [...texts, ...attributes].join('\n')
}

const tab = (name: keyof typeof az) => fireEvent.click(screen.getByRole('button', { name: az[name] }))

/** The reconciliation banner: the loading rows are a status too, so it is picked by what it is. */
const findBanner = () =>
  waitFor(() => {
    const banner = screen.getAllByRole('status').find((element) => element.classList.contains('state-banner'))
    expect(banner).toBeDefined()
    return banner!
  })

describe('the Reports page in Azerbaijani', () => {
  afterEach(() => {
    cleanup()
    vi.unstubAllGlobals()
  })

  it.each(['app.report_busy', 'app.report_too_large'] as const)('says a report refused as %s in a whole sentence of its own', async (code) => {
    vi.stubGlobal(
      'fetch',
      vi.fn(async () =>
        new Response(JSON.stringify({ title: 'Server words', code }), { status: 503, headers: { 'Content-Type': 'application/problem+json' } }),
      ),
    )
    open()

    const alert = await screen.findByText(az[`refusal.${code}`])
    expect(alert.textContent).toBe(az[`refusal.${code}`])
    // Busy is a quiet hint with a retry; too much data is a fault that asking again would not cure (ERPCO-746).
    const busy = code === 'app.report_busy'
    expect(alert.closest('[role]')!.getAttribute('role')).toBe(busy ? 'status' : 'alert')
    expect(Boolean(alert.closest('.state-banner'))).toBe(busy)
    expect(screen.queryByRole('button', { name: az['journal.retry'] }) !== null).toBe(busy)
  })

  it('writes a sales quantity with its unit, and a dash where units differ', async () => {
    vi.stubGlobal(
      'fetch',
      vi.fn(async () => {
        const figures = { net: '1.00', vat: '0.18', gross: '1.18' }
        return new Response(
          JSON.stringify({
            groupBy: 'customer',
            rows: [{ key: '1', label: 'Bakı MMC', ...figures, quantity: '3', unit: 'KGM' }],
            totals: { ...figures, quantity: null, unit: null },
            reconciliation: matching,
          }),
          { status: 200 },
        )
      }),
    )
    open()

    expect(await screen.findByRole('cell', { name: `3 ${az['unit.KGM']}` })).toBeTruthy()
    expect(screen.getByRole('cell', { name: '—' })).toBeTruthy()
  })

  it('has no English label on any tab or grouping', async () => {
    stubReports()
    open()
    expect(await screen.findByRole('columnheader', { name: az['reports.column.customer'] })).toBeTruthy()
    expect(shown()).not.toMatch(ENGLISH)

    for (const [value, key] of [
      ['product', 'reports.column.product'],
      ['period', 'reports.column.month'],
    ] as const) {
      // The product and customer pickers are comboboxes too: the grouping is the one named by its label.
      fireEvent.change(screen.getByRole('combobox', { name: az['reports.groupBy'] }), { target: { value } })
      expect(await screen.findByRole('columnheader', { name: az[key] })).toBeTruthy()
      expect(shown()).not.toMatch(ENGLISH)
    }

    tab('reports.tab.stock')
    expect(await screen.findByRole('cell', { name: 'Çay' })).toBeTruthy()
    expect(shown()).not.toMatch(ENGLISH)

    fireEvent.click(screen.getByRole('button', { name: az['reports.stock.settings'] }))
    expect(await screen.findByRole('dialog')).toBeTruthy()
    expect(shown()).not.toMatch(ENGLISH)
    fireEvent.click(screen.getByRole('button', { name: az['journal.confirm.cancel'] }))

    tab('reports.tab.receivables')
    expect(await screen.findByRole('columnheader', { name: az['reports.column.creditBalance'] })).toBeTruthy()
    expect(shown()).not.toMatch(ENGLISH)
  })

  it.each([
    ['refused postings', { unresolvedFailures: 2 }],
    ['a posting in flight', { pendingPostings: 1 }],
    ['a difference', { matches: false, difference: '-10.20' }],
    ['a value the ledger does not post', { notPostedToLedger: '-1.10' }],
  ])('words the banner for %s, and the note, in Azerbaijani', async (_, overrides) => {
    stubReports({ ...matching, note: 'reconciliation.unfiltered_only', ...overrides })
    open()

    const banner = await findBanner()
    expect(banner.textContent).not.toMatch(ENGLISH)
    expect(screen.getByText(az['reports.note.unfilteredOnly'])).toBeTruthy()
    expect(shown()).not.toMatch(ENGLISH)
  })

  it('prints a banner amount in the company’s number layout', async () => {
    stubReports({ ...matching, matches: false, difference: '-1234.50' })
    open()

    expect((await findBanner()).textContent).toContain('\u22121\u00a0234,50')
  })

  it.each([
    [500, 'reports.failed'],
    [403, 'reports.forbidden'],
  ] as const)('words a %s answer in Azerbaijani', async (status, key) => {
    stubReports(matching, status)
    open()

    const retry = status === 403 ? '' : az['journal.retry']
    await waitFor(() => expect(screen.getByRole('alert').textContent).toBe(az[key].replace('{reason}', 'Xəta (reports.failed)') + retry))
  })

  it.each([
    ['a server that fails without a word', () => new Response('', { status: 500 })],
    [
      'no answer at all',
      () => {
        throw new TypeError('Failed to fetch')
      },
    ],
  ])('says in words why the report did not come: %s (GH #1475)', async (_, answer) => {
    stubReports()
    const others = globalThis.fetch
    vi.stubGlobal(
      'fetch',
      vi.fn(async (input: RequestInfo | URL) => (String(input).includes('/api/reporting/sales') ? answer() : others(input))),
    )
    open()

    const alert = await screen.findByRole('alert')
    expect(alert.textContent).toBe(az['reports.failed'].replace('{reason}', az['problem.noAnswer']) + az['journal.retry'])
  })

  it('says in words that a report is on its way, also above the one on screen (ERPCO-746)', async () => {
    stubReports()
    open()
    await screen.findByRole('columnheader', { name: az['reports.column.customer'] })
    expect(screen.queryByText(az['dashboard.loading'])).toBeNull()

    vi.stubGlobal('fetch', vi.fn(() => new Promise<Response>(() => {})))
    fireEvent.click(screen.getByRole('button', { name: new RegExp(az['reports.generate']) }))

    expect((await screen.findByText(az['dashboard.loading'])).getAttribute('role')).toBe('status')
    expect(screen.getByRole('columnheader', { name: az['reports.column.customer'] })).toBeTruthy()
  })

  it('reads a failed report again on "Try again"', async () => {
    stubReports(matching, 500)
    open()
    const alert = await screen.findByRole('alert')

    stubReports()
    fireEvent.click(within(alert).getByRole('button', { name: az['journal.retry'] }))

    expect(await screen.findByRole('columnheader', { name: az['reports.column.customer'] })).toBeTruthy()
    expect(screen.queryByRole('alert')).toBeNull()
  })
})

describe('the stock tab against the journal (GH #42)', () => {
  afterEach(() => {
    cleanup()
    localStorage.clear()
    vi.unstubAllGlobals()
  })

  const counted = { matches: false, subLedger: '705.00', ledger: '710.00', difference: '-5.00', notPostedToLedger: '-5.00' }

  async function openStock(overrides: Partial<Reconciliation>) {
    stubReports({ ...matching, ...overrides })
    open()
    tab('reports.tab.stock')
    await screen.findByRole('cell', { name: 'Çay' })
    await waitFor(() => expect(screen.queryByText(az['reports.stock.ledger.checking'])).toBeNull())
  }

  const spoken = () => screen.queryAllByRole('status').map((element) => element.textContent?.replaceAll('\u00a0', ' '))

  it('shows the quiet line with the posted mark when both agree', async () => {
    await openStock({ subLedger: '705.00', ledger: '705.00' })

    const line = screen.getByRole('status')
    expect(line.textContent?.replaceAll('\u00a0', ' ')).toBe('Anbarın dəyəri jurnalla üst-üstə düşür: 705,00 AZN')
    expect(line.querySelector('[data-state="posted"] svg')).not.toBeNull()
    expect(line.classList.contains('state-banner')).toBe(false)
  })

  it('puts a difference a count explains in a calm box, not a warning', async () => {
    await openStock(counted)

    const box = screen.getByRole('status')
    expect(box.classList.contains('ledger-note')).toBe(true)
    expect(box.classList.contains('state-banner')).toBe(false)
    expect(box.querySelector('strong')?.textContent?.replaceAll('\u00a0', ' ')).toBe('\u22125,00 AZN fərq inventarizasiyadan yaranıb')
    expect(shown()).not.toMatch(ENGLISH)
  })

  it('warns, with a heading, when the cause is not shown', async () => {
    await openStock({ ...counted, ledger: '717.00', difference: '-12.00', notPostedToLedger: '0.00' })

    const box = await findBanner()
    expect(box.querySelector('strong')?.textContent?.replaceAll('\u00a0', ' ')).toBe('Anbar ilə jurnal arasında fərq: \u221212,00 AZN')
    expect(shown()).not.toMatch(ENGLISH)
  })

  it('drops the comparison on a filtered report and keeps the note', async () => {
    localStorage.setItem('erpcore.reports.stock..', JSON.stringify({ product: 'Ça' }))
    await openStock(counted)

    expect(await screen.findByText(az['reports.note.unfilteredOnly'])).toBeTruthy()
    expect(spoken().join(' ')).not.toContain('5,00')
  })
})

describe('the Reports page when the company calendar cannot be read', () => {
  afterEach(() => {
    cleanup()
    vi.unstubAllGlobals()
  })

  it('leaves the dates out of every report and download, so the server takes its own', async () => {
    const asked: URL[] = []
    stubReports()
    const reports = vi.mocked(fetch).getMockImplementation()!
    vi.mocked(fetch).mockImplementation(async (input, init) => {
      const url = new URL(String(input), 'http://localhost')
      if (url.pathname === '/api/identity/company/calendar') return new Response('{}', { status: 500 })
      asked.push(url)
      return reports(input, init)
    })
    open()
    expect(await screen.findByRole('columnheader', { name: az['reports.column.customer'] })).toBeTruthy()
    tab('reports.tab.stock')
    await waitFor(() => expect(asked.some((url) => url.pathname === '/api/reporting/stock')).toBe(true))
    tab('reports.tab.receivables')
    await waitFor(() => expect(asked.some((url) => url.pathname === '/api/reporting/receivables')).toBe(true))
    for (const url of asked) for (const date of ['from', 'to', 'asOf']) expect(url.searchParams.has(date)).toBe(false)
    for (const link of screen.getAllByRole('link')) expect(link.getAttribute('href')).not.toMatch(/(from|to|asOf)=/)
  })
})

describe('advances from the old program under the receivables (decision 227)', () => {
  afterEach(() => {
    cleanup()
    vi.unstubAllGlobals()
  })

  it('lists each customer with what is left, apart from the debts', async () => {
    stubReports()
    open()
    tab('reports.tab.receivables')

    const table = await screen.findByRole('table', { name: az['reports.oldAdvances.title'] })
    const rows = [...table.querySelectorAll('tbody tr')].map((row) => row.textContent!.replace(/\s/g, ' '))
    expect(rows).toHaveLength(2)
    expect(rows[0]).toMatch(/^Sahil Market130,00/)
    expect(rows[1]).toMatch(new RegExp(`^${az['reports.total']}130,00`))
    expect(screen.getByText(az['reports.oldAdvances.note'])).toBeTruthy()
  })
})

describe('the Reports page offers only what the member may use (GH #1004)', () => {
  afterEach(() => {
    cleanup()
    vi.unstubAllGlobals()
    session.permissions = ['*']
  })

  const show = (permissions: string[], locale: 'az' | 'en' = 'az', initialTab?: 'stock') => {
    session.permissions = permissions
    stubReports()
    render(
      <IntlProvider locale={locale} messages={locale === 'az' ? az : en} defaultLocale="en">
        <ReportsPage initialTab={initialTab} />
      </IntlProvider>,
    )
  }
  const tabs = (name = 'Hesabat') =>
    within(screen.getByRole('navigation', { name }))
      .getAllByRole('button')
      .map((button) => button.textContent)
  const asked = () => vi.mocked(fetch).mock.calls.map(([input]) => new URL(String(input), 'http://localhost').pathname)
  const links = () => screen.queryAllByRole('link').map((link) => link.textContent)

  it('shows Sales one tab, with Print and no downloads', async () => {
    show(['reporting.sales'])
    expect(await screen.findByRole('cell', { name: 'Bakı MMC' })).toBeTruthy()
    expect(tabs()).toEqual(['Satış'])
    expect(links()).toEqual([])
    expect(screen.getByRole('button', { name: 'Çap' })).toBeTruthy()
  })

  it('says the same in English', async () => {
    show(['reporting.sales'], 'en')
    expect(await screen.findByRole('cell', { name: 'Bakı MMC' })).toBeTruthy()
    expect(tabs('Report')).toEqual(['Sales'])
    expect(links()).toEqual([])
    expect(screen.getByRole('button', { name: 'Print' })).toBeTruthy()
  })

  it('shows a stock reader the stock tab alone', async () => {
    show(['reporting.stock'], 'az', 'stock')
    expect(await screen.findByRole('cell', { name: 'Çay' })).toBeTruthy()
    expect(tabs()).toEqual(['Anbar'])
    expect(links()).toEqual([])
  })

  it('opens on the first report the member may read, and never asks for another', async () => {
    show(['reporting.stock'])
    expect(await screen.findByRole('cell', { name: 'Çay' })).toBeTruthy()
    expect(asked()).not.toContain('/api/reporting/sales')
    expect(asked()).not.toContain('/api/reporting/receivables')
  })

  it('offers all three and both downloads to a member with every right', async () => {
    show(['*'])
    expect(await screen.findByRole('cell', { name: 'Bakı MMC' })).toBeTruthy()
    expect(tabs()).toEqual(['Satış', 'Anbar', 'Debitor borcları'])
    expect(links()).toEqual(['CSV', 'XLSX'])
  })

  it('offers the downloads of a report the member may read and export', async () => {
    show(['reporting.sales', 'reporting.export'])
    expect(await screen.findByRole('cell', { name: 'Bakı MMC' })).toBeTruthy()
    expect(links()).toEqual(['CSV', 'XLSX'])
    expect(screen.getAllByRole('link')[0].getAttribute('href')).toMatch(/^\/api\/reporting\/sales\/export\?/)
  })

  it('draws no tab, Print or download for a member who may read none, and says why', async () => {
    session.permissions = ['reporting.export']
    stubReports(matching, 403)
    open()
    await waitFor(() => expect(screen.getByRole('alert').textContent).toBe('Bu hesabata baxmaq icazəniz yoxdur.'))
    expect(screen.queryByRole('navigation', { name: 'Hesabat' })).toBeNull()
    expect(screen.queryByRole('button', { name: 'Çap' })).toBeNull()
    expect(links()).toEqual([])
  })
})

describe('a shop’s retail buyer in the receivables (ERPCO-512)', () => {
  afterEach(() => {
    cleanup()
    vi.unstubAllGlobals()
  })

  const customer = (customerId: string, customerName: string, current: string, creditBalance = '0.00') => ({
    customerId,
    customerName,
    current,
    days1To30: '0.00',
    days31To60: '0.00',
    days61To90: '0.00',
    over90: '0.00',
    creditBalance,
    total: current,
  })

  it('is marked when an invoice is unpaid, and nobody else is', async () => {
    const report = {
      rows: [
        customer('r-1', 'Pərakəndə alıcı, Nizami', '59.00'),
        // Only owed money back: nothing of this shop's is unpaid.
        customer('r-2', 'Pərakəndə alıcı, Gənclik', '0.00', '5.00'),
        customer('c-1', 'Bakı MMC', '100.00'),
      ],
      totals: bodies(matching, 'customer').receivables.totals,
      reconciliation: matching,
      oldAdvances: { total: '0.00', rows: [] },
    }
    const buyers = ['r-1', 'r-2'].map((id) => ({ id, name: id, warehouseId: id, offered: true }))
    vi.stubGlobal(
      'fetch',
      vi.fn(async (input: RequestInfo | URL) => {
        const url = new URL(String(input), 'http://localhost')
        if (url.pathname === '/api/reporting/receivables') return new Response(JSON.stringify(report), { status: 200 })
        if (url.pathname === '/api/parties/retail-buyers') return new Response(JSON.stringify(buyers), { status: 200 })
        const all = bodies(matching, 'customer')
        return new Response(JSON.stringify(url.pathname === '/api/reporting/sales' ? all.sales : []), { status: 200 })
      }),
    )
    open()
    tab('reports.tab.receivables')

    const row = async (name: string) => (await screen.findByRole('cell', { name: new RegExp(name) })).closest('tr')!
    await waitFor(async () => expect((await row('Nizami')).textContent).toContain(az['retail.unpaid.mark']))
    expect((await row('Gənclik')).textContent).not.toContain(az['retail.unpaid.mark'])
    expect((await row('Bakı MMC')).textContent).not.toContain(az['retail.unpaid.mark'])
  })

  // GH #1590: from a debt to the customer who owes it.
  it('opens the customer’s card from their name, for a member who may read customers', async () => {
    const report = { rows: [customer('c-1', 'Bakı MMC', '100.00')], totals: bodies(matching, 'customer').receivables.totals, oldAdvances: { total: '0.00', rows: [] } }
    vi.stubGlobal(
      'fetch',
      vi.fn(async (input: RequestInfo | URL) => {
        const url = new URL(String(input), 'http://localhost')
        const body = url.pathname === '/api/reporting/receivables' ? { ...report, reconciliation: matching } : []
        return new Response(JSON.stringify(url.pathname === '/api/reporting/sales' ? bodies(matching, 'customer').sales : body), { status: 200 })
      }),
    )
    const opened = vi.fn()
    session.permissions = ['reporting.sales', 'reporting.receivables', 'parties.read']
    open(opened)
    tab('reports.tab.receivables')

    fireEvent.click(await screen.findByRole('button', { name: 'Bakı MMC' }))
    expect(opened).toHaveBeenCalledWith('c-1')

    cleanup()
    session.permissions = ['reporting.sales', 'reporting.receivables']
    open(opened)
    tab('reports.tab.receivables')
    await screen.findByRole('cell', { name: 'Bakı MMC' })
    expect(screen.queryByRole('button', { name: 'Bakı MMC' })).toBeNull()
  })
})
