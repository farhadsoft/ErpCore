import { readFileSync } from 'node:fs'
import { act, cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react'
import { IntlProvider } from 'react-intl'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { CountsJournal } from '../journal/CountsJournal'
import az from '../locales/az.json'

/* ERPCO-772: the blind count sheet of a warehouse, as drawn in ERPCO-773. */

vi.setConfig({ testTimeout: 15_000 })

const rights = vi.hoisted(() => ({ value: [] as string[] }))
vi.mock('../auth/AuthProvider', () => ({
  useAuth: () => ({ user: { userId: 'u-1', email: 'a@example.com', tenantId: 't-a', permissions: rights.value } }),
}))

type Row = { productId: string; warehouseId: string; quantity: string; parts?: object[] }

const product = (id: string, name: string, more: object = {}) => ({ id, data: { code: `K-${id}`, name, unit: 'C62', isActive: true, ...more } })
const inBack = (productId: string, more: object = {}): Row => ({ productId, warehouseId: 'w-1', quantity: '7531.0000', ...more })
const json = (body: unknown, status = 200) =>
  new Response(JSON.stringify(body), { status, headers: { 'Content-Type': 'application/json' } })

const printed = vi.fn()
/** The products, a page each, and what lies where. */
let pages: ReturnType<typeof product>[][]
let stock: Row[]
let answerStock: (rows: Row[]) => Response | Promise<Response>
let asked: URL[]

beforeEach(() => {
  rights.value = ['catalog.read', 'inventory.read']
  printed.mockReset()
  pages = [[product('1', 'Şəkər'), product('2', 'Zeytun'), product('3', 'Çay')], [product('4', 'Alma', { isActive: false }), product('5', 'Əncir')]]
  stock = ['1', '3', '4', '5'].map((id) => inBack(id))
  answerStock = (rows) => json(rows)
  asked = []
  vi.stubGlobal('print', printed)
  vi.stubGlobal(
    'fetch',
    vi.fn(async (input: RequestInfo | URL) => {
      const url = new URL(String(input), 'http://localhost')
      asked.push(url)
      if (url.pathname === '/api/inventory/warehouses')
        return json([
          { id: 'w-1', code: '1', name: 'Arxa anbar', isActive: true },
          { id: 'w-2', code: '2', name: 'Mağaza', isActive: true },
        ])
      if (url.pathname === '/api/identity/company') return json({ name: 'Demo MMC' })
      if (url.pathname === '/api/identity/company/calendar') return json({ today: '2026-12-27' })
      if (url.pathname === '/api/metadata/records/product') {
        const at = Number(url.searchParams.get('cursor') ?? 0)
        return json({ items: pages[at], nextCursor: at + 1 < pages.length ? String(at + 1) : null })
      }
      if (url.pathname === '/api/inventory/stock') {
        const ids = url.searchParams.getAll('productId')
        const warehouse = url.searchParams.get('warehouseId')
        return answerStock(stock.filter((row) => ids.includes(row.productId) && row.warehouseId === warehouse))
      }
      return json([])
    }),
  )
})

afterEach(() => {
  cleanup()
  vi.unstubAllGlobals()
})

const open = async () => {
  render(
    <IntlProvider locale="az" messages={az} defaultLocale="en">
      <CountsJournal onOpen={() => {}} />
    </IntlProvider>,
  )
  fireEvent.click(await screen.findByRole('button', { name: az['count.sheet'] }))
  return within(await screen.findByRole('dialog', { name: az['count.sheet'] }))
}
const button = () => within(screen.getByRole('dialog')).getByRole<HTMLButtonElement>('button', { name: az['reports.print'] })
const choose = async (name: string) => {
  const field = within(screen.getByRole('dialog')).getByRole('combobox', { name: az['form.field.warehouse'] })
  fireEvent.focus(field)
  fireEvent.change(field, { target: { value: name } })
  fireEvent.click(await screen.findByRole('option', { name: new RegExp(name) }))
  await waitFor(() => expect(button().disabled).toBe(false))
}
const press = () => fireEvent.click(button())
const print = async () => {
  await open()
  await choose('Arxa')
  press()
  await waitFor(() => expect(printed).toHaveBeenCalledTimes(1))
}
const sheet = () => document.querySelector<HTMLElement>('.count-print')
const plain = (value: string | null | undefined) => value?.replace(/\s+/g, ' ')
const lines = () =>
  [...sheet()!.querySelectorAll('tbody tr')]
    .filter((row) => row.children.length === 5)
    .map((row) => [...row.children].map((cell) => plain(cell.textContent)))

describe('the count sheet (ERPCO-772)', () => {
  it('lists what lies in the chosen warehouse, in the order of the Azerbaijani alphabet, with an empty box', async () => {
    await print()

    expect(sheet()!.querySelector('h1')!.textContent).toBe('Sayım vərəqi')
    expect(sheet()!.querySelector('.print-number')!.textContent).toBe('Arxa anbar · 27.12.2026')
    // On every page: a loose sheet still says which warehouse it is of.
    expect(sheet()!.querySelector('style')!.textContent).toContain('"Sayım vərəqi · Arxa anbar · 27.12.2026 · "')
    expect(sheet()!.querySelector('.print-company')!.textContent).toBe('Demo MMC')
    expect([...sheet()!.querySelectorAll('th')].map((cell) => cell.textContent)).toEqual(['№', 'Kod', 'Məhsul', 'Vahid', 'Faktiki miqdar'])
    // Zeytun has no stock here; Alma is switched off and still lies on the shelf.
    expect(lines()).toEqual([
      ['1', 'K-4', 'Alma', 'ədəd', ''],
      ['2', 'K-3', 'Çay', 'ədəd', ''],
      ['3', 'K-5', 'Əncir', 'ədəd', ''],
      ['4', 'K-1', 'Şəkər', 'ədəd', ''],
    ])
    expect(sheet()!.querySelector('.print-total')!.textContent).toBe('4 sətir')
    expect(sheet()!.querySelector('.print-write')!.textContent).toBe('Sayımın tarixi və saatı:')
    expect([...sheet()!.querySelectorAll('.print-signatures p')].map((line) => line.textContent)).toEqual(['Saydı:', 'Yoxladı:'])
  })

  it('never says what the books expect', async () => {
    await print()

    expect(sheet()!.textContent!.replace(/\s/g, '')).not.toContain('7531')
  })

  it('gives each series of a product a line of its own', async () => {
    pages = [[product('1', 'Şəkər')]]
    const part = (id: string | null, name: string | null) => ({ characteristicId: id, characteristic: name, state: 'New', canBeSold: true, quantity: '5' })
    stock = [inBack('1', { parts: [part(null, null), part('s-1', 'L-10'), part('s-2', 'L-2')] })]
    await print()

    expect(lines().map((cells) => cells[2])).toEqual(['Şəkər', 'Şəkər Seriya: L-2', 'Şəkər Seriya: L-10'])
  })

  it('waits for a slow stock answer, and prints then', async () => {
    let release = () => {}
    const gate = new Promise<void>((resolve) => (release = resolve))
    answerStock = async (rows) => {
      await gate
      return json(rows)
    }
    await open()
    await choose('Arxa')
    press()

    expect(await screen.findByText(az['print.waiting'])).toBeTruthy()
    expect(printed).not.toHaveBeenCalled()

    await act(async () => release())
    await waitFor(() => expect(printed).toHaveBeenCalledTimes(1))
    expect(lines()).toHaveLength(4)
  })

  it('prints nothing when one page of the goods cannot be read, says so, and reads again on the next press', async () => {
    let fail = true
    answerStock = (rows) => (fail && rows.some((row) => row.productId === '5') ? json({}, 500) : json(rows))
    await open()
    await choose('Arxa')
    press()

    expect(await screen.findByText(az['print.namesFailed'])).toBeTruthy()
    expect(printed).not.toHaveBeenCalled()

    fail = false
    press()
    await waitFor(() => expect(printed).toHaveBeenCalledTimes(1))
    expect(lines()).toHaveLength(4)
  })

  it('says that a warehouse has nothing to count', async () => {
    await open()
    await choose('Arxa')
    const field = screen.getByRole('combobox', { name: az['form.field.warehouse'] })
    fireEvent.focus(field)
    fireEvent.change(field, { target: { value: 'Mağaza' } })
    fireEvent.click(await screen.findByRole('option', { name: /Mağaza/ }))

    expect(await screen.findByText(az['count.sheet.empty'].replace('{warehouse}', 'Mağaza'))).toBeTruthy()
    expect(button().disabled).toBe(true)
  })

  it('asks for a warehouse first, and starts with the one the list is filtered by', async () => {
    const dialog = await open()
    expect(button().disabled).toBe(true)
    fireEvent.click(dialog.getByRole('button', { name: az['form.close'] }))
    await waitFor(() => expect(screen.queryByRole('dialog')).toBeNull())

    fireEvent.change(screen.getByRole('combobox', { name: az['journal.column.warehouse'] }), { target: { value: 'w-1' } })
    fireEvent.click(screen.getByRole('button', { name: az['count.sheet'] }))
    await screen.findByRole('dialog')
    press()
    await waitFor(() => expect(printed).toHaveBeenCalledTimes(1))
    expect(asked.some((url) => url.pathname === '/api/inventory/stock' && url.searchParams.get('warehouseId') === 'w-1')).toBe(true)
  })

  it('is not offered to a person who may not read products', async () => {
    rights.value = ['inventory.read']
    render(
      <IntlProvider locale="az" messages={az} defaultLocale="en">
        <CountsJournal onOpen={() => {}} />
      </IntlProvider>,
    )
    await screen.findByRole('heading', { name: az['nav.item.stocktaking'] })

    expect(screen.queryByRole('button', { name: az['count.sheet'] })).toBeNull()
  })
})

// jsdom applies no stylesheet, so the rule is read from the file.
it('keeps a row on paper at the drawn 8 mm, its padding included', () => {
  expect(readFileSync(`${process.cwd()}/src/styles/components.css`, 'utf8')).toMatch(
    /\.count-print \.print-lines tr:not\(\.print-total\) td:not\(\.print-under\) \{\s*block-size: 8mm;\s*box-sizing: border-box;/,
  )
})
