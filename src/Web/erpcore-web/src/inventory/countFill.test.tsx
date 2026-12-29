import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react'
import { IntlProvider } from 'react-intl'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { isEmployeeList, OWN_EMPLOYEES } from '../employees/testing'
import az from '../locales/az.json'
import { resetUnsavedChanges } from '../unsaved'
import { CountForm } from './CountForm'

// ERPCO-805: a count filled from the warehouse, empty lines that are not counted, and the question with the differences.
vi.mock('../auth/AuthProvider', () => ({
  useAuth: () => ({ user: { userId: 'u-1', email: 'a@example.com', tenantId: 't-a', permissions: ['*'] } }),
}))

// The names of a stored count's products, which it reads after it opens.
vi.mock('../metadata/references', async (original) => {
  const names: Record<string, string> = { 'p-coffee': 'Qəhvə', 'p-tea': 'Çay' }
  return {
    ...(await original<typeof import('../metadata/references')>()),
    loadRecords: async (_tenant: string, _entity: string, ids: string[]) =>
      Object.fromEntries(ids.map((id) => [id, { name: names[id], code: null, unit: 'C62' }])),
  }
})

vi.mock('../documents/WarehouseSelect', () => ({
  WarehouseSelect: ({ ariaLabel, value, onChange }: { ariaLabel: string; value: string; onChange: (id: string, name: string) => void }) => (
    <select aria-label={ariaLabel} value={value} onChange={(event) => onChange(event.target.value, 'Əsas anbar')}>
      <option value="">-</option>
      <option value="w-1">Əsas anbar</option>
      <option value="w-2">Mağaza</option>
    </select>
  ),
}))

const json = (status: number, body: unknown) =>
  new Response(JSON.stringify(body), { status, headers: { 'Content-Type': 'application/json' } })

const product = (id: string, name: string, code: string) => ({ id, version: 1, data: { name, code, unit: 'C62' } })
const stock = (productId: string, quantity: string) => ({ productId, warehouseId: 'w-1', quantity })

type Sent = { method: string; path: string; body: unknown }

/** A warehouse with coffee (12) and tea (5); salt is a product with no stock. `stored` is the count c-1, if one is opened. */
function stubApi(
  held = [stock('p-coffee', '12.0000'), stock('p-tea', '5.0000')],
  stored?: object,
  answer: { reversed?: boolean; postRefused?: object } = {},
) {
  const sent: Sent[] = []
  const warned: string[][] = []
  let reads = 0
  vi.stubGlobal(
    'fetch',
    vi.fn(async (input: RequestInfo | URL, init?: RequestInit) => {
      const { pathname } = new URL(String(input), window.location.origin)
      const method = init?.method ?? 'GET'
      if (isEmployeeList(input)) return json(200, OWN_EMPLOYEES)
      if (pathname === '/api/inventory/counts/unposted-documents') {
        warned.push((JSON.parse(String(init?.body)) as { productIds: string[] }).productIds)
        return json(200, { total: 0, documents: [] })
      }
      if (pathname === '/api/inventory/counts/c-1' && method === 'GET') return json(200, stored)
      if (pathname === '/api/metadata/records/product') {
        const items = [product('p-coffee', 'Qəhvə', 'QH'), product('p-salt', 'Duz', 'DZ'), product('p-tea', 'Çay', 'CY')]
        return json(200, { items, nextCursor: null })
      }
      if (pathname === '/api/inventory/stock') {
        reads += 1
        return json(200, held)
      }
      if (pathname.endsWith('/post') && answer.postRefused) return json(422, answer.postRefused)
      if (method !== 'GET') {
        type Line = { productId: string; countedQuantity: string }
        // A save of a stored count sends its lines alone.
        const body = JSON.parse(String(init?.body)) as { warehouseId: string; lines: Line[] } | Line[]
        sent.push({ method, path: pathname, body })
        const lines = (Array.isArray(body) ? body : body.lines).map((line, index) => ({ ...line, id: `l-${index}`, expectedQuantity: null, difference: null }))
        if (answer.reversed) lines.reverse()
        return json(201, { id: 'c-1', warehouseId: 'w-1', status: 'draft', version: 1, lines })
      }
      if (pathname.endsWith('/characteristic-tracking')) return json(200, { isTracked: false, isSwitchedOn: true })
      return json(200, [])
    }),
  )
  return { sent, warned, reads: () => reads }
}

