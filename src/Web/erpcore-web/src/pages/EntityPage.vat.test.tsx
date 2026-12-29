import { cleanup, fireEvent, render, screen, waitFor } from '@testing-library/react'
import { IntlProvider } from 'react-intl'
import { afterEach, describe, expect, it, vi } from 'vitest'
import az from '../locales/az.json'
import { InWindows } from '../documents/testingWindows'
import { EntityPage } from './EntityPage'

vi.mock('../auth/AuthProvider', () => ({
  useAuth: () => ({ user: { userId: 'u-1', email: 'a@example.com', tenantId: 't-a', permissions: ['*'] } }),
}))

// The product form's VAT rate is a choice over the company's rates, not a free text box (GH #771).
const definition = {
  name: 'product',
  label: { en: 'Product' },
  fields: [
    { name: 'code', type: 'string', label: { en: 'Code' } },
    { name: 'name', type: 'string', label: { en: 'Name' }, required: true, filterable: true },
    { name: 'vatRate', type: 'string', label: { en: 'VAT rate', az: 'ƏDV dərəcəsi' }, required: true, maxLength: 8 },
    { name: 'isActive', type: 'boolean', label: { en: 'Active' } },
  ],
}

const rate = (code: string, percent: number, extra: object = {}) => ({
  code,
  percent,
  category: 'Taxable',
  label: code === 'STD' ? 'Standard' : code === 'RED' ? 'Reduced 8%' : 'Old',
  validFrom: '2020-01-01',
  validTo: null,
  isEnabled: true,
  isDefault: false,
  ...extra,
})

const rates = [
  rate('STD', 18, { isDefault: true }),
  rate('RED', 8),
  rate('OLD', 12, { isEnabled: false }),
  rate('EXP', 5, { validTo: '2020-12-31' }),
  rate('NEW', 6, { validFrom: '2999-01-01' }),
]

const json = (body: unknown, status = 200) =>
  new Response(JSON.stringify(body), { status, headers: { 'Content-Type': 'application/json' } })

function stub(options: { vatRates?: unknown; heldRate?: string; rates?: unknown; payer?: boolean } = {}) {
  const writes: { method: string; url: string; body: Record<string, unknown> }[] = []
  const stored = { id: 'p-1', version: 3, data: { code: 'A-1', name: 'Alma', vatRate: options.heldRate ?? 'STD', isActive: true } }
  vi.stubGlobal(
    'fetch',
    vi.fn(async (input: RequestInfo | URL, init?: RequestInit) => {
      if (String(input).endsWith('/company/calendar')) return new Response(JSON.stringify({ timeZone: 'Asia/Baku', today: new Date().toISOString().slice(0, 10) }))
      const url = new URL(String(input), 'http://localhost')
      const method = init?.method ?? 'GET'
      if (method !== 'GET') {
        writes.push({ method, url: url.pathname, body: JSON.parse(String(init?.body)) as Record<string, unknown> })
        return json({ ...stored, version: 4 })
      }
      if (url.pathname === '/api/sales/vat-status') return json({ isVatPayer: options.payer ?? true })
      if (url.pathname === '/api/catalog/vat-rates') return options.vatRates === undefined ? json(options.rates ?? rates) : json({}, 500)
      if (url.pathname === '/api/metadata/entities/product') return json(definition)
      if (url.pathname === '/api/metadata/records/product/p-1') return json(stored)
      if (url.pathname === '/api/catalog/price-lists') return json([])
      return json({ items: [stored], nextCursor: null })
    }),
  )
  return writes
}

function renderPage(initialRecordId?: string) {
  render(
    <IntlProvider locale="az" messages={az} defaultLocale="en">
      <InWindows first={initialRecordId ? { type: 'product', id: initialRecordId } : undefined}>
        <EntityPage entity="product" />
      </InWindows>
    </IntlProvider>,
  )
}

afterEach(() => {
  cleanup()
  vi.unstubAllGlobals()
})

const select = async () => (await screen.findByLabelText(/ƏDV dərəcəsi/)) as HTMLSelectElement
const optionTexts = (box: HTMLSelectElement) => Array.from(box.options).map((option) => option.textContent)

