import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react'
import { IntlProvider } from 'react-intl'
import { afterEach, describe, expect, it, vi } from 'vitest'
import az from '../locales/az.json'
import en from '../locales/en.json'
import { WindowContext } from '../components/windowContext'
import { DashboardPage } from './DashboardPage'

const member = vi.hoisted(() => ({ user: null as { permissions: string[] } | null }))
vi.mock('../auth/AuthProvider', () => ({ useAuth: () => ({ user: member.user }) }))

/* The dashboard was English in every language. The data below carries no English word, so any hit is the page's own. */

const ENGLISH =
  /\b(dashboard|key|figures|loading|as of|updated|refresh|period|sales|last|month|open|overdue|receivables|stock|value|out of|customers?|share|other|attention|draft|journal|table|chart)\b/i

const dashboard = {
  currency: 'AZN',
  today: '2026-12-14',
  sales: { thisMonth: '10.00', lastMonth: '20.00', trend: [{ month: '2026-12', amount: '10.00' }] },
  receivables: { open: '5.00', overdue: '1.00' },
  stock: { value: '7.00', outOfStockProducts: 2 },
}

const customer = (key: string, label: string, net: string) => ({ key, label, net, vat: '0', gross: net, quantity: '1' })

// Six customers in the order of their keys, not of their sales: 100 + 600 + 50 + 30 + 120 + 100 = 1000.
const salesByCustomer = {
  currency: 'AZN',
  from: '2026-12-01',
  to: '2026-12-14',
  groupBy: 'customer',
  rows: [
    customer('a', 'Alfa', '100.00'),
    customer('b', 'Beta', '600.00'),
    customer('c', 'Gamma', '50.00'),
    customer('d', 'Delta', '30.00'),
    customer('e', 'Epsilon', '120.00'),
    customer('f', 'Zeta', '100.00'),
  ],
  totals: { net: '1000.00', vat: '0', gross: '1000.00', quantity: '6' },
  nextCursor: null,
}

/** The API of a member who may read everything, with two draft invoices and no posting error. */
function answer(url: string): unknown {
  if (url.startsWith('/api/reporting/dashboard')) return dashboard
  if (url.startsWith('/api/reporting/sales')) return salesByCustomer
  if (url.startsWith('/api/sales/invoices')) return [{ id: '1' }, { id: '2' }]
  return []
}

function stubApi(respond: (url: string) => unknown = answer) {
  const fetch = vi.fn(async (input: RequestInfo | URL) => {
    const body = respond(String(input))
    return body === undefined ? new Response('', { status: 403 }) : new Response(JSON.stringify(body), { status: 200 })
  })
  vi.stubGlobal('fetch', fetch)
  return fetch
}

function renderInAzerbaijani(onOpen?: (sectionId: string, itemId: string) => void) {
  return render(
    <IntlProvider locale="az" messages={az}>
      <DashboardPage onOpen={onOpen} />
    </IntlProvider>,
  )
}

describe('DashboardPage: what "out of stock" means with goods states (ERPCO-679)', () => {
  afterEach(() => {
    cleanup()
    vi.unstubAllGlobals()
    member.user = null
  })

  const withStates = (isNew: boolean) => (url: string) =>
    url.startsWith('/api/inventory/states') ? [{ isNew: true }, { isNew }] : answer(url)

  it('says it in words under the figure', async () => {
    member.user = { permissions: ['*'] }
    stubApi(withStates(false))
    renderInAzerbaijani()

    expect(await screen.findByText(az['dashboard.outOfStock.note.states'])).toBeTruthy()
  })

  it('keeps the tile as it was where New is the only state', async () => {
    member.user = { permissions: ['*'] }
    const fetch = stubApi(withStates(true))
    renderInAzerbaijani()

    await waitFor(() => expect(fetch.mock.calls.map(([url]) => String(url))).toContain('/api/inventory/states'))
    expect(screen.queryByText(az['dashboard.outOfStock.note.states'])).toBeNull()
    expect(screen.getByTitle(az['dashboard.outOfStock.note'])).toBeTruthy()
  })
})