beforeEach(() => resetUnsavedChanges())
afterEach(() => {
  cleanup()
  vi.unstubAllGlobals()
})

function show(id: string | null = null) {
  render(
    <IntlProvider locale="az" messages={az} defaultLocale="en">
      <main>
        <CountForm id={id} onClose={() => {}} />
      </main>
    </IntlProvider>,
  )
}

const fillButton = () => screen.getByRole<HTMLButtonElement>('button', { name: az['count.fill'] })
const names = () => [...document.querySelectorAll('.count-lines .count-name')].map((name) => name.textContent)
const quantity = (line: number) => screen.getByLabelText<HTMLInputElement>(`${az['count.counted']} (sətir ${line})`)
const type = (line: number, value: string) => fireEvent.change(quantity(line), { target: { value } })
const toolbar = () => within(screen.getByRole('toolbar', { name: az['count.title.new'] }))
const press = (name: string) => fireEvent.click(toolbar().getByRole('button', { name: new RegExp(`^${name}$`) }))
const progress = (done: number, total: number) =>
  az['count.progress'].replace('{done}', String(done)).replace('{total}', String(total))

async function filled() {
  show()
  fireEvent.change(screen.getByLabelText(az['form.field.warehouse']), { target: { value: 'w-1' } })
  fireEvent.click(fillButton())
  await waitFor(() => expect(names()).toEqual(['Çay', 'Qəhvə']))
}

