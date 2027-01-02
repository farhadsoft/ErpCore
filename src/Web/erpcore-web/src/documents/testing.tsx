import { render } from '@testing-library/react'
import type { ReactNode } from 'react'
import { IntlProvider } from 'react-intl'
import { vi } from 'vitest'
import az from '../locales/az.json'
import type { InvoiceDetail } from '../sales/api'

/* What the document tests share: stored documents, a stubbed API that records its calls, and the Azerbaijani catalog. */

export const line = {
  id: 'l-1',
  lineNo: 1,
  productId: 'p-1',
  productName: 'Süd 1 L',
  unitCode: 'L',
  quantity: '2.000',
  unitPrice: '10.00',
  discountPercent: '0',
  vatRateCode: 'STD',
  vatPercent: '18',
  net: '20.00',
  vat: '3.60',
  gross: '23.60',
}

export const stored = (patch: Partial<InvoiceDetail> = {}): InvoiceDetail => ({
  id: 'i-1',
  kind: 'invoice',
  status: 'draft',
  number: null,
  issueDate: '2026-12-05',
  currency: 'AZN',
  buyerName: 'Demo Müştəri MMC',
  customerId: 'c-1',
  saleDate: '2026-12-05',
  dueDate: null,
  warehouseId: 'w-1',
  net: '20.00',
  vat: '3.60',
  gross: '23.60',
  exemptionBasis: null,
  lines: [line],
  version: 3,
  ...patch,
})

export const posted = (patch: Partial<InvoiceDetail> = {}) =>
  stored({ status: 'posted', number: 'INV/2026/000001', ...patch })

/** A preview answer with amounts no other fixture has, so a test can tell where a number came from. */
export const preview = {
  currency: 'AZN',
  net: '111.11',
  vat: '22.22',
  gross: '133.33',
  lines: [{ lineNo: 1, productId: 'p-1', vatRateCode: 'STD', vatPercent: '18', category: 'Taxable', net: '111.11', vat: '22.22', gross: '133.33' }],
  rates: [],
}

export const json = (status: number, body: unknown) =>
  new Response(JSON.stringify(body), { status, headers: { 'Content-Type': 'application/json' } })

export type Call = { method: string; path: string; query: URLSearchParams; body: unknown; key: string | null }

/** Answers `"METHOD /path"` from `answers` (warehouses and a member free to set prices are built in), anything else with 404, and keeps every call. */
export function stubApi(answers: Record<string, () => Response | Promise<Response>> = {}) {
  const calls: Call[] = []
  vi.stubGlobal(
    'fetch',
    vi.fn(async (input: RequestInfo | URL, init?: RequestInit) => {
      // A test about the closed period answers the calendar itself.
      const calendar = answers['GET /api/identity/company/calendar']
      if (String(input).endsWith('/company/calendar')) return calendar ? calendar() : new Response(JSON.stringify({ timeZone: 'Asia/Baku', today: new Date().toISOString().slice(0, 10) }))
      const url = new URL(String(input), window.location.origin)
      const method = init?.method ?? 'GET'
      calls.push({
        method,
        path: url.pathname,
        query: url.searchParams,
        body: typeof init?.body === 'string' ? JSON.parse(init.body) : null,
        key: new Headers(init?.headers).get('Idempotency-Key'),
      })
      const answer = answers[`${method} ${url.pathname}`]
      if (answer) return answer()
      if (url.pathname === '/api/sales/price-rule') return json(200, { rule: 'free' })
      if (url.pathname === '/api/inventory/warehouses') return json(200, [{ id: 'w-1', name: 'Əsas anbar' }])
      return json(404, { title: 'Not stubbed' })
    }),
  )
  return {
    calls,
    sent: (method: string, path: string) => calls.filter((call) => call.method === method && call.path === path),
  }
}

/**
 * jsdom lets a button take the focus behind an open dialog, a real browser does not: the page outside is inert until the
 * dialog is gone. Call it in a test that says where the focus ends up after a dialog closes (GH #1590).
 */
export function refuseFocusBehindDialog() {
  const focus = HTMLElement.prototype.focus
  return vi.spyOn(HTMLElement.prototype, 'focus').mockImplementation(function (this: HTMLElement, options?: FocusOptions) {
    if (!this.closest('[inert], [aria-hidden="true"]')) focus.call(this, options)
  })
}

export function wrap(node: ReactNode) {
  return render(
    <IntlProvider locale="az" messages={az} defaultLocale="en">
      {node}
    </IntlProvider>,
  )
}
