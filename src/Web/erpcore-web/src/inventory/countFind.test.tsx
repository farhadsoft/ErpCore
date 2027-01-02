import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react'
import { IntlProvider } from 'react-intl'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { isEmployeeList, OWN_EMPLOYEES } from '../employees/testing'
import az from '../locales/az.json'
import en from '../locales/en.json'
import pl from '../locales/pl.json'
import uk from '../locales/uk.json'
import { resetUnsavedChanges } from '../unsaved'
import { CountForm } from './CountForm'

// ERPCO-947: finding goods in the list of a stock count.
const screenIs = vi.hoisted(() => ({ phone: false }))

vi.mock('../components/usePhone', () => ({ usePhone: () => screenIs.phone }))

vi.mock('../auth/AuthProvider', () => ({
  useAuth: () => ({ user: { userId: 'u-1', email: 'a@example.com', tenantId: 't-a', permissions: ['*'] } }),
}))

vi.mock('../documents/WarehouseSelect', () => ({
  WarehouseSelect: ({ ariaLabel, value, onChange }: { ariaLabel: string; value: string; onChange: (id: string, name: string) => void }) => (
    <select aria-label={ariaLabel} value={value} onChange={(event) => onChange(event.target.value, 'Əsas anbar')}>
      <option value="">-</option>
      <option value="w-1">Əsas anbar</option>
    </select>
  ),
}))

const json = (status: number, body: unknown) =>
  new Response(JSON.stringify(body), { status, headers: { 'Content-Type': 'application/json' } })

// The Artikul is not searched (GH #1933); tea carries one so that a search by it would be seen.
const NAMES: Record<string, { name: string; code: string; article?: string }> = {
  'p-coffee': { name: 'Qəhvə', code: 'QH-1' },
  'p-tea': { name: 'Çay', code: 'CY-2', article: 'ZV-7' },
}
const stock = (productId: string, quantity: string) => ({ productId, ...NAMES[productId], unit: 'C62', quantity })

type Line = { productId: string; countedQuantity: string }

type Refusals = { save?: unknown; post?: unknown }

/** A warehouse with coffee and tea; `held` says what has stock, `refuses` what the server turns down. */
function stubApi(held = [stock('p-coffee', '12.0000'), stock('p-tea', '5.0000')], refuses: Refusals = {}) {
  const sent: Line[][] = []
  vi.stubGlobal(
    'fetch',
    vi.fn(async (input: RequestInfo | URL, init?: RequestInit) => {
      const { pathname } = new URL(String(input), window.location.origin)
      const method = init?.method ?? 'GET'
      if (isEmployeeList(input)) return json(200, OWN_EMPLOYEES)
      if (pathname === '/api/inventory/counts/unposted-documents') return json(200, { total: 0, documents: [] })
      if (pathname === '/api/inventory/stock/goods') return json(200, held)
      if (pathname.endsWith('/post') && refuses.post) return json(409, refuses.post)
      if (method !== 'GET' && refuses.save) return json(422, refuses.save)
      if (method !== 'GET') {
        const body = JSON.parse(String(init?.body)) as { lines: Line[] }
        sent.push(body.lines)
        const lines = body.lines.map((line, index) => ({ ...line, id: `l-${index}`, expectedQuantity: null, difference: null }))
        return json(201, { id: 'c-1', warehouseId: 'w-1', status: 'draft', version: 1, lines })
      }
      if (pathname.endsWith('/characteristic-tracking')) return json(200, { isTracked: false, isSwitchedOn: true })
      return json(200, [])
    }),
  )
  return { sent }
}

beforeEach(() => {
  screenIs.phone = false
  resetUnsavedChanges()
})
afterEach(() => {
  cleanup()
  vi.unstubAllGlobals()
})

const closed = vi.fn()

const names = () => [...document.querySelectorAll('.count-lines .count-name')].map((name) => name.textContent)
const rows = () => document.querySelectorAll('.count-lines tbody tr')
const quantity = (line: number) => screen.getByLabelText<HTMLInputElement>(`${az['count.counted']} (sətir ${line})`)
const type = (line: number, value: string) => fireEvent.change(quantity(line), { target: { value } })
const box = () => screen.getByRole<HTMLInputElement>('searchbox', { name: az['count.find'] })
const find = (value: string) => fireEvent.change(box(), { target: { value } })
const shown = (count: number, total: number) =>
  az['count.find.shown'].replace('{shown}', String(count)).replace('{total}', String(total))
const button = (name: string) => screen.getByRole<HTMLButtonElement>('button', { name })

async function filled(goods = ['Çay', 'Qəhvə']) {
  render(
    <IntlProvider locale="az" messages={az} defaultLocale="en">
      <main>
        <CountForm id={null} onClose={closed} />
      </main>
    </IntlProvider>,
  )
  fireEvent.change(screen.getByLabelText(az['form.field.warehouse']), { target: { value: 'w-1' } })
  fireEvent.click(button(az['count.fill']))
  await waitFor(() => expect(names()).toEqual(goods))
}

