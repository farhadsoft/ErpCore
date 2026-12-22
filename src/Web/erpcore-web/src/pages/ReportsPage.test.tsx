import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react'
import { IntlProvider } from 'react-intl'
import { afterEach, describe, expect, it, vi } from 'vitest'
import az from '../locales/az.json'
import type { Reconciliation } from '../reporting/api'
import { ReportsPage } from './ReportsPage'

// This file renders the whole shell, which takes 0.3 to 1.7 s a test alone and several times that on a machine busy with other work;
// the default 5 s limit then cut off tests that were only slow, not stuck. Only the files that do this say so.
vi.setConfig({ testTimeout: 15_000 })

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
    reconciliation,
  },
  receivables: {
    rows: [],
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
      const all = bodies(reconciliation, url.searchParams.get('groupBy') ?? 'customer')
      const body = status === 200 ? all[report as keyof typeof all] : { title: 'Xəta', code: 'reports.failed' }
      return new Response(JSON.stringify(body), { status, headers: { 'Content-Type': 'application/problem+json' } })
    }),
  )
}

function open() {
  render(
    <IntlProvider locale="az" messages={az} defaultLocale="en">
      <ReportsPage />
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
    await waitFor(() => expect(screen.getByRole('alert').textContent).toBe(az[key].replace('{reason}', 'Xəta') + retry))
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