describe('a count filled from the warehouse (ERPCO-805)', () => {
  it('waits for a warehouse, then adds a line for what has stock, by name, and drops the empty first line', async () => {
    stubApi()
    show()
    expect(fillButton().disabled).toBe(true)
    expect(screen.getByText(az['count.fill.first'])).toBeTruthy()

    fireEvent.change(screen.getByLabelText(az['form.field.warehouse']), { target: { value: 'w-1' } })
    fireEvent.click(fillButton())

    // No salt: there is none. No quantity of the books anywhere: the count is blind.
    await waitFor(() => expect(names()).toEqual(['Çay', 'Qəhvə']))
    expect(document.querySelectorAll('.count-lines tbody tr')).toHaveLength(2)
    expect([quantity(1).value, quantity(2).value]).toEqual(['', ''])
    expect(document.querySelector('.count-lines')!.textContent).not.toMatch(/12|5/)
  })

  it('adds only what is missing the second time, and keeps what was typed', async () => {
    stubApi()
    await filled()
    type(1, '4')

    fireEvent.click(fillButton())
    await waitFor(() => expect(fillButton().closest('fieldset')!.disabled).toBe(false))

    expect(names()).toEqual(['Çay', 'Qəhvə'])
    expect(quantity(1).value).toBe('4')
  })

  it('says so when the warehouse holds nothing', async () => {
    stubApi([])
    show()
    fireEvent.change(screen.getByLabelText(az['form.field.warehouse']), { target: { value: 'w-1' } })

    fireEvent.click(fillButton())

    expect(await screen.findByText(az['count.fill.empty'].replace('{warehouse}', 'Əsas anbar'))).toBeTruthy()
  })

  it('sends only the lines that were counted, 0 among them, and keeps the others on screen', async () => {
    const api = stubApi()
    await filled()
    expect(screen.getByText(progress(0, 2))).toBeTruthy()
    type(2, '0')
    expect(screen.getByText(progress(1, 2))).toBeTruthy()

    press(az['form.action.save'])

    await screen.findByText(az['form.saved'])
    expect(api.sent[0].body).toEqual({ warehouseId: 'w-1', lines: [{ productId: 'p-coffee', countedQuantity: '0' }] })
    expect(names()).toEqual(['Çay', 'Qəhvə'])
    expect(quantity(2).value).toBe('0')
  })

  it('refuses a count with nothing counted', async () => {
    const api = stubApi()
    await filled()

    press(az['form.action.save'])

    expect(screen.getByRole('alert').textContent).toContain(az['count.nothing'].replace(/\.$/, ''))
    expect(api.sent).toEqual([])
  })

  it('shows only the uncounted when asked, without taking away the line being typed', async () => {
    stubApi()
    await filled()
    type(1, '4')

    fireEvent.click(screen.getByRole('checkbox', { name: az['count.uncountedOnly'] }))
    expect(names()).toEqual(['Qəhvə'])

    type(2, '7')
    expect(names()).toEqual(['Qəhvə'])
  })

  it('warns of the goods counted only', async () => {
    const api = stubApi()
    await filled()
    expect(api.warned).toEqual([])

    type(2, '4')

    await waitFor(() => expect(api.warned).toEqual([['p-coffee']]))
  })

  it('does not say it is checking again when a second line is counted', async () => {
    const api = stubApi()
    await filled()
    type(1, '4')
    await waitFor(() => expect(api.warned).toHaveLength(1))
    await waitFor(() => expect(screen.queryByText(az['count.unposted.checking'])).toBeNull())
    await waitFor(() => expect(screen.queryByText(az['count.transit.checking'])).toBeNull())

    type(2, '7')

    expect(screen.queryByText(az['count.unposted.checking'])).toBeNull()
    expect(screen.queryByText(az['count.transit.checking'])).toBeNull()
    await waitFor(() => expect(api.warned).toHaveLength(2))
  })

  it('drops the lines of the other warehouse that nobody counted when the warehouse is changed', async () => {
    stubApi()
    await filled()
    type(2, '4')

    fireEvent.change(screen.getByLabelText(az['form.field.warehouse']), { target: { value: 'w-2' } })

    expect(names()).toEqual(['Qəhvə'])
    expect(quantity(1).value).toBe('4')
  })

  it('refuses more counted lines than one count takes, and says how many to take off', { timeout: 60_000 }, async () => {
    const lines = Array.from({ length: 501 }, (_, index) => ({
      productId: `p-${index}`,
      characteristicId: null,
      countedQuantity: '1',
      expectedQuantity: null,
      difference: null,
    }))
    const api = stubApi([], { id: 'c-1', warehouseId: 'w-1', status: 'draft', version: 1, lines })
    show('c-1')

    fireEvent.click(await screen.findByRole('button', { name: new RegExp(`^${az['form.action.save']}$`) }))

    const said = az['count.tooMany'].replace('{max}', '500').replace('{filled}', '501').replace('{extra}', '1')
    expect(screen.getByRole('alert').textContent).toContain(said.replace(/\.$/, ''))
    expect(api.sent).toEqual([])
  })

  it('asks with the differences and the number not counted, reading the warehouse once, and goes to a line', async () => {
    const api = stubApi()
    await filled()
    type(2, '10')
    const before = api.reads()

    press(az['journal.action.post'])

    const question = within(screen.getByRole('alertdialog'))
    const table = await question.findByRole('table')
    expect([...table.querySelectorAll('tbody td')].map((cell) => cell.textContent?.replace(/\s/g, ' '))).toEqual([
      'QəhvəQH',
      '12',
      '10',
      expect.stringMatching(/^−2 /),
    ])
    // The number is bold, so the sentence is in two elements.
    expect(document.querySelector('.count-uncounted span')!.textContent).toBe(az['count.ask.uncounted'].replace('{count}', '1'))
    expect(document.querySelector('.count-uncounted strong')!.textContent).toBe('1')
    expect(api.reads()).toBe(before + 1)

    fireEvent.click(question.getByRole('button', { name: az['count.ask.show'] }))
    expect(question.getByRole('button', { name: 'Çay' })).toBeTruthy()

    fireEvent.click(question.getByRole('button', { name: 'Qəhvə' }))
    await waitFor(() => expect(document.activeElement).toBe(quantity(2)))
    expect(screen.queryByRole('alertdialog')).toBeNull()
    expect(api.sent).toEqual([])
  })
})

