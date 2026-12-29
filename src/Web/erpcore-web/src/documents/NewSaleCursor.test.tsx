import { act, cleanup, render, screen, waitFor } from '@testing-library/react'
import { IntlProvider } from 'react-intl'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import az from '../locales/az.json'
import { resetUnsavedChanges } from '../unsaved'
import { InvoiceForm } from './InvoiceForm'
import { json, stored } from './testing'

/* The shop and its buyer are filled in by themselves, so the next thing typed is the goods (GH #1590). The product field is the
   real one here: the cursor has to be in what the cashier types into. */

vi.mock('../auth/AuthProvider', () => ({
  useAuth: () => ({
    user: { userId: 'u-1', tenantId: 't-a', permissions: ['sales.write', 'sales.post', 'parties.read', 'payments.write'] },
  }),
}))

const NIZAMI = 'Pərakəndə alıcı, Nizami'
const buyers = [{ id: 'r-1', name: NIZAMI, warehouseId: 'w-1', offered: true }]
const today = () => new Date().toISOString().slice(0, 10)

function stubApi(answers: Record<string, () => Response | Promise<Response>> = {}) {
  vi.stubGlobal(
    'fetch',
    vi.fn(async (input: RequestInfo | URL, init?: RequestInit) => {
      if (String(input).endsWith('/company/calendar')) return json(200, { timeZone: 'Asia/Baku', today: today() })
      const url = new URL(String(input), 'http://localhost')
      const answer = answers[`${init?.method ?? 'GET'} ${url.pathname}`]
      if (answer) return answer()
      if (url.pathname === '/api/inventory/warehouses') return json(200, [{ id: 'w-1', name: 'Nizami' }])
      if (url.pathname === '/api/parties/retail-buyers') return json(200, buyers)
      return json(404, { title: 'Not found' })
    }),
  )
}

const open = (id: string | null) =>
  render(
    <IntlProvider locale="az" messages={az} defaultLocale="en">
      <InvoiceForm id={id} onClose={() => undefined} />
    </IntlProvider>,
  )

const goods = () => screen.getByRole('combobox', { name: `${az['form.line.product']} 1` })
const filled = () => screen.findByDisplayValue(NIZAMI)

beforeEach(() => resetUnsavedChanges())
afterEach(() => {
  cleanup()
  localStorage.clear()
  vi.unstubAllGlobals()
})

describe('the cursor of a new sale', () => {
  it('is in the first product field once the walk-in buyer is filled in', async () => {
    stubApi()
    open(null)

    await filled()
    await waitFor(() => expect(document.activeElement).toBe(goods()))
  })

  // The phone sheet reorders what stands in `.sale-lines`, so the line is on the first screen (ERPCO-888).
  it('keeps the line in the part of the form the phone sheet reorders', async () => {
    stubApi()
    open(null)

    await filled()
    expect(goods().closest('.sale-lines')?.getAttribute('role')).toBe('tabpanel')
  })

  it('stays in a field the person is already in', async () => {
    let answer: (response: Response) => void = () => undefined
    stubApi({ 'GET /api/parties/retail-buyers': () => new Promise<Response>((resolve) => (answer = resolve)) })
    open(null)
    const date = await screen.findByLabelText<HTMLInputElement>(az['form.field.issueDate'])
    date.focus()

    await act(async () => answer(json(200, buyers)))
    await filled()
    expect(document.activeElement).toBe(date)
  })

  it('is left alone on a phone, whose keyboard would cover the screen', async () => {
    vi.stubGlobal('matchMedia', () => ({ matches: true, addEventListener: () => undefined, removeEventListener: () => undefined }))
    stubApi()
    open(null)

    await filled()
    expect(document.activeElement).toBe(document.body)
  })

  it('is left alone on a saved draft', async () => {
    stubApi({ 'GET /api/sales/invoices/i-1': () => json(200, stored({ customerId: 'r-1', buyerName: NIZAMI, warehouseId: 'w-1' })) })
    open('i-1')

    await filled()
    await waitFor(() => expect(document.querySelector('.retail-wide')).not.toBeNull())
    expect(document.activeElement).toBe(document.body)
  })
})
