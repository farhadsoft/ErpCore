import { readFileSync } from 'node:fs'
import { fileURLToPath } from 'node:url'
import { cleanup, render, screen } from '@testing-library/react'
import type { ReactNode } from 'react'
import { IntlProvider } from 'react-intl'
import { afterEach, describe, expect, it, vi } from 'vitest'
import { AccountCard } from '../ledger/AccountCard'
import az from '../locales/az.json'
import { mediaBlock } from '../testingCss'
import { ReportsPage } from './ReportsPage'

vi.mock('../auth/AuthProvider', () => ({ useAuth: () => ({ user: { permissions: ['*'] } }) }))

/*
 * GH #824: on a phone a report's line is a card. jsdom applies no media query, so what each cell says about itself is
 * read from the page, and the rules that use it are read from the stylesheet.
 */

// The first test of a file loads the whole page: slow on a busy machine, not stuck (GH #809).
vi.setConfig({ testTimeout: 15_000 })

// The path goes through a variable: Vite rewrites a literal `new URL(…, import.meta.url)` into an asset address.
const read = (path: string) => readFileSync(fileURLToPath(new URL(path, import.meta.url)), 'utf8')

const totals = { net: '10.00', vat: '1.80', gross: '11.80' }

const bodies: Record<string, unknown> = {
  '/api/reporting/sales': {
    groupBy: 'customer',
    rows: [{ key: '1', label: 'Bakı MMC', ...totals, quantity: '12', unit: 'C62' }],
    totals: { ...totals, quantity: null, unit: null },
  },
  '/api/reporting/receivables': {
    rows: [
      { customerId: '1', customerName: 'Bakı MMC', current: '0.00', days1To30: '354.00', days31To60: '0', days61To90: '0', over90: '0', creditBalance: '-60.00', total: '294.00' },
    ],
    oldAdvances: { total: '0.00', rows: [] },
    totals: { current: '0.00', days1To30: '354.00', days31To60: '0', days61To90: '0', over90: '0', creditBalance: '-60.00', total: '294.00' },
  },
  '/api/reporting/stock': {
    groupBy: 'warehouse',
    currency: 'AZN',
    groups: [{ id: 'w', name: 'Əsas anbar', quantity: null, unit: null, reserved: null, free: null, value: '30.00' }],
    rows: [{ warehouseId: 'w', warehouseName: 'Əsas anbar', productId: 'p', productName: 'Çay', quantity: '917', unit: 'C62', reserved: '30', free: '887', value: '30.00' }],
    totalQuantity: null,
    totalUnit: null,
    totalReserved: null,
    totalFree: null,
    totalValue: '30.00',
    nextCursor: null,
  },
  '/api/ledger/accounts': [],
}

function stub() {
  vi.stubGlobal(
    'fetch',
    vi.fn(async (input: RequestInfo | URL) => {
      const url = new URL(String(input), 'http://localhost')
      return new Response(JSON.stringify(bodies[url.pathname] ?? []), { status: 200 })
    }),
  )
}

const show = (page: ReactNode) =>
  render(
    <IntlProvider locale="az" messages={az} defaultLocale="en">
      {page}
    </IntlProvider>,
  )

/** What each cell of a row tells the phone layout: its place, its label and whether it is left out. */
const cells = (row: Element) =>
  [...row.children].map((cell) => ({
    card: cell.getAttribute('data-card'),
    label: cell.getAttribute('data-label'),
    empty: cell.hasAttribute('data-empty'),
  }))

const cell = (card: string | null, label: string | null = null, empty = false) => ({ card, label, empty })
const rowsOf = (table: Element) => [...table.querySelectorAll('tbody tr, tfoot tr')]
const table = async () => (await screen.findByRole('table')) as HTMLTableElement
const unit = az['unit.C62']