describe('DashboardPage (GH #472)', () => {
  afterEach(() => {
    cleanup()
    vi.unstubAllGlobals()
  })

  it('says it is loading in Azerbaijani', async () => {
    stubApi()
    renderInAzerbaijani()

    expect(screen.getByText('Göstəricilər hesablanır…')).toBeTruthy()
    await screen.findByRole('heading', { level: 2 })
  })

  it('names the page, the cards and the chart in Azerbaijani', async () => {
    stubApi()
    const { container } = renderInAzerbaijani(() => {})

    expect(await screen.findByRole('heading', { level: 2, name: 'Əsas göstəricilər' })).toBeTruthy()
    await screen.findByRole('table')
    await screen.findByText('qaralama qaimə təsdiqlənməyib')
    expect(screen.getAllByRole('heading', { level: 3 }).map((heading) => heading.textContent)).toEqual([
      'Satış, dekabr',
      'Satış, noyabr',
      'Açıq debitor borcları',
      'Anbarın dəyəri',
      'Satış, son 12 ay',
      'Diqqət tələb edir',
      'Ən böyük müştərilər, dekabr',
    ])
    expect(screen.getByRole('img').getAttribute('aria-label')).toBe('Aylar üzrə satış (AZN)')
    expect(container.textContent).not.toMatch(ENGLISH)
  })

  it('names the five largest customers by sales and sums the others', async () => {
    stubApi()
    renderInAzerbaijani()

    const rows = within(await screen.findByRole('table'))
      .getAllByRole('row')
      .slice(1)
      .map((row) => Array.from(row.children, (cell) => cell.textContent))
    expect(rows).toEqual([
      ['Beta', '600,00', '60'],
      ['Epsilon', '120,00', '12'],
      ['Alfa', '100,00', '10'],
      ['Zeta', '100,00', '10'],
      ['Gamma', '50,00', '5'],
      ['Qalan 1 müştəri', '30,00', '3'],
    ])
  })

  it('leads from what needs attention to the screen that settles it', async () => {
    stubApi()
    const onOpen = vi.fn()
    renderInAzerbaijani(onOpen)

    fireEvent.click(await screen.findByRole('button', { name: 'qaralama qaimə təsdiqlənməyib' }))

    expect(onOpen).toHaveBeenCalledWith('sales', 'sales.documents')
  })

  // A count the member may not read is not theirs to act on, so an empty box still says there is nothing (GH #1005).
  it.each([
    ['az', az, 'Diqqət tələb edir', 'Hazırda diqqət tələb edən bir şey yoxdur.'],
    ['en', en, 'Needs attention', 'Nothing needs attention right now.'],
  ])('says in %s that nothing needs attention to a member who may not read the posting errors', async (locale, messages, heading, nothing) => {
    stubApi((url) => (url.startsWith('/api/sales/invoices') ? [] : url.startsWith('/api/ledger') ? undefined : answer(url)))
    render(
      <IntlProvider locale={locale} messages={messages}>
        <DashboardPage />
      </IntlProvider>,
    )

    const box = (await screen.findByRole('heading', { level: 3, name: heading })).parentElement!
    expect(within(box).getByText(nothing)).toBeTruthy()
    expect(within(box).queryAllByRole('listitem')).toEqual([])
  })

  it('does not say nothing needs attention while a readable count is above zero', async () => {
    stubApi((url) => (url.startsWith('/api/ledger') ? undefined : answer(url)))
    renderInAzerbaijani(() => {})

    const box = (await screen.findByRole('heading', { level: 3, name: 'Diqqət tələb edir' })).parentElement!
    expect(box.textContent).toBe('Diqqət tələb edir2qaralama qaimə təsdiqlənməyib')
  })

  // A count that failed is not a count of nothing: the box keeps quiet about it (GH #1005).
  it.each([
    ['az', az, 'Diqqət tələb edir', 'Hazırda diqqət tələb edən bir şey yoxdur.', '/api/ledger'],
    ['az', az, 'Diqqət tələb edir', 'Hazırda diqqət tələb edən bir şey yoxdur.', '/api/sales/invoices'],
    ['en', en, 'Needs attention', 'Nothing needs attention right now.', '/api/ledger'],
    ['en', en, 'Needs attention', 'Nothing needs attention right now.', '/api/sales/invoices'],
  ])('does not say in %s that nothing needs attention when a count failed (case %#)', async (locale, messages, heading, nothing, failing) => {
    vi.stubGlobal(
      'fetch',
      vi.fn(async (input: RequestInfo | URL) => {
        const url = String(input)
        if (url.startsWith(failing)) return new Response('', { status: 500 })
        return new Response(JSON.stringify(url.startsWith('/api/sales/invoices') ? [] : answer(url)), { status: 200 })
      }),
    )
    render(
      <IntlProvider locale={locale} messages={messages}>
        <DashboardPage />
      </IntlProvider>,
    )

    // The box is there for the count that was read.
    expect(await screen.findByRole('heading', { level: 3, name: heading })).toBeTruthy()
    expect(screen.queryByText(nothing)).toBeNull()
  })

  // A part the member may not read is refused by the server and left out.
  it('leaves out what the member may not read', async () => {
    stubApi((url) => (url.startsWith('/api/reporting/dashboard') ? { ...dashboard, sales: null } : url.startsWith('/api/sales') ? undefined : []))
    renderInAzerbaijani()

    expect(await screen.findByRole('heading', { level: 3, name: 'Diqqət tələb edir' })).toBeTruthy()
    expect(screen.queryByRole('table')).toBeNull()
    expect(screen.queryByRole('img')).toBeNull()
    expect(screen.getByText('Hazırda diqqət tələb edən bir şey yoxdur.')).toBeTruthy()
  })

  it('has no stock value card without the right to see costs', async () => {
    stubApi((url) =>
      url.startsWith('/api/reporting/dashboard') ? { ...dashboard, stock: { value: null, outOfStockProducts: 2 } } : answer(url),
    )
    renderInAzerbaijani()
    await screen.findByText(az['dashboard.openReceivables'])
    expect(screen.queryByText(az['dashboard.stockValue'])).toBeNull()
  })

  it('lists the part of the stock value that is on the way, by destination', async () => {
    const onTheWay = [
      { warehouseId: 'w1', warehouseName: 'Gənclik', onTheWay: 'to', value: '3.00' },
      { warehouseId: 'w2', warehouseName: 'Mərkəz', onTheWay: 'back', value: '1.00' },
    ]
    stubApi((url) =>
      url.startsWith('/api/reporting/dashboard') ? { ...dashboard, stock: { ...dashboard.stock, onTheWay } } : answer(url),
    )
    renderInAzerbaijani()

    const tile = (await screen.findByText(az['dashboard.stockValue'])).closest('article')!
    expect(within(tile).getByText(az['dashboard.stockValue.included'])).toBeTruthy()
    expect(within(tile).getAllByRole('listitem').map((line) => line.textContent)).toEqual([
      '«Gənclik» anbarına yolda3,00',
      '«Mərkəz» anbarına geri qayıdır1,00',
    ])
  })

  it('reads a past month as of its last day', async () => {
    const fetch = stubApi()
    renderInAzerbaijani()
    const period = await screen.findByRole('combobox')

    fireEvent.change(period, { target: { value: '2026-02' } })

    await waitFor(() => expect(fetch.mock.calls.map(([url]) => String(url))).toContain('/api/reporting/dashboard?asOf=2026-02-28'))
  })

  it('shows the chart figures as a table', async () => {
    stubApi((url) => (url.startsWith('/api/reporting/sales') ? undefined : answer(url)))
    renderInAzerbaijani()

    fireEvent.click(await screen.findByRole('button', { name: 'Cədvəl kimi göstər' }))

    expect(within(screen.getByRole('table')).getByRole('row', { name: /dek 2026/ }).textContent).toBe('dek 202610,00')
    expect(screen.queryByRole('img')).toBeNull()
  })

  // GH #477: the window stays mounted, so coming back to it has to read the figures again.
  it('opens the chart on the newest months where the screen shows only part of it', async () => {
    // jsdom lays nothing out, so the chart is given a width it can be scrolled across.
    const width = vi.spyOn(Element.prototype, 'scrollWidth', 'get').mockReturnValue(544)
    stubApi()
    renderInAzerbaijani()

    const chart = await screen.findByRole('img')

    await waitFor(() => expect(chart.parentElement?.scrollLeft).toBe(544))
    width.mockRestore()
  })

  it('reads the figures again when its window is shown again', async () => {
    let open = '5.00'
    stubApi((url) => (url.startsWith('/api/reporting/dashboard') ? { ...dashboard, receivables: { open, overdue: '1.00' } } : answer(url)))
    const at = (visit: number) => (
      <IntlProvider locale="az" messages={az}>
        <WindowContext.Provider value={{ key: 'dashboard', shown: true, visit }}>
          <DashboardPage />
        </WindowContext.Provider>
      </IntlProvider>
    )
    const { rerender } = render(at(0))
    expect(await screen.findByText(/^5[.,]00/)).toBeTruthy()

    open = '8.00'
    rerender(at(1))

    expect(await screen.findByText(/^8[.,]00/)).toBeTruthy()
  })
})

