import { cleanup, fireEvent, render, screen, within } from '@testing-library/react'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import App from './App'
import { resetSessionHold } from './auth/sessionHold'
import { LocaleProvider } from './i18n/LocaleProvider'
import az from './locales/az.json'
import en from './locales/en.json'
import { resetUnsavedChanges } from './unsaved'
import { isEmployeeList, OWN_EMPLOYEES } from './employees/testing'

// This file renders the whole shell; see App.unsaved.test.tsx for why its limit is longer.
vi.setConfig({ testTimeout: 15_000 })

/* GH #772: a new stock document opens from its journal, so "post and close" and "close" must lead back there. */

vi.mock('./auth/AuthProvider', () => ({
  AuthProvider: ({ children }: { children: React.ReactNode }) => <>{children}</>,
  useAuth: () => ({ user: { userId: 'u-1', email: 'admin@demo.example.com', tenantId: 't-a', permissions: ['*'] } }),
}))
vi.mock('./auth/TenantSwitcher', () => ({ TenantSwitcher: () => null }))
vi.mock('./pages/HomePage', () => ({ HomePage: () => <p>page:home</p> }))
vi.mock('./pages/EntityPage', () => ({ EntityPage: ({ entity }: { entity: string }) => <p>page:entity:{entity}</p> }))
vi.mock('./documents/ReferenceSelect', () => ({
  ReferenceSelect: ({ ariaLabel, onChange }: { ariaLabel: string; onChange: (id: string, label: string) => void }) => (
    <button type="button" aria-label={ariaLabel} onClick={() => onChange('p-1', 'Süd 1 L')}>
      …
    </button>
  ),
}))
vi.mock('./documents/WarehouseSelect', () => ({
  WarehouseSelect: ({ ariaLabel, value, onChange }: { ariaLabel: string; value: string; onChange: (id: string, label: string) => void }) => (
    <select aria-label={ariaLabel} value={value} onChange={(event) => onChange(event.target.value, '')}>
      <option value="">-</option>
      <option value="w-1">Əsas anbar</option>
    </select>
  ),
}))

function memoryStorage(): Storage {
  const items = new Map<string, string>()
  return {
    get length() {
      return items.size
    },
    clear: () => items.clear(),
    getItem: (key) => items.get(key) ?? null,
    key: (index) => [...items.keys()][index] ?? null,
    removeItem: (key) => void items.delete(key),
    setItem: (key, value) => void items.set(key, String(value)),
  }
}

const strip = () => within(screen.getByRole('navigation', { name: az['nav.windows'] }))
const windowTab = () => strip().queryByRole('button', { name: az['nav.window.open'].replace('{name}', az['nav.item.goodsReceipt']) })
const toolbarButton = (name: string) => within(screen.getByRole('toolbar', { name: az['nav.item.goodsReceipt'] })).getByRole('button', { name })
const create = () => screen.getByRole('button', { name: az['journal.action.create'] })
const quantity = () => screen.getByLabelText<HTMLInputElement>(`${az['posting.quantity']} (sətir 1)`)
const type = (label: string, value: string) => fireEvent.change(screen.getByLabelText(label), { target: { value } })
const warehouse = () => screen.getByRole('combobox', { name: az['form.field.warehouse'] })

async function openReceipt() {
  // The section bar is first; the phone menu repeats it.
  fireEvent.click((await screen.findAllByRole('button', { name: az['nav.section.warehouse'] }))[0])
  fireEvent.click(screen.getByRole('button', { name: az['nav.item.goodsReceipt'] }))
  await screen.findByRole('toolbar', { name: az['journal.toolbar'] })
}

async function newReceipt() {
  await openReceipt()
  fireEvent.click(create())
  await screen.findByRole('toolbar', { name: az['nav.item.goodsReceipt'] })
}

function fill() {
  fireEvent.change(warehouse(), { target: { value: 'w-1' } })
  fireEvent.click(screen.getByLabelText(az['form.field.supplier']))
  fireEvent.click(screen.getByLabelText('Məhsul (sətir 1)'))
  type(`${az['posting.quantity']} (sətir 1)`, '2')
  type(`${az['posting.unitCost']} (sətir 1)`, '1')
}

describe('Closing a stock document window (GH #772)', () => {
  beforeEach(() => {
    resetUnsavedChanges()
    vi.stubGlobal(
      'matchMedia',
      () => ({ matches: false, addEventListener: vi.fn(), removeEventListener: vi.fn(), addListener: vi.fn(), removeListener: vi.fn() }),
    )
    vi.stubGlobal(
      'fetch',
      vi.fn(async (input: RequestInfo | URL, init?: RequestInit) => {
        const journal = String(input).includes('/api/inventory/documents?')
        const read = isEmployeeList(input) ? OWN_EMPLOYEES : journal ? { items: [], nextCursor: null } : []
        const body: unknown = init?.method === 'POST' ? { documentId: 'd-1', movements: [] } : read
        return new Response(JSON.stringify(body), { status: 200, headers: { 'Content-Type': 'application/json' } })
      }),
    )
    render(
      <LocaleProvider initialLocale="az" initialMessages={{ ...en, ...az }} storage={memoryStorage()}>
        <App />
      </LocaleProvider>,
    )
  })
  afterEach(() => {
    cleanup()
    resetSessionHold()
    vi.unstubAllGlobals()
  })

  it('goes back to the journal after "post and close", without a question, and the next one is blank', async () => {
    await newReceipt()
    fill()
    fireEvent.click(toolbarButton(az['form.action.postClose']))
    fireEvent.click(within(screen.getByRole('alertdialog')).getByRole('button', { name: az['journal.confirm.yes'] }))

    await screen.findByRole('toolbar', { name: az['journal.toolbar'] })
    expect(screen.queryByRole('alertdialog')).toBeNull()
    expect(windowTab()).not.toBeNull()

    fireEvent.click(create())
    expect(quantity().value).toBe('')
  })

  it('asks before "close" drops a filled draft', async () => {
    await newReceipt()
    fill()
    fireEvent.click(toolbarButton(az['form.close']))

    expect(screen.getByRole('alertdialog').textContent).toContain(az['form.leave.confirm'])
    fireEvent.click(within(screen.getByRole('alertdialog')).getByRole('button', { name: az['form.leave.no'] }))
    expect(quantity().value).toBe('2')

    fireEvent.click(toolbarButton(az['form.close']))
    fireEvent.click(within(screen.getByRole('alertdialog')).getByRole('button', { name: az['form.leave.yes'] }))
    expect(screen.getByRole('toolbar', { name: az['journal.toolbar'] })).toBeTruthy()
  })
})