describe('a report line on a phone', () => {
  afterEach(() => {
    cleanup()
    vi.unstubAllGlobals()
  })

  it('names the two ends of a sales line and labels its other figures, the total too', async () => {
    stub()
    show(<ReportsPage />)
    const report = await table()
    expect(report.hasAttribute('data-cards')).toBe(true)

    const line = [
      cell('title'),
      cell(null, az['reports.column.net']),
      cell(null, az['reports.column.vat']),
      cell('aside'),
      cell(null, az['reports.column.quantity']),
    ]
    expect(rowsOf(report).map(cells)).toEqual([line, line])
    expect([...report.querySelectorAll('thead th')].map((th) => th.getAttribute('data-card'))).toEqual(['title', null, null, 'aside', null])
  })

  it('leaves the empty age buckets off a customer line and keeps all six on the total', async () => {
    stub()
    show(<ReportsPage initialTab="receivables" />)
    const [customer, total] = rowsOf(await table()).map(cells)
    const labels = [az['reports.column.current'], '1–30 gün', '31–60 gün', '61–90 gün', '90+ gün', az['reports.column.creditBalance']]

    expect(customer).toEqual([
      cell('title'),
      ...labels.map((label, index) => cell(null, label, index !== 1 && index !== 5)),
      cell('aside'),
    ])
    expect(total).toEqual([cell('title'), ...labels.map((label) => cell(null, label)), cell('aside')])
  })

  it("puts a stock line's unit in the quantity's label, and none where the units differ", async () => {
    stub()
    show(<ReportsPage initialTab="stock" />)
    const report = await table()
    const [group, detail, total] = rowsOf(report)
    const { 'reports.column.quantity': quantity, 'reports.column.reserved': reserved, 'reports.column.free': free } = az

    const mixed = [cell('title'), cell(null, quantity), cell(null, reserved), cell(null, free), cell('aside')]
    expect(cells(group)).toEqual(mixed)
    expect(cells(total)).toEqual(mixed)
    expect(cells(detail)).toEqual([cell('title'), cell(null, `${quantity}, ${unit}`), cell(null, reserved), cell(null, free), cell('aside')])
    // The desktop cell keeps its unit; the phone hides it by this class.
    expect([...detail.querySelectorAll('.unit')].map((element) => element.textContent)).toEqual([` ${unit}`, ` ${unit}`, ` ${unit}`])
    expect(detail.children[1].textContent).toMatch(new RegExp(`^917\\S* ${unit}$`))
  })

  it('keeps the table roles once the rows are laid out as cards', async () => {
    stub()
    show(<ReportsPage />)
    const report = await table()
    expect(report.getAttribute('role')).toBe('table')
    expect(report.querySelector('tbody tr')?.getAttribute('role')).toBe('row')
    expect(report.querySelector('tbody td')?.getAttribute('role')).toBe('cell')
    expect(report.querySelector('thead th')?.getAttribute('role')).toBe('columnheader')
  })

  it("marks the account card's account box to fill its card", async () => {
    stub()
    show(<AccountCard />)
    const account = await screen.findByRole('combobox', { name: az['movements.account'] })
    expect(account.closest('label')?.classList.contains('account-pick')).toBe(true)
  })
})

describe('the phone rules for reports', () => {
  // The one media block of the file holds them; without these the widest table is 789 px in a 356 px box.
  const phone = mediaBlock(read('../styles/phone.css'))
  const report = '\\.report-page \\.report-paper table\\[data-cards\\]'

  it.each([
    ['lays the table out as blocks', `${report},\\s*${report} :is\\(thead, tbody, tfoot\\)\\s*\\{\\s*display: block;`],
    ['wraps a line of the report', `${report} tr\\s*\\{[^}]*display: flex;[^}]*flex-wrap: wrap;`],
    ['prints each label', `${report} tr > \\[data-label\\]::before\\s*\\{[^}]*content: attr\\(data-label\\)`],
    ['leaves empty figures out', `${report} tr > \\[data-empty\\]\\s*\\{\\s*display: none;`],
    ['holds the total at the foot', `${report} :is\\(tbody tr\\.total, tfoot\\)\\s*\\{\\s*position: sticky;`],
    ['lets the total stick', '\\.report-page \\.report-paper:has\\(> table\\[data-cards\\]\\)\\s*\\{\\s*overflow: visible;'],
    ['fills the card with the account box', 'label\\.account-pick select\\s*\\{[^}]*inline-size: 100%;'],
  ])('%s', (_, rule) => {
    expect(phone).toMatch(new RegExp(rule))
  })

  it('keeps a column name the phone does not draw where a screen reader finds it', () => {
    const rule = new RegExp(`${report} thead th:not\\(\\[data-card\\]\\)\\s*\\{([^}]*)\\}`).exec(phone)?.[1]
    expect(rule).toMatch(/position: absolute;/)
    expect(rule).toMatch(/clip-path: inset\(50%\);/)
    expect(rule).not.toMatch(/display: none/)
  })

  it('leaves the other report tables their sideways scroll', () => {
    // The trial balance and the account card are still plain tables: nothing may take their scroll box away.
    expect(phone).not.toMatch(/\.report-page \.report-paper\s*\{[^}]*overflow: visible/)
  })
})
