import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react'
import { IntlProvider } from 'react-intl'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import az from '../locales/az.json'
import type { RecordSummary } from '../metadata/references'
import { resetUnsavedChanges } from '../unsaved'
import { CountForm } from './CountForm'
import { isEmployeeList, OWN_EMPLOYEES } from '../employees/testing'

/* GH #990: a reopened count names its lines only once the products are read, so Yes waits for that. */

vi.setConfig({ testTimeout: 15_000 })

const loadRecords = vi.hoisted(() => vi.fn())

vi.mock('../auth/AuthProvider', () => ({
  useAuth: () => ({ user: { userId: 'u-1', email: 'a@example.com', tenantId: 't-a', permissions: ['*'] } }),
}))
vi.mock('../metadata/references', () => ({ loadRecords }))
vi.mock('../documents/ReferenceSelect', () => ({ ReferenceSelect: () => null }))
vi.mock('../documents/WarehouseSelect', () => ({ WarehouseSelect: () => null }))

const stored = {
  id: 'c-1',
  warehouseId: 'w-1',
  status: 'draft',
  documentId: null,
  lines: [{ id: 'l-1', productId: 'p-filter', countedQuantity: '114.0000', expectedQuantity: null, difference: null }],
}
const products: Record<string, RecordSummary> = { 'p-filter': { name: 'Filtr YF-104', code: 'FL-1', unit: 'C62' } }

const json = (body: unknown) => new Response(JSON.stringify(body), { headers: { 'Content-Type': 'application/json' } })

beforeEach(() => {
  resetUnsavedChanges()
  vi.stubGlobal(
    'fetch',
    vi.fn(async (input: RequestInfo | URL) => {
      if (isEmployeeList(input)) return json(OWN_EMPLOYEES)
      if (String(input).endsWith('/api/inventory/counts/unposted-documents')) return json({ total: 0, documents: [] })
      // The question before a count is posted reads the warehouse (ERPCO-805): it holds nothing here.
      if (String(input).includes('/api/metadata/records/product?')) return json({ items: [], nextCursor: null })
      if (String(input).includes('/api/inventory/stock?')) return json([])
      if (String(input).includes('/api/inventory/stock/goods?')) return json([])
      return json(String(input).includes('/counts/') ? stored : [])
    }),
  )
})

afterEach(() => {
  cleanup()
  vi.unstubAllGlobals()
  loadRecords.mockReset()
})

async function askReopened() {
  render(
    <IntlProvider locale="az" messages={az} defaultLocale="en">
      <CountForm id="c-1" onClose={() => {}} />
    </IntlProvider>,
  )
  fireEvent.click(within(await screen.findByRole('toolbar')).getByRole('button', { name: az['journal.action.post'] }))
  return within(screen.getByRole('alertdialog'))
}

const yes = () => screen.getByRole<HTMLButtonElement>('button', { name: az['journal.confirm.yes'] })
const lineText = () => screen.getByRole('group', { name: az['confirm.post.list'] }).textContent

describe('the question before a reopened count is posted (GH #990)', () => {
  it('keeps Yes off until the products of its lines are read', async () => {
    let answer: (found: Record<string, RecordSummary>) => void = () => {}
    loadRecords.mockReturnValue(new Promise((resolve) => (answer = resolve)))

    const question = await askReopened()

    expect(yes().disabled).toBe(true)
    expect(question.getByRole('status').textContent).toBe(az['confirm.post.loading'])

    answer(products)

    await waitFor(() => expect(yes().disabled).toBe(false))
    expect(lineText()).toContain('Filtr YF-104')
  })

  it('says the lines could not be loaded and reads them again', async () => {
    loadRecords.mockRejectedValueOnce(new Error('offline')).mockResolvedValue(products)

    const question = await askReopened()

    expect((await question.findByRole('alert')).textContent).toBe(az['confirm.post.loadError'])
    expect(yes().disabled).toBe(true)

    fireEvent.click(question.getByRole('button', { name: az['journal.retry'] }))

    await waitFor(() => expect(yes().disabled).toBe(false))
    expect(lineText()).toContain('Filtr YF-104')
    expect(loadRecords).toHaveBeenCalledTimes(2)
  })
})
