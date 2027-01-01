import { act, cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react'
import { IntlProvider } from 'react-intl'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { StockPostingForm } from '../inventory/StockPostingForm'
import az from '../locales/az.json'
import { resetUnsavedChanges } from '../unsaved'
import { keepEntry, keptEntries, keptText, type KeptEntry } from './store'

/* ERPCO-1037: opening stock typed on a phone survives a reload of the page (decision 222). */

vi.setConfig({ testTimeout: 15_000 })

const auth = vi.hoisted(() => ({ userId: 'u-1' }))

vi.mock('../auth/AuthProvider', () => ({
  useAuth: () => ({ user: { userId: auth.userId, email: 'a@example.com', tenantId: 't-a', permissions: ['*'] } }),
}))

vi.mock('../metadata/useRecordNames', () => ({ useRecordSummaries: () => ({ 'p-detail': { name: 'Detal', code: 'DT-1', unit: 'C62' } }) }))

vi.mock('../documents/ReferenceSelect', () => ({
  ReferenceSelect: ({
    ariaLabel,
    value,
    onChange,
  }: {
    ariaLabel: string
    value: string
    onChange: (id: string, label: string) => void
  }) => (
    <select aria-label={ariaLabel} value={value} onChange={(event) => onChange(event.target.value, 'Detal')}>
      <option value="">-</option>
      <option value="p-detail">Detal</option>
    </select>
  ),
}))

vi.mock('../documents/WarehouseSelect', () => ({
  WarehouseSelect: ({
    ariaLabel,
    value,
    onChange,
  }: {
    ariaLabel: string
    value: string
    onChange: (id: string, label: string) => void
  }) => (
    <select aria-label={ariaLabel} value={value} onChange={(event) => onChange(event.target.value, 'Əsas anbar')}>
      <option value="">-</option>
      <option value="w-1">Əsas anbar</option>
    </select>
  ),
}))

const json = (status: number, body: unknown) =>
  new Response(JSON.stringify(body), { status, headers: { 'Content-Type': 'application/json' } })

type Sent = { body: unknown; key: string | null }
let sent: Sent[] = []
let answer: () => Response

beforeEach(() => {
  resetUnsavedChanges()
  localStorage.clear()
  auth.userId = 'u-1'
  sent = []
  answer = () => json(200, { number: 'IQ/2026/0001', documentDate: '2025-03-01', movements: [] })
  vi.stubGlobal(
    'fetch',
    vi.fn(async (input: RequestInfo | URL, init?: RequestInit) => {
      const { pathname } = new URL(String(input), window.location.origin)
      if (init?.method === 'POST') {
        sent.push({ body: JSON.parse(String(init.body)), key: new Headers(init.headers).get('Idempotency-Key') })
        return answer()
      }
      if (pathname === '/api/identity/company') return json(200, { baseCurrency: 'AZN' })
      if (pathname === '/api/identity/company/calendar') return json(200, { today: '2025-03-17' })
      if (pathname === '/api/inventory/warehouses') return json(200, [{ id: 'w-1', name: 'Əsas anbar', isActive: true }])
      return json(404, { title: 'Not stubbed' })
    }),
  )
})

afterEach(() => {
  cleanup()
  vi.unstubAllGlobals()
})

const show = () =>
  render(
    <IntlProvider locale="az" messages={az} defaultLocale="en">
      <StockPostingForm kind="opening" onClose={() => {}} />
    </IntlProvider>,
  )

/** The page is loaded again: what is on screen goes, what the device holds stays. */
async function reload() {
  cleanup()
  await act(async () => {})
  resetUnsavedChanges()
  return show()
}

const quantity = () => screen.getByLabelText<HTMLInputElement>(`${az['posting.quantity']} (sətir 1)`)
const date = () => screen.getByLabelText<HTMLInputElement>(az['journal.column.date'])
const type = (label: string, value: string) => fireEvent.change(screen.getByLabelText(label), { target: { value } })
const press = (name: string) => fireEvent.click(screen.getByRole('button', { name }))
const entries = () => keptEntries(keptText('u-1.t-a'))

async function fill() {
  await waitFor(() => expect(date().max).toBe('2025-03-17'))
  type(az['journal.column.date'], '2025-03-01')
  type(az['form.field.warehouse'], 'w-1')
  type(`${az['form.line.product']} (sətir 1)`, 'p-detail')
  type(`${az['posting.quantity']} (sətir 1)`, '100')
  type(`${az['posting.unitCost']} (sətir 1)`, '2')
}

const post = () => {
  press(az['journal.action.post'])
  press(az['journal.confirm.yes'])
}

/** The strip of the one unfinished entry. */
const strip = () => screen.findByRole('region', { name: az['kept.opening'] })
const carryOn = async () => fireEvent.click(within(await strip()).getByRole('button', { name: az['kept.continue'] }))

describe('kept opening stock', () => {
  it('is offered on the empty form after a reload and comes back as typed', async () => {
    show()
    await fill()
    expect(screen.getByText(az['kept.status'])).toBeTruthy()

    await reload()
    expect(quantity().value).toBe('')
    expect((await strip()).textContent).toContain('Əsas anbar')
    await carryOn()

    await waitFor(() => expect(quantity().value).toBe('100'))
    expect(date().value).toBe('2025-03-01')
    expect(screen.queryByRole('region', { name: az['kept.opening'] })).toBeNull()
  })

  it('sends the same request again under the same key when the answer was lost before the reload', async () => {
    answer = () => {
      throw new TypeError('network')
    }
    show()
    await fill()
    post()
    await waitFor(() => expect(sent).toHaveLength(1))
    expect(entries()[0].keys.map(([, key]) => key)).toEqual([sent[0].key])

    await reload()
    await carryOn()
    await waitFor(() => expect(quantity().value).toBe('100'))
    answer = () => json(200, { number: 'IQ/2026/0001', documentDate: '2025-03-01', movements: [] })
    post()

    await waitFor(() => expect(sent).toHaveLength(2))
    expect(sent[1]).toEqual(sent[0])
    await waitFor(() => expect(entries()).toHaveLength(0))
  })

  it('is gone once posted', async () => {
    show()
    await fill()
    expect(entries()).toHaveLength(1)
    post()

    await waitFor(() => expect(entries()).toHaveLength(0))
  })

  it('is gone after "Delete" is confirmed', async () => {
    show()
    await fill()
    await reload()
    fireEvent.click(within(await strip()).getByRole('button', { name: az['kept.delete'] }))
    expect(entries()).toHaveLength(1)
    fireEvent.click(within(screen.getByRole('alertdialog')).getByRole('button', { name: az['kept.delete'] }))

    expect(entries()).toHaveLength(0)
    expect(screen.queryByRole('region', { name: az['kept.opening'] })).toBeNull()
  })

  it('is not offered to another person on the same device', async () => {
    show()
    await fill()
    auth.userId = 'u-2'
    await reload()

    await waitFor(() => expect(date().max).toBe('2025-03-17'))
    expect(screen.queryByRole('region', { name: az['kept.opening'] })).toBeNull()
  })

  it('is dropped after 30 days without a change', () => {
    const now = Date.parse('2026-12-31T12:00:00Z')
    const entry = (id: string, days: number): KeptEntry => ({
      v: 1,
      id,
      at: new Date(now - days * 86_400_000).toISOString(),
      kind: 'opening',
      who: '',
      count: 1,
      data: {},
      keys: [],
    })
    keepEntry('o', entry('old', 31))
    keepEntry('o', entry('fresh', 29))

    expect(keptEntries(keptText('o'), now).map(({ id }) => id)).toEqual(['fresh'])
  })
})
