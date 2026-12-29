import { cleanup, render, screen, waitFor } from '@testing-library/react'
import { readFileSync } from 'node:fs'
import { fileURLToPath } from 'node:url'
import { IntlProvider } from 'react-intl'
import { afterEach, describe, expect, it, vi } from 'vitest'
import az from '../locales/az.json'
import { CountsJournal } from './CountsJournal'
import { StockDocumentsJournal } from './StockDocumentsJournal'

const read = (path: string) => readFileSync(fileURLToPath(new URL(path, import.meta.url)), 'utf8')

// jsdom applies no media query and lays nothing out, so the phone rules are read from the stylesheet (GH #1005).
describe('the second walk on a phone', () => {
  it('lets the price table of a product card wrap its column names', () => {
    expect(read('../styles/phone.css')).toMatch(/\.product-prices \.journal \.journal-table thead th\s*\{\s*white-space: normal;/)
  })

  it('stands the saved message above the pinned bar', () => {
    const phone = read('../styles/phone.css')
    // The bar's measured height with its gaps (ERPCO-810); before it is measured, over a bar 62 px tall and 12 px up.
    const offset = /\.document \.toast\s*\{\s*inset-block-end: var\(--pinned-bar, (\d+)px\);/.exec(phone)?.[1]
    expect(Number(offset)).toBeGreaterThan(74)
  })
})

const row = (n: number, comment: string | null) => ({
  id: `d-${n}`,
  number: `MD/2026/000${n}`,
  documentDate: '2026-12-23',
  status: 'posted',
  warehouseId: 'w-1',
  targetWarehouseId: null,
  lineCount: 1,
  comment,
})

describe('a stock document card on a phone', () => {
  afterEach(() => {
    cleanup()
    vi.unstubAllGlobals()
  })

  it('leaves out the bare line count and an empty comment', async () => {
    vi.stubGlobal(
      'fetch',
      vi.fn(async (input: RequestInfo | URL) =>
        new Response(
          JSON.stringify(
            String(input).includes('/api/inventory/documents/drafts')
              ? { items: [], nextCursor: null }
              : String(input).includes('/api/inventory/documents')
              ? { items: [row(1, null), row(2, 'Təcili')], nextCursor: null }
              : [],
          ),
          { status: 200, headers: { 'Content-Type': 'application/json' } },
        ),
      ),
    )
    render(
      <IntlProvider locale="az" messages={az} defaultLocale="en">
        <StockDocumentsJournal kind="receipt" onOpen={() => undefined} onCreate={() => undefined} />
      </IntlProvider>,
    )

    await waitFor(() => expect(screen.getByText('MD/2026/0002')).toBeTruthy())
    const rows = Array.from(document.querySelectorAll('tbody tr'))
    const cell = (at: number, label: string) => rows[at].querySelector(`td[data-label="${label}"]`)!
    expect(rows.map((_, at) => cell(at, 'Sətir sayı').getAttribute('data-card'))).toEqual(['skip', 'skip'])
    expect(rows.map((_, at) => cell(at, 'Şərh').hasAttribute('data-empty'))).toEqual([true, false])
    expect(cell(1, 'Şərh').textContent).toBe('Təcili')
    // What the two marks mean on a phone.
    expect(read('../styles/phone.css')).toMatch(/td:is\(\[data-card='skip'\], \[data-empty\]\):not\(\[data-card='title'\]\)\s*\{\s*display: none;/)
  })

  it('leaves the line count off a stocktaking card too', async () => {
    vi.stubGlobal(
      'fetch',
      vi.fn(async (input: RequestInfo | URL) =>
        new Response(
          JSON.stringify(
            String(input).includes('/api/inventory/counts')
              ? [{ ...row(1, null), createdAt: '2026-12-23T08:00:00Z' }]
              : [],
          ),
          { status: 200, headers: { 'Content-Type': 'application/json' } },
        ),
      ),
    )
    render(
      <IntlProvider locale="az" messages={az} defaultLocale="en">
        <CountsJournal onOpen={() => undefined} onCreate={() => undefined} />
      </IntlProvider>,
    )

    await waitFor(() => expect(screen.getByText('MD/2026/0001')).toBeTruthy())
    expect(document.querySelector('td[data-label="Sətir sayı"]')!.getAttribute('data-card')).toBe('skip')
  })
})