describe('the product form VAT rate', () => {
  it('offers the enabled rates by name and percent, with the standard rate chosen on a new product', async () => {
    stub()
    renderPage()
    fireEvent.click(await screen.findByRole('button', { name: new RegExp(`^(\\+ )?${az['journal.action.create']}$`) }))

    const box = await select()
    expect(box.tagName).toBe('SELECT')
    expect(optionTexts(box).filter(Boolean)).toEqual(['Standard · 18%', 'Reduced 8%'])
    expect(box.value).toBe('STD')
  })

  it('keeps a turned-off rate, marked, on a product that holds it, and saves it unchanged', async () => {
    const writes = stub({ heldRate: 'OLD' })
    renderPage('p-1')

    const box = await select()
    expect(optionTexts(box).filter(Boolean)).toEqual(['Standard · 18%', 'Reduced 8%', `Old · 12% (${az['product.vatRate.notInForce']})`])
    expect(box.value).toBe('OLD')

    fireEvent.click(screen.getByRole('button', { name: az['record.save'] }))
    await waitFor(() => expect(writes).toHaveLength(1))
    expect(writes[0].body).toMatchObject({ data: { vatRate: 'OLD' } })
  })

  it('marks a rate that is turned on but out of its dates "not in force" on a product that holds it', async () => {
    stub({ heldRate: 'EXP' })
    renderPage('p-1')

    const box = await select()
    expect(optionTexts(box).filter(Boolean)).toEqual(['Standard · 18%', 'Reduced 8%', `Old · 5% (${az['product.vatRate.notInForce']})`])
    expect(box.value).toBe('EXP')
  })

  it('does not offer a turned-off rate to a product that does not hold it', async () => {
    stub({ heldRate: 'RED' })
    renderPage('p-1')

    const box = await select()
    expect(optionTexts(box).join('|')).not.toContain('Old')
    expect(box.value).toBe('RED')
  })

  it('does not preselect a default rate that is no longer in force', async () => {
    stub({ rates: [rate('STD', 18, { isDefault: true, validTo: '2020-12-31' }), rate('RED', 8)] })
    renderPage()
    fireEvent.click(await screen.findByRole('button', { name: new RegExp(`^(\\+ )?${az['journal.action.create']}$`) }))

    expect((await select()).value).toBe('')
  })

  it('does not offer a rate that is not in force today, which the server would refuse', async () => {
    stub()
    renderPage('p-1')

    const texts = optionTexts(await select()).join('|')
    expect(texts).not.toContain('5%')
    expect(texts).not.toContain('6%')
  })

  it('falls back to the text box when the rates cannot be read, so the product still opens', async () => {
    stub({ vatRates: 'unreadable' })
    renderPage('p-1')

    const box = (await screen.findByLabelText(/ƏDV dərəcəsi/)) as HTMLInputElement
    expect(box.tagName).toBe('INPUT')
    expect(box.value).toBe('STD')
  })

  it('names each rate in the product list, a turned-off one too, and never shows the code', async () => {
    stub({ heldRate: 'OLD' })
    renderPage()

    expect(await screen.findByText('Old · 12%')).toBeTruthy()
    expect(screen.queryByText('OLD')).toBeNull()
  })
})

describe('the product list (ERPCO-882)', () => {
  it('shows no VAT rate in a company that pays no VAT', async () => {
    stub({ payer: false })
    renderPage()

    expect(await screen.findByText('Alma')).toBeTruthy()
    await waitFor(() => expect(screen.queryByRole('columnheader', { name: /ƏDV dərəcəsi/ })).toBeNull())
    expect(screen.queryByText('Standard · 18%')).toBeNull()
  })

  it('opens with the cursor in its search', async () => {
    stub()
    renderPage()

    await screen.findByText('Alma')
    expect(document.activeElement).toBe(screen.getByRole('searchbox'))
  })

  it('creates a product on Ins while the cursor is in the search', async () => {
    stub()
    renderPage()

    await screen.findByText('Alma')
    fireEvent.keyDown(screen.getByRole('searchbox'), { key: 'Insert' })
    expect((await select()).value).toBe('STD')
  })

  it('opens the selected product on F2 from the search, and leaves Delete to the field', async () => {
    stub({ heldRate: 'RED' })
    renderPage()

    fireEvent.click((await screen.findByText('Alma')).closest('tr')!)
    const search = screen.getByRole('searchbox')
    // Not cancelled: the field still deletes its own text.
    expect(fireEvent.keyDown(search, { key: 'Delete' })).toBe(true)
    expect(screen.queryByRole('alertdialog')).toBeNull()
    fireEvent.keyDown(search, { key: 'F2' })
    expect((await select()).value).toBe('RED')
  })

  it('leaves the cursor alone on a phone, where the keyboard would cover the list', async () => {
    vi.stubGlobal('matchMedia', (query: string) => ({
      matches: query === 'screen and (max-width: 600px)',
      addEventListener: () => undefined,
      removeEventListener: () => undefined,
    }))
    stub()
    renderPage()

    await screen.findByText('Alma')
    expect(document.activeElement).not.toBe(screen.getByRole('searchbox'))
  })
})