// A stored count whose lines the server gives coffee first: by name, tea (Çay) comes before it.
const line = (id: string, productId: string, countedQuantity: string) => ({
  id,
  productId,
  countedQuantity,
  expectedQuantity: null,
  difference: null,
})
const storedCount = {
  id: 'c-1',
  warehouseId: 'w-1',
  status: 'draft',
  version: 1,
  lines: [line('l-1', 'p-coffee', '4.0000'), line('l-2', 'p-tea', '7.0000')],
}
const unsaved = () => screen.queryByText(az['form.unsaved'])

describe('the order of a count’s lines (ERPCO-805)', () => {
  it('reads as saved when the answer gives the lines in another order, and closes without asking', async () => {
    stubApi(undefined, undefined, { reversed: true })
    await filled()
    type(1, '7')
    type(2, '4')

    press(az['form.action.save'])

    await screen.findByText(az['form.saved'])
    expect(unsaved()).toBeNull()
    expect(names()).toEqual(['Çay', 'Qəhvə'])
    expect([quantity(1).value, quantity(2).value]).toEqual(['7', '4'])
    // Saved, so the window has the stored count's name.
    const bar = within(screen.getByRole('toolbar', { name: az['nav.item.stocktaking'] }))
    fireEvent.click(bar.getByRole('button', { name: new RegExp(`^${az['form.close']}`) }))
    expect(screen.queryByRole('alertdialog')).toBeNull()
  })

  it('shows a reopened count by name, as saved', async () => {
    stubApi(undefined, storedCount)

    show('c-1')

    await waitFor(() => expect(names()).toEqual(['Çay', 'Qəhvə']))
    expect([quantity(1).value, quantity(2).value]).toEqual(['7', '4'])
    expect(unsaved()).toBeNull()
  })

  it('puts what the warehouse adds to a reopened count in its place by name', async () => {
    stubApi(undefined, { ...storedCount, lines: [line('l-1', 'p-coffee', '4.0000')] })
    show('c-1')
    await waitFor(() => expect(names()).toEqual(['Qəhvə']))

    fireEvent.click(fillButton())

    await waitFor(() => expect(names()).toEqual(['Çay', 'Qəhvə']))
    expect(quantity(2).value).toBe('4')
  })

  it('marks the right row of a reopened count when a post is refused by the server’s line number', async () => {
    // The save before the post sends the lines by name; the answer gives them coffee first again.
    stubApi(undefined, storedCount, {
      reversed: true,
      postRefused: { title: 'Refused', errors: { '/lines/0/countedQuantity': ['no'] } },
    })
    show('c-1')
    await waitFor(() => expect(names()).toEqual(['Çay', 'Qəhvə']))

    fireEvent.click(screen.getByRole('button', { name: az['journal.action.post'] }))
    const yes = () => screen.getByRole<HTMLButtonElement>('button', { name: az['journal.confirm.yes'] })
    await waitFor(() => expect(yes().disabled).toBe(false))
    fireEvent.click(yes())

    // The server's first line is coffee, the second on screen.
    await waitFor(() => expect(document.querySelectorAll('.count-lines tr[data-refused]')).toHaveLength(1))
    expect(document.querySelector('.count-lines tr[data-refused] .count-name')!.textContent).toBe('Qəhvə')
  })
})
