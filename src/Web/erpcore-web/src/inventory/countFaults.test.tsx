import { cleanup, fireEvent, render, screen, within } from '@testing-library/react'
import { IntlProvider } from 'react-intl'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { isEmployeeList, OWN_EMPLOYEES } from '../employees/testing'
import az from '../locales/az.json'
import { resetUnsavedChanges } from '../unsaved'
import { CountForm } from './CountForm'

/* Decision 174: a count's own faults name the row and the product. */

vi.setConfig({ testTimeout: 15_000 })

const loadRecords = vi.hoisted(() => vi.fn())
const pickers = vi.hoisted(() => vi.fn())

vi.mock('../auth/AuthProvider', () => ({
  useAuth: () => ({ user: { userId: 'u-1', email: 'a@example.com', tenantId: 't-a', permissions: ['*'] } }),
}))
vi.mock('../metadata/references', () => ({ loadRecords }))
vi.mock('../documents/ReferenceSelect', () => ({
  ReferenceSelect: (props: unknown) => {
    pickers(props)
    return null
  },
}))
vi.mock('../documents/WarehouseSelect', () => ({ WarehouseSelect: () => null }))

const line = (id: string, productId: string) => ({
  id,
  productId,
  countedQuantity: '8.0000',
  expectedQuantity: null,
  difference: null,
})
const stored = {
  id: 'c-1',
  warehouseId: 'w-1',
  status: 'draft',
  documentId: null,
  lines: [line('l-1', 'p-filter'), line('l-2', 'p-filter')],
}

const json = (body: unknown) => new Response(JSON.stringify(body), { headers: { 'Content-Type': 'application/json' } })
const sent = vi.fn()

beforeEach(() => {
  resetUnsavedChanges()
  loadRecords.mockImplementation(async (_tenant: string, entity: string) =>
    entity === 'product' ? { 'p-filter': { name: 'Filtr YF-104', code: 'FL-1', unit: 'C62' } } : {},
  )
  vi.stubGlobal(
    'fetch',
    vi.fn(async (input: RequestInfo | URL, init?: RequestInit) => {
      if (init?.method && init.method !== 'GET' && !String(input).includes('unposted')) sent(String(input))
      if (isEmployeeList(input)) return json(OWN_EMPLOYEES)
      if (String(input).includes('/api/metadata/records/product?')) return json({ items: [], nextCursor: null })
      if (String(input).includes('unposted')) return json({ total: 0, documents: [] })
      return json(String(input).includes('/counts/') ? stored : [])
    }),
  )
})

afterEach(() => {
  cleanup()
  vi.unstubAllGlobals()
  loadRecords.mockReset()
  pickers.mockReset()
  sent.mockReset()
})

describe("a count's faults (decision 174)", () => {
  it('names the second line of a product counted twice, with the first, and sends nothing', async () => {
    render(
      <IntlProvider locale="az" messages={az} defaultLocale="en">
        <CountForm id="c-1" onClose={() => {}} />
      </IntlProvider>,
    )
    await screen.findAllByText('FL-1', { exact: false })
    await screen.findByRole('toolbar')
    fireEvent.click(within(screen.getByRole('toolbar')).getByRole('button', { name: az['journal.action.post'] }))

    const said = az['stockRefusal.countedTwice']
      .replace('{line}', '2')
      .replace('{hasProduct, select, yes {, {product}} other {}}', ', Filtr YF-104, FL-1')
      .replace('{first}', '1')
    expect(await screen.findByText(said)).toBeTruthy()
    expect(screen.queryByRole('alertdialog')).toBeNull()
    expect(sent).not.toHaveBeenCalled()
  })

  it('offers only goods to count', async () => {
    render(
      <IntlProvider locale="az" messages={az} defaultLocale="en">
        <CountForm id={null} onClose={() => {}} />
      </IntlProvider>,
    )
    await screen.findByRole('toolbar')
    await vi.waitFor(() =>
      expect(pickers).toHaveBeenCalledWith(
        expect.objectContaining({ entity: 'product', only: { field: 'kind', value: 'goods' } }),
      ),
    )
  })
})