describe('DashboardPage: the figures wait their turn (ERPCO-738)', () => {
  afterEach(() => {
    cleanup()
    vi.unstubAllGlobals()
  })

  const busy = () =>
    new Response(JSON.stringify({ title: 'Server words', code: 'app.report_busy' }), {
      status: 503,
      headers: { 'Content-Type': 'application/problem+json' },
    })

  /** The figures are answered by `figures`; the rest of the page reads as usual. */
  function stubFigures(figures: (url: string) => Response | Promise<Response>) {
    const fetch = vi.fn(async (input: RequestInfo | URL) => {
      const url = String(input)
      return url.startsWith('/api/reporting/dashboard') ? figures(url) : new Response(JSON.stringify(answer(url)), { status: 200 })
    })
    vi.stubGlobal('fetch', fetch)
    return fetch
  }

  it('shows the rest of the page while the figures are being worked out', async () => {
    stubFigures(() => new Promise<Response>(() => {}))
    renderInAzerbaijani(() => {})

    expect(await screen.findByRole('button', { name: az['dashboard.attention.drafts'] })).toBeTruthy()
    expect(screen.getByRole('heading', { level: 2, name: az['dashboard.title'] })).toBeTruthy()
    expect(screen.getByRole('status').textContent).toBe(az['dashboard.loading'])
    // Grey shapes where the four tiles and the chart will come, not read out (ERPCO-746).
    const tiles = document.querySelector('.dashboard-waiting .tiles')!
    expect(tiles.getAttribute('aria-hidden')).toBe('true')
    expect(tiles.querySelectorAll('.tile')).toHaveLength(4)
    expect(document.querySelector('.dashboard-waiting-trend')!.getAttribute('aria-hidden')).toBe('true')
  })

  it('says above the old figures that new ones are on their way', async () => {
    let held = false
    stubFigures(() => (held ? new Promise<Response>(() => {}) : new Response(JSON.stringify(dashboard), { status: 200 })))
    renderInAzerbaijani()
    await screen.findByText(az['dashboard.openReceivables'])
    expect(screen.queryByText(az['dashboard.loading'])).toBeNull()

    held = true
    fireEvent.click(screen.getByRole('button', { name: az['dashboard.refresh'] }))

    expect(await screen.findByText(az['dashboard.loading'])).toBeTruthy()
    expect(screen.getByText(az['dashboard.openReceivables'])).toBeTruthy()
    expect(document.querySelector('.dashboard-waiting')).toBeNull()
  })

  it('says in place of the figures that their turn did not come, and reads them again on request', async () => {
    let answers = busy
    stubFigures(() => answers())
    renderInAzerbaijani(() => {})

    const said = await screen.findByText(az['refusal.app.report_busy'])
    expect(said.closest('[role]')!.getAttribute('role')).toBe('status')
    expect(said.closest('.state-banner')).toBeTruthy()
    expect(said.closest('.error')).toBeNull()
    expect(screen.queryByRole('alert')).toBeNull()
    expect(screen.queryByText(az['dashboard.loading'])).toBeNull()
    expect(screen.getByRole('heading', { level: 2, name: az['dashboard.title'] })).toBeTruthy()
    expect(await screen.findByRole('button', { name: az['dashboard.attention.drafts'] })).toBeTruthy()

    answers = () => new Response(JSON.stringify(dashboard), { status: 200 })
    fireEvent.click(screen.getByRole('button', { name: az['journal.retry'] }))

    expect(await screen.findByText(az['dashboard.openReceivables'])).toBeTruthy()
    expect(screen.queryByText(az['refusal.app.report_busy'])).toBeNull()
  })

  it('never leaves the figures of another month under the refusal', async () => {
    stubFigures((url) => (url.includes('asOf') ? busy() : new Response(JSON.stringify(dashboard), { status: 200 })))
    renderInAzerbaijani()

    fireEvent.change(await screen.findByRole('combobox'), { target: { value: '2026-02' } })

    expect(await screen.findByText(az['refusal.app.report_busy'])).toBeTruthy()
    expect(screen.queryByText(az['dashboard.openReceivables'])).toBeNull()
    // Nor the other month's date and time beside the chosen one.
    expect(document.querySelector('.dashboard-head .muted')).toBeNull()

    // The month that worked can still be chosen again, and Refresh is there.
    expect(screen.getByRole('button', { name: az['dashboard.refresh'] })).toBeTruthy()
    fireEvent.change(screen.getByRole('combobox'), { target: { value: '' } })

    expect(await screen.findByText(az['dashboard.openReceivables'])).toBeTruthy()
    expect(screen.queryByText(az['refusal.app.report_busy'])).toBeNull()
    expect(document.querySelector('.dashboard-head .muted')).toBeTruthy()
  })

  it('points to the reports when the figures are too much data, where there is no filter', async () => {
    stubFigures(
      () =>
        new Response(JSON.stringify({ code: 'app.report_too_large', title: 'This is too much data for one report.' }), {
          status: 503,
          headers: { 'Content-Type': 'application/problem+json' },
        }),
    )
    renderInAzerbaijani()

    expect((await screen.findByRole('alert')).textContent).toContain(az['dashboard.tooLarge'])
    // Asking again would be refused again (ERPCO-746).
    expect(screen.queryByRole('button', { name: az['journal.retry'] })).toBeNull()
  })

  it('asks for the top customers only after the figures, also on Refresh', async () => {
    let release = () => {}
    let held = false
    const fetch = stubFigures(() => {
      const figures = () => new Response(JSON.stringify(dashboard), { status: 200 })
      if (!held) return figures()
      return new Promise<Response>((resolve) => {
        release = () => resolve(figures())
      })
    })
    renderInAzerbaijani()
    const asked = () => fetch.mock.calls.filter(([input]) => String(input).startsWith('/api/reporting/sales')).length
    await waitFor(() => expect(asked()).toBe(1))

    held = true
    fireEvent.click(screen.getByRole('button', { name: az['dashboard.refresh'] }))
    await new Promise((resolve) => setTimeout(resolve, 20))
    expect(asked()).toBe(1)

    release()
    await waitFor(() => expect(asked()).toBe(2))
  })
})