describe('finding goods in a stock count (ERPCO-947)', () => {
  it('finds by name without the letters of Azerbaijani and by code, and says how many are shown', async () => {
    stubApi()
    await filled()

    find('qehve')
    expect(names()).toEqual(['Qəhvə'])
    expect(screen.getByText(shown(1, 2))).toBeTruthy()

    find('cy-2')
    expect(names()).toEqual(['Çay'])

    find('duz')
    expect(rows()).toHaveLength(0)
    expect(screen.getByText(shown(0, 2))).toBeTruthy()

    find('')
    expect(names()).toEqual(['Çay', 'Qəhvə'])
    expect(screen.queryByText(shown(2, 2))).toBeNull()
  })

  it('says it searches by name or code, and does not search the Artikul field (GH #1933)', async () => {
    stubApi()
    await filled()

    expect(az['count.find']).toContain('ad və ya kod')
    expect(en['count.find']).toContain('name or code')
    expect(uk['count.find']).toContain('назва або код')
    expect(pl['count.find']).toContain('nazwa lub kod')

    find('cy-2')
    expect(names()).toEqual(['Çay'])
    find('zv-7')
    expect(rows()).toHaveLength(0)
  })

  it('only hides rows: what was typed stays and is saved', async () => {
    const { sent } = stubApi()
    await filled()
    type(1, '4')

    find('qəh')
    type(2, '7')
    fireEvent.click(button(az['form.action.save']))

    await waitFor(() => expect(sent).toHaveLength(1))
    expect(sent[0].map((line) => [line.productId, line.countedQuantity])).toEqual([
      ['p-tea', '4'],
      ['p-coffee', '7'],
    ])
    expect(names()).toEqual(['Qəhvə'])
  })

  it('empties the box on Escape and does not close the count', async () => {
    stubApi()
    await filled()
    find('qeh')
    closed.mockClear()

    fireEvent.keyDown(box(), { key: 'Escape' })

    expect(box().value).toBe('')
    expect(names()).toEqual(['Çay', 'Qəhvə'])
    expect(closed).not.toHaveBeenCalled()
    expect(screen.queryByRole('alertdialog')).toBeNull()
  })

  it('shows every line again when what is wrong may stand on a hidden one', async () => {
    const { sent } = stubApi()
    await filled()
    type(1, 'x')
    find('qeh')

    fireEvent.click(button(az['form.action.save']))

    expect(box().value).toBe('')
    expect(names()).toEqual(['Çay', 'Qəhvə'])
    expect(sent).toHaveLength(0)
  })

  it('shows a hidden line again when the server refuses it at Save', async () => {
    // Tea is the first line sent.
    stubApi(undefined, { save: { title: 'Refused', errors: { '/lines/0/countedQuantity': ['no'] } } })
    await filled()
    type(1, '4')
    find('qeh')

    fireEvent.click(button(az['form.action.save']))

    await waitFor(() => expect(names()).toEqual(['Çay', 'Qəhvə']))
    expect(box().value).toBe('')
    expect(document.querySelector('.count-lines tr[data-refused] .count-name')!.textContent).toBe('Çay')
  })

  it('shows a line whose stock moved again, with its "recounted" button', async () => {
    stubApi(undefined, { post: { title: 'Moved.', code: 'inventory.count_moved', products: [{ productId: 'p-tea' }] } })
    await filled()
    type(1, '4')
    find('qeh')

    fireEvent.click(button(az['journal.action.post']))
    const yes = () => button(az['journal.confirm.yes'])
    await waitFor(() => expect(yes().disabled).toBe(false))
    fireEvent.click(yes())

    await waitFor(() => expect(names()).toEqual(['Çay', 'Qəhvə']))
    expect(box().value).toBe('')
    expect(screen.getByRole('button', { name: `${az['count.recounted']} (sətir 1)` })).toBeTruthy()
  })

  it('says on a phone which line its delete button removes', async () => {
    screenIs.phone = true
    stubApi()
    await filled()
    const remove = () => document.querySelector<HTMLButtonElement>('.count-add .journal-button:last-child')!

    expect(remove().textContent).toBe(`${az['form.line.delete']} (№ 1)`)
    fireEvent.focus(quantity(2))
    expect(remove().textContent).toBe(`${az['form.line.delete']} (№ 2)`)
  })

  it('has no box for a list of one product', async () => {
    stubApi([stock('p-tea', '5.0000')])
    await filled(['Çay'])

    expect(screen.queryByRole('searchbox')).toBeNull()
  })

  it('adds goods that are not in the list under it on a phone', async () => {
    screenIs.phone = true
    stubApi()
    await filled()
    expect(screen.queryByRole('button', { name: new RegExp(`^${az['form.line.add']}`) })).toBeNull()
    const list = document.querySelector('.count-lines')!
    const add = button(az['count.find.add'])
    expect(list.compareDocumentPosition(add) & Node.DOCUMENT_POSITION_FOLLOWING).toBeTruthy()
    expect(list.compareDocumentPosition(box()) & Node.DOCUMENT_POSITION_PRECEDING).toBeTruthy()
    expect(within(document.querySelector<HTMLElement>('.count-add')!).getByText(az['count.find.missing'])).toBeTruthy()

    find('qeh')
    fireEvent.click(add)

    // The new line is shown while the list is searched; it has no product yet.
    expect(rows()).toHaveLength(2)
    expect(names()).toEqual(['Qəhvə'])
    expect(box().value).toBe('qeh')
  })
})

describe('typing the quantities of a stock count one under another (ERPCO-1038)', () => {
  it('goes with Enter and the arrows to the quantity of the next line, and stays on the last', async () => {
    stubApi()
    await filled()
    const press = (key: string) => fireEvent.keyDown(document.activeElement!, { key })

    quantity(1).focus()
    press('Enter')
    expect(document.activeElement).toBe(quantity(2))
    press('Enter')
    expect(document.activeElement).toBe(quantity(2))
    press('ArrowUp')
    expect(document.activeElement).toBe(quantity(1))
    press('ArrowDown')
    expect(document.activeElement).toBe(quantity(2))
  })
})
