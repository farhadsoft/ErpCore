import { act, cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react'
import { IntlProvider } from 'react-intl'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import az from '../locales/az.json'
import type { InvoiceSummary } from '../sales/api'
import { DocumentJournal } from './DocumentJournal'
import { SearchField } from './JournalFilters'
import { PhoneFilterRow } from './PhoneFilterRow'
import { StockDocumentsJournal } from './StockDocumentsJournal'

vi.mock('../auth/AuthProvider', () => ({ useAuth: () => ({ user: { permissions: ['sales.write', 'sales.post'] } }) }))

const invoice = (patch: Partial<InvoiceSummary>): InvoiceSummary => ({
  id: 'i-1',
  kind: 'invoice',
  status: 'posted',
  number: 'INV/2026/000001',
  issueDate: '2026-12-01',
  currency: 'AZN',
  gross: '10.00',
  buyerName: 'Demo Müştəri MMC',
  ...patch,
})

const rows = [invoice({ id: 'd-1', status: 'draft', number: null }), invoice({})]

const json = (body: unknown) => new Response(JSON.stringify(body), { headers: { 'Content-Type': 'application/json' } })

// jsdom applies no media query, so the phone is what `matchMedia` says it is.
beforeEach(() => {
  vi.stubGlobal('matchMedia', (query: string) => ({
    matches: query === 'screen and (max-width: 600px)',
    addEventListener: () => {},
    removeEventListener: () => {},
  }))
  vi.stubGlobal(
    'fetch',
    vi.fn(async (input: RequestInfo | URL) => {
      const path = new URL(String(input), 'http://localhost').pathname
      if (path.endsWith('/company/calendar')) return json({ timeZone: 'Asia/Baku', today: '2026-12-30' })
      if (path === '/api/sales/invoices') return json(rows)
      if (path.startsWith('/api/metadata/')) return new Response('{}', { status: 404 })
      return json([])
    }),
  )
})

afterEach(() => {
  cleanup()
  vi.unstubAllGlobals()
})

const wrap = (node: React.ReactNode) =>
  render(
    <IntlProvider locale="az" messages={az} defaultLocale="en">
      {node}
    </IntlProvider>,
  )

async function journal() {
  wrap(<DocumentJournal kind="invoice" onCreate={() => undefined} onCopy={() => undefined} />)
  await waitFor(() => expect(cards()).toHaveLength(2))
}

const cards = () => Array.from(document.querySelectorAll<HTMLTableRowElement>('tbody tr'))
/** A finger on the card: it goes down, the card takes the focus, then the click. */
const tap = (card: HTMLElement) => {
  fireEvent.pointerDown(card)
  act(() => card.focus())
  fireEvent.click(card)
}
const bar = () => screen.getByRole('toolbar')
const inBar = () =>
  within(bar())
    .getAllByRole('button')
    .map((button) => button.textContent)
const more = async () => {
  fireEvent.click(within(bar()).getByRole('button', { name: 'Daha çox ▾' }))
  return await screen.findByRole('menu')
}
const menuItems = (menu: HTMLElement) =>
  within(menu)
    .getAllByRole('menuitem')
    .map((item) => [item.textContent, item.getAttribute('aria-disabled') === 'true'])

describe('a journal on a phone (ERPCO-927)', () => {
  it('shows only Yarat while no card is chosen, and no greyed button', async () => {
    await journal()

    expect(inBar()).toEqual(['Yarat'])
    expect(document.querySelector('[aria-disabled="true"]')).toBeNull()
    expect(document.querySelector('.off-reasons')).toBeNull()
  })

  it('adds Təsdiqlə for a draft, keeps the rest in the menu with reasons, and a second tap drops the choice', async () => {
    await journal()

    tap(cards()[0])
    expect(inBar()).toEqual(['Yarat', 'Təsdiqlə', 'Daha çox ▾'])
    const menu = await more()
    expect(menuItems(menu)).toEqual([
      ['Kopyala', false],
      ['Silinməyə işarələ', false],
      [`Çap${az['journal.reason.postFirst']}`, true],
    ])
    fireEvent.keyDown(menu, { key: 'Escape' })

    tap(cards()[0])
    expect(cards()[0].getAttribute('aria-current')).toBeNull()
    expect(inBar()).toEqual(['Yarat'])
  })

  it('adds Çap for a posted document and names it over the buttons', async () => {
    await journal()

    tap(cards()[1])
    expect(inBar()).toEqual(['Yarat', 'Çap', 'Daha çox ▾'])
    expect(within(bar()).getByText('Seçilib: INV/2026/000001')).toBeTruthy()
    const menu = await more()
    expect(menuItems(menu)).toEqual([
      ['Kopyala', false],
      [`Təsdiqlə${az['journal.reason.onlyDraft']}`, true],
      [`Silinməyə işarələ${az['journal.reason.onlyDraft']}`, true],
    ])
  })

  it('keeps the filters on their own screen and says above the list what narrows it', async () => {
    await journal()
    const row = screen.getByRole('group', { name: az['journal.filter.dialog'] })
    const search = within(row).getByRole('searchbox', { name: 'Axtarış' })
    expect(screen.queryByRole('combobox', { name: 'Vəziyyət' })).toBeNull()

    fireEvent.click(within(row).getByRole('button', { name: 'Süzgəc' }))
    const filters = screen.getByRole('dialog', { name: 'Süzgəc' })
    expect(within(filters).getByRole('button', { name: az['journal.columns'] })).toBeTruthy()
    fireEvent.click(within(filters).getByRole('button', { name: 'Bu ay' }))
    fireEvent.change(within(filters).getByRole('combobox', { name: 'Vəziyyət' }), { target: { value: 'posted' } })
    // The search is in sight, so it is not counted.
    fireEvent.change(search, { target: { value: 'demo' } })

    expect(await within(row).findByRole('button', { name: 'Süzgəc (2)' })).toBeTruthy()
    expect(within(row).getByText('Bu ay · Təsdiqlənib')).toBeTruthy()
    fireEvent.click(await within(filters).findByRole('button', { name: 'Bağla · 2 sənəd' }))
    expect(screen.queryByRole('dialog')).toBeNull()

    fireEvent.click(within(row).getByRole('button', { name: 'Təmizlə' }))
    expect(await within(row).findByRole('button', { name: 'Süzgəc' })).toBeTruthy()
    expect((search as HTMLInputElement).value).toBe('')
  })

  it('draws no Süzgəc where the search is the only filter, and keeps the downloads in the row', () => {
    wrap(
      <PhoneFilterRow files={<button type="button">CSV</button>} count="3 qeyd">
        <SearchField value="" onChange={() => undefined} />
      </PhoneFilterRow>,
    )

    const row = screen.getByRole('group', { name: az['journal.filter.dialog'] })
    // The server refuses a longer text, so the box stops the typing there (ERPCO-1064).
    expect(within(row).getByRole<HTMLInputElement>('searchbox', { name: 'Axtarış' }).maxLength).toBe(200)
    expect(within(row).getByRole('button', { name: 'CSV' })).toBeTruthy()
    expect(within(row).queryByRole('button', { name: 'Süzgəc' })).toBeNull()
  })

  it('keeps "Fayldan yüklə" of the opening stock in sight, outside the filter screen', async () => {
    const load = vi.fn()
    wrap(<StockDocumentsJournal kind="opening" onCreate={() => undefined} onOpen={() => undefined} onImport={load} />)

    const row = screen.getByRole('group', { name: az['journal.filter.dialog'] })
    fireEvent.click(within(row).getByRole('button', { name: az['openingFile.button'] }))

    expect(load).toHaveBeenCalledOnce()
    expect(inBar()).toEqual(['Yarat'])
  })
})

describe('Qaytarmalar on a phone (ERPCO-1024)', () => {
  async function returns() {
    const opened = vi.fn()
    wrap(<DocumentJournal kind="credit_note" onCreate={() => undefined} onOpen={opened} />)
    await waitFor(() => expect(cards()).toHaveLength(2))
    return opened
  }

  it('opens a draft by a tap on its card, which stays chosen', async () => {
    const opened = await returns()
    expect(screen.getByText(az['journal.hint.tapRow'])).toBeTruthy()

    tap(cards()[0])

    expect(opened).toHaveBeenCalledTimes(1)
    expect(opened.mock.calls[0][0]).toMatchObject({ id: 'd-1' })
    // The bar still acts on it once the document is closed.
    expect(cards()[0].getAttribute('aria-current')).toBe('true')
    fireEvent.doubleClick(cards()[0])
    expect(opened).toHaveBeenCalledTimes(1)
  })

  it('leaves a tap on an invoice card choosing only', async () => {
    const opened = vi.fn()
    wrap(<DocumentJournal kind="invoice" onOpen={opened} />)
    await waitFor(() => expect(cards()).toHaveLength(2))

    tap(cards()[0])

    expect(opened).not.toHaveBeenCalled()
  })
})

