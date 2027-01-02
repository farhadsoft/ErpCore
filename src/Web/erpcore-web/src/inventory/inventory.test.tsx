import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react'
import axe from 'axe-core'
import type { ReactNode } from 'react'
import { IntlProvider } from 'react-intl'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { InWindows } from '../documents/testingWindows'
import az from '../locales/az.json'
import { hasUnsavedChanges, resetUnsavedChanges } from '../unsaved'
import { StockCounts } from './StockCounts'
import { Warehouses } from './Warehouses'

// The journals offer Create only with `inventory.write` (GH #943); these tests are a member who has every right.
vi.mock('../auth/AuthProvider', () => ({
  useAuth: () => ({ user: { userId: 'u-1', email: 'a@example.com', tenantId: 't-a', permissions: ['*'] } }),
}))

vi.mock('../metadata/useRecordNames', () => ({
  useRecordSummaries: () => ({
    'p-1': { name: 'Süd 1 L', code: 'SD-1', unit: 'C62' },
    'p-2': { name: 'Kağız A4', code: null, unit: 'C62' },
  }),
}))

// The reference search has its own tests; here a choice is one click.
vi.mock('../documents/ReferenceSelect', () => ({
  ReferenceSelect: ({
    ariaLabel,
    value,
    label,
    disabled,
    onChange,
  }: {
    ariaLabel: string
    value: string
    label: string
    disabled?: boolean
    onChange: (id: string, label: string) => void
  }) => (
    <button type="button" aria-label={ariaLabel} disabled={disabled} onClick={() => onChange('p-1', 'Süd 1 L')}>
      {value ? label : '…'}
    </button>
  ),
}))

const json = (status: number, body: unknown) =>
  new Response(JSON.stringify(body), { status, headers: { 'Content-Type': 'application/json' } })

const warehouses = [
  { id: 'w-1', code: 'MAIN', name: 'Əsas anbar', isActive: true, version: 1 },
  { id: 'w-2', code: 'OLD', name: 'Köhnə anbar', isActive: false, version: 2 },
]

const summary = { id: 'c-1', warehouseId: 'w-1', status: 'draft', documentId: null, createdAt: '2026-12-05T09:30:00Z', postedAt: null, lineCount: 1 }

const draftCount = {
  id: 'c-1',
  warehouseId: 'w-1',
  status: 'draft',
  documentId: null,
  lines: [{ id: 'l-1', productId: 'p-1', countedQuantity: '7.0000', expectedQuantity: null, difference: null }],
}

const postedCount = {
  ...draftCount,
  status: 'posted',
  documentId: 'd-1',
  lines: [{ id: 'l-1', productId: 'p-1', countedQuantity: '7.0000', expectedQuantity: '10.0000', difference: '-3.0000' }],
}

type Call = { method: string; path: string; query: URLSearchParams; body: unknown; key: string | null }

/** Answers `"METHOD /path"` from `answers` (the warehouse list is built in), anything else with 404, and keeps every call. */
function stubApi(answers: Record<string, () => Response | Promise<Response>> = {}) {
  const calls: Call[] = []
  vi.stubGlobal(
    'fetch',
    vi.fn(async (input: RequestInfo | URL, init?: RequestInit) => {
      const url = new URL(String(input), window.location.origin)
      const method = init?.method ?? 'GET'
      calls.push({
        method,
        path: url.pathname,
        query: url.searchParams,
        body: typeof init?.body === 'string' ? JSON.parse(init.body) : null,
        key: new Headers(init?.headers).get('Idempotency-Key'),
      })
      const answer = answers[`${method} ${url.pathname}`]
      if (answer) return answer()
      if (method === 'GET' && url.pathname === '/api/inventory/warehouses') return json(200, warehouses)
      // The question before a count is posted asks for unposted documents; there are none unless a test says so.
      if (method === 'POST' && url.pathname === '/api/inventory/counts/unposted-documents') return json(200, { total: 0, documents: [] })
      // The question before a count is posted reads the warehouse (ERPCO-805): it holds nothing here.
      if (url.pathname === '/api/metadata/records/product') return json(200, { items: [], nextCursor: null })
      if (url.pathname === '/api/inventory/stock') return json(200, [])
      if (url.pathname === '/api/inventory/stock/goods') return json(200, [])
      return json(404, { title: 'Not stubbed' })
    }),
  )
  return { sent: (method: string, path: string) => calls.filter((call) => call.method === method && call.path === path) }
}

function show(node: ReactNode) {
  render(
    <IntlProvider locale="az" messages={az} defaultLocale="en">
      {/* The shell puts every screen inside its main landmark. */}
      <main>{node}</main>
    </IntlProvider>,
  )
}

const button = (name: string | RegExp) => screen.getByRole('button', { name })
/** Yes, once it is on: before a count is posted it waits for the unposted documents. */
async function yes() {
  const confirm = button(az['journal.confirm.yes']) as HTMLButtonElement
  await vi.waitFor(() => expect(confirm.disabled).toBe(false))
  fireEvent.click(confirm)
}
// A count's window lies over its list: the rows that count are those of the window in front.
const bodyRows = () =>
  Array.from((document.querySelector('.window-pane:not([hidden])') ?? document.body).querySelectorAll<HTMLTableRowElement>('tbody tr'))
const cells = (row: HTMLElement) => Array.from(row.querySelectorAll('td'), (cell) => cell.textContent?.replace(/\s/g, ' '))
const type = (label: string, value: string) => fireEvent.change(screen.getByLabelText(label), { target: { value } })
const violations = async () =>
  (await axe.run(document.body, { rules: { 'color-contrast': { enabled: false } } })).violations.map((v) => v.id)

/** A request that stays open until `answer` is called, so the screen can be looked at while it waits. */
function held() {
  let answer!: (response: Response) => void
  const response = new Promise<Response>((resolve) => (answer = resolve))
  return { response: () => response, answer }
}

// A field is disabled by itself or by the fieldset around it; only the selector knows both.
const locked = (element: HTMLElement) => element.matches(':disabled')

const COUNTS = '/api/inventory/counts'
const quantity = `${az['count.counted']} (sətir 1)`

async function openNewCount() {
  show(<InWindows><StockCounts /></InWindows>)
  await screen.findByText(az['journal.empty.rows'])
  fireEvent.click(button(az['journal.action.create']))
}

const warehouse = () => screen.getByRole<HTMLInputElement>('combobox', { name: az['form.field.warehouse'] })

async function fillCount() {
  fireEvent.change(warehouse(), { target: { value: 'Əsas' } })
  fireEvent.click(await screen.findByRole('option', { name: 'Əsas anbar' }))
  fireEvent.click(button('Məhsul (sətir 1)'))
  type(quantity, '7,5')
}

async function openStoredCount() {
  show(<InWindows><StockCounts /></InWindows>)
  await waitFor(() => expect(bodyRows()).toHaveLength(1))
  fireEvent.click(within(bodyRows()[0]).getByRole('button'))
  await screen.findByRole('button', { name: az['form.close'] })
}

afterEach(() => {
  cleanup()
  vi.unstubAllGlobals()
})
beforeEach(() => resetUnsavedChanges())

describe('stock count journal (ERPCO-249)', () => {
  it('lists counts with the warehouse name, line count and status, and filters on the server', async () => {
    const api = stubApi({ [`GET ${COUNTS}`]: () => json(200, [summary]) })
    show(<InWindows><StockCounts /></InWindows>)

    await waitFor(() => expect(bodyRows()).toHaveLength(1))
    await waitFor(() => expect(cells(bodyRows()[0])[3]).toBe('Əsas anbar'))
    expect(cells(bodyRows()[0])[0]).toBe(az['sales.status.draft'])
    expect(cells(bodyRows()[0])[1]).toBe('—')
    expect(cells(bodyRows()[0])[4]).toBe('1')
    expect(screen.getByText('1 sənəd')).toBeTruthy()

    type(az['journal.filter.status'], 'posted')
    type(az['journal.column.warehouse'], 'w-1')

    await waitFor(() => {
      const query = api.sent('GET', COUNTS).at(-1)!.query
      expect([query.get('status'), query.get('warehouseId')]).toEqual(['posted', 'w-1'])
    })
  })

  it('lists the number and date of a count, and turns the page with the cursor of the answer (GH #772)', async () => {
    const numbered = { ...summary, number: 'SY-000003', documentDate: '2026-12-22' }
    const api = stubApi({
      [`GET ${COUNTS}`]: () =>
        new Response(JSON.stringify([numbered]), {
          status: 200,
          headers: { 'Content-Type': 'application/json', 'Next-Cursor': 'k-2' },
        }),
    })
    show(<InWindows><StockCounts /></InWindows>)

    await waitFor(() => expect(bodyRows()).toHaveLength(1))
    expect(cells(bodyRows()[0]).slice(1, 3)).toEqual(['SY-000003', '22.12.2026'])
    fireEvent.click(button(az['records.pager.next']))

    await waitFor(() => expect(api.sent('GET', COUNTS).at(-1)!.query.get('cursor')).toBe('k-2'))
    expect(api.sent('GET', COUNTS).at(-1)!.query.get('limit')).toBeTruthy()
  })

  it('says so when the user may not read counts', async () => {
    stubApi({ [`GET ${COUNTS}`]: () => json(403, {}) })
    show(<InWindows><StockCounts /></InWindows>)

    expect((await screen.findByRole('alert')).textContent).toContain(az['journal.forbidden'])
    expect(screen.queryByText(az['journal.empty.rows'])).toBeNull()
  })

  it('has no accessibility violations', async () => {
    stubApi({ [`GET ${COUNTS}`]: () => json(200, [summary]) })
    show(<InWindows><StockCounts /></InWindows>)
    await waitFor(() => expect(bodyRows()).toHaveLength(1))

    expect(await violations()).toEqual([])
  })
})

describe('stock count form (ERPCO-249)', () => {
  it('names what is missing and sends nothing', async () => {
    const api = stubApi({ [`GET ${COUNTS}`]: () => json(200, []) })
    await openNewCount()

    fireEvent.click(button(az['form.action.save']))

    const alert = screen.getByRole('alert').textContent
    // An empty line is not counted, so it lacks nothing of its own (ERPCO-805).
    for (const part of ['Anbar', az['count.nothing'].replace(/\.$/, '')]) expect(alert).toContain(part)
    expect(alert).not.toContain('(sətir 1)')
    expect(api.sent('POST', COUNTS)).toHaveLength(0)
  })

  it('drops each field from the sentence as it is filled, and says number and date as text (GH #881)', async () => {
    stubApi({ [`GET ${COUNTS}`]: () => json(200, []) })
    await openNewCount()
    for (const label of [az['journal.column.number'], az['journal.column.date']]) {
      expect(screen.getByText(label, { selector: '.document-fields span' }).parentElement!.textContent).toBe(label + az['form.assignedOnPost'])
    }
    fireEvent.click(button(az['form.action.save']))
    expect(screen.getByRole('alert').textContent).toContain('Anbar')

    fireEvent.change(warehouse(), { target: { value: 'Əsas' } })
    fireEvent.click(await screen.findByRole('option', { name: 'Əsas anbar' }))
    expect(screen.getByRole('alert').textContent).not.toContain('Anbar')

    fireEvent.click(button('Məhsul (sətir 1)'))
    type(quantity, '1')
    expect(screen.queryByRole('alert')).toBeNull()
  })

  it('refuses a negative counted quantity, which the server would accept', async () => {
    const api = stubApi({ [`GET ${COUNTS}`]: () => json(200, []) })
    await openNewCount()
    await fillCount()
    type(quantity, '-3')

    fireEvent.click(button(az['form.action.save']))

    const alert = screen.getByRole('alert')
    fireEvent.click(within(alert).getByRole('button', { name: /^Sətir 1, Süd 1 L, SD-1: faktiki miqdar «-3». Sıfır və ya müsbət/ }))
    expect(document.activeElement).toBe(screen.getByLabelText(quantity))
    expect(screen.getByLabelText(quantity).getAttribute('aria-invalid')).toBe('true')
    expect(api.sent('POST', COUNTS)).toHaveLength(0)
  })

  it('offers only active warehouses, creates with a dot decimal, then updates the same draft', async () => {
    const api = stubApi({
      [`GET ${COUNTS}`]: () => json(200, []),
      [`POST ${COUNTS}`]: () => json(201, draftCount),
      [`PUT ${COUNTS}/c-1/lines`]: () => json(200, draftCount),
    })
    await openNewCount()
    fireEvent.change(warehouse(), { target: { value: 'anbar' } })
    await screen.findByRole('option', { name: 'Əsas anbar' })
    expect(screen.queryByRole('option', { name: 'Köhnə anbar' })).toBeNull()
    await fillCount()
    expect(hasUnsavedChanges()).toBe(true)

    fireEvent.click(button(az['form.action.save']))
    await screen.findByText(az['form.saved'])
    expect(api.sent('POST', COUNTS)[0].body).toEqual({
      warehouseId: 'w-1',
      lines: [{ productId: 'p-1', countedQuantity: '7.5' }],
    })
    // The message can be on screen before the effect that clears the unsaved flag has run.
    await waitFor(() => expect(hasUnsavedChanges()).toBe(false))
    expect(warehouse().disabled).toBe(true)

    type(quantity, '9')
    fireEvent.click(button(az['form.action.save']))
    await waitFor(() => expect(api.sent('PUT', `${COUNTS}/c-1/lines`)).toHaveLength(1))
    expect(api.sent('PUT', `${COUNTS}/c-1/lines`)[0].body).toEqual([{ productId: 'p-1', countedQuantity: '9' }])
    expect(api.sent('POST', COUNTS)).toHaveLength(1)
  })

  it('refuses more than four decimals, which the server would round without a word', async () => {
    const api = stubApi({ [`GET ${COUNTS}`]: () => json(200, []) })
    await openNewCount()
    await fillCount()
    type(quantity, '1,00005')

    fireEvent.click(button(az['form.action.save']))

    expect(screen.getByRole('alert').textContent).toContain('4 onluq')
    expect(api.sent('POST', COUNTS)).toHaveLength(0)
  })

  it('locks what can be typed while the count is being saved, so nothing typed is lost', async () => {
    const save = held()
    stubApi({ [`GET ${COUNTS}`]: () => json(200, []), [`POST ${COUNTS}`]: save.response })
    await openNewCount()
    await fillCount()
    const fields = () => [
      screen.getByLabelText(quantity),
      button('Məhsul (sətir 1)'),
      button(az['form.line.add']),
      button(/Süd 1 L/),
    ]

    fireEvent.click(button(az['form.action.save']))

    expect(fields().map(locked)).toEqual([true, true, true, true])

    save.answer(json(201, draftCount))
    await screen.findByText(az['form.saved'])
    expect(fields().map(locked)).toEqual([false, false, false, false])
  })

  it("shows a saved line's quantity without empty zeros, in the box being edited too (GH #967)", async () => {
    stubApi({
      [`GET ${COUNTS}`]: () => json(200, [summary]),
      [`GET ${COUNTS}/c-1`]: () => json(200, draftCount),
    })
    await openStoredCount()

    const box = screen.getByLabelText(quantity) as HTMLInputElement
    fireEvent.focus(box)
    expect(box.value).toBe('7')
  })

  it('posts only after the question, then shows the expected quantity and the difference read-only', async () => {
    const api = stubApi({
      [`GET ${COUNTS}`]: () => json(200, [summary]),
      [`GET ${COUNTS}/c-1`]: () => json(200, draftCount),
      [`PUT ${COUNTS}/c-1/lines`]: () => json(200, draftCount),
      [`POST ${COUNTS}/c-1/post`]: () => json(200, postedCount),
    })
    await openStoredCount()

    fireEvent.click(button(az['journal.action.post']))
    expect(api.sent('POST', `${COUNTS}/c-1/post`)).toHaveLength(0)
    await yes()

    await screen.findByRole('columnheader', { name: az['count.difference'] })
    // A posted count: the product with its code, each quantity with its unit and no empty zeros (GH #967).
    expect(cells(bodyRows()[0])).toEqual(['1', 'Süd 1 L SD-1', '10 Ədəd', '7 Ədəd', '−3 Ədəd'])
    expect(screen.queryByRole('button', { name: az['form.action.save'] })).toBeNull()
    expect(screen.queryByRole('button', { name: az['form.line.add'] })).toBeNull()
  })

  it('saves what is on screen before posting, even when nothing was typed: the stored lines may have changed', async () => {
    const order: string[] = []
    const api = stubApi({
      [`GET ${COUNTS}`]: () => json(200, [summary]),
      [`GET ${COUNTS}/c-1`]: () => json(200, draftCount),
      [`PUT ${COUNTS}/c-1/lines`]: () => (order.push('save'), json(200, draftCount)),
      [`POST ${COUNTS}/c-1/post`]: () => (order.push('post'), json(200, postedCount)),
    })
    await openStoredCount()

    fireEvent.click(button(az['journal.action.post']))
    await yes()

    await screen.findByRole('columnheader', { name: az['count.difference'] })
    expect(order).toEqual(['save', 'post'])
    expect(api.sent('PUT', `${COUNTS}/c-1/lines`)[0].body).toEqual([{ productId: 'p-1', countedQuantity: '7' }])
  })

  it('drops the saved notice once the count is posted', async () => {
    stubApi({
      [`GET ${COUNTS}`]: () => json(200, [summary]),
      [`GET ${COUNTS}/c-1`]: () => json(200, draftCount),
      [`PUT ${COUNTS}/c-1/lines`]: () => json(200, draftCount),
      [`POST ${COUNTS}/c-1/post`]: () => json(200, postedCount),
    })
    await openStoredCount()
    fireEvent.click(button(az['form.action.save']))
    await screen.findByText(az['form.saved'])

    fireEvent.click(button(az['journal.action.post']))
    await yes()

    await screen.findByRole('columnheader', { name: az['count.difference'] })
    expect(screen.queryByText(az['form.saved'])).toBeNull()
  })

  it('retries a create whose answer was lost with the same key (GH #279)', async () => {
    let attempt = 0
    const api = stubApi({
      [`GET ${COUNTS}`]: () => json(200, []),
      [`POST ${COUNTS}`]: () => (++attempt === 1 ? Promise.reject(new TypeError('Failed to fetch')) : json(201, draftCount)),
    })
    await openNewCount()
    await fillCount()

    fireEvent.click(button(az['form.action.save']))
    await screen.findByRole('alert')
    fireEvent.click(button(az['form.action.save']))
    await screen.findByText(az['form.saved'])

    const [lost, retried] = api.sent('POST', COUNTS)
    expect(lost.key).toBeTruthy()
    expect(retried.key).toBe(lost.key)
  })

  it('takes a new key when the count changed after a lost answer (GH #279)', async () => {
    let attempt = 0
    const api = stubApi({
      [`GET ${COUNTS}`]: () => json(200, []),
      [`POST ${COUNTS}`]: () => (++attempt === 1 ? Promise.reject(new TypeError('Failed to fetch')) : json(201, draftCount)),
    })
    await openNewCount()
    await fillCount()

    fireEvent.click(button(az['form.action.save']))
    await screen.findByRole('alert')
    type(quantity, '8')
    fireEvent.click(button(az['form.action.save']))
    await screen.findByText(az['form.saved'])

    const [lost, edited] = api.sent('POST', COUNTS)
    expect(edited.key).toBeTruthy()
    expect(edited.key).not.toBe(lost.key)
  })

  it('keeps the created draft when posting is refused, so a retry does not create a second count', async () => {
    const api = stubApi({
      [`GET ${COUNTS}`]: () => json(200, []),
      [`POST ${COUNTS}`]: () => json(201, draftCount),
      [`PUT ${COUNTS}/c-1/lines`]: () => json(200, draftCount),
      [`POST ${COUNTS}/c-1/post`]: () => json(409, { title: 'Stock would go below zero.', code: 'inventory.insufficient_stock' }),
    })
    await openNewCount()
    await fillCount()

    for (let attempt = 1; attempt <= 2; attempt++) {
      fireEvent.click(button(az['journal.action.post']))
      await yes()
      await waitFor(() => expect(api.sent('POST', `${COUNTS}/c-1/post`)).toHaveLength(attempt))
      expect((await screen.findByRole('alert')).textContent).toContain(az['refusal.inventory.insufficient_stock'])
    }

    expect(api.sent('POST', COUNTS)).toHaveLength(1)
  })

  it('says which product is short when a count is refused for stock', async () => {
    stubApi({
      [`GET ${COUNTS}`]: () => json(200, []),
      [`POST ${COUNTS}`]: () => json(201, draftCount),
      [`PUT ${COUNTS}/c-1/lines`]: () => json(200, draftCount),
      [`POST ${COUNTS}/c-1/post`]: () =>
        json(409, {
          title: 'Only 1.5 of P-1 Süd in stock; 2 requested.',
          code: 'inventory.insufficient_stock',
          productCode: 'P-1',
          productName: 'Süd',
          available: '1.5',
          requested: '2',
        }),
    })
    await openNewCount()
    await fillCount()
    fireEvent.click(button(az['journal.action.post']))
    await yes()

    expect((await screen.findByRole('alert')).textContent).toContain(
      'Süd (P-1): anbarda kifayət qədər yoxdur. Mövcud: 1,5, tələb olunan: 2.',
    )
  })

  it('marks what moved after it was counted, and says "counted again" on that one save only (decision 121)', async () => {
    let version = 3
    const api = stubApi({
      [`GET ${COUNTS}`]: () => json(200, [summary]),
      [`GET ${COUNTS}/c-1`]: () => json(200, { ...draftCount, version }),
      [`PUT ${COUNTS}/c-1/lines`]: () => json(200, { ...draftCount, version: ++version }),
      [`POST ${COUNTS}/c-1/post`]: () =>
        json(409, {
          title: 'The stock of these products moved after they were counted: SD-1 Süd 1 L.',
          code: 'inventory.count_moved',
          products: [{ productId: 'p-1', productCode: 'SD-1', productName: 'Süd 1 L' }],
        }),
    })
    await openStoredCount()
    const recounted = `${az['count.recounted']} (sətir 1)`
    expect(screen.queryByRole('button', { name: recounted })).toBeNull()

    fireEvent.click(button(az['journal.action.post']))
    await yes()

    expect((await screen.findByRole('alert')).textContent).toContain(az['refusal.inventory.count_moved'])
    expect(bodyRows()[0].dataset.refused).toBe('quantity')
    expect(screen.getByLabelText(quantity).getAttribute('aria-invalid')).toBe('true')
    // The post carries the version the save before it was answered with.
    expect(api.sent('POST', `${COUNTS}/c-1/post`)[0].body).toEqual({ version: 4 })

    type(quantity, '6')
    fireEvent.click(button(recounted))
    await screen.findByText(az['form.saved'])
    fireEvent.click(button(az['form.action.save']))
    await waitFor(() => expect(api.sent('PUT', `${COUNTS}/c-1/lines`)).toHaveLength(3))

    const saves = api.sent('PUT', `${COUNTS}/c-1/lines`)
    expect(saves.map((save) => save.query.get('version'))).toEqual(['3', '4', '5'])
    expect(saves.map((save) => save.body)).toEqual([
      [{ productId: 'p-1', countedQuantity: '7' }],
      [{ productId: 'p-1', countedQuantity: '6', recounted: true }],
      // The fake server answers its own stored 7, which the screen then shows.
      [{ productId: 'p-1', countedQuantity: '7' }],
    ])
    expect(screen.queryByRole('button', { name: recounted })).toBeNull()
    expect(bodyRows()[0].dataset.refused).toBeUndefined()
  })

  it('keeps the mark when the "counted again" save is refused', async () => {
    let saves = 0
    stubApi({
      [`GET ${COUNTS}`]: () => json(200, [summary]),
      [`GET ${COUNTS}/c-1`]: () => json(200, { ...draftCount, version: 1 }),
      [`PUT ${COUNTS}/c-1/lines`]: () =>
        ++saves === 1
          ? json(200, { ...draftCount, version: 2 })
          : json(409, { title: 'The count changed since it was read.', code: 'inventory.count_stale' }),
      [`POST ${COUNTS}/c-1/post`]: () =>
        json(409, { title: 'Moved.', code: 'inventory.count_moved', products: [{ productId: 'p-1' }] }),
    })
    await openStoredCount()
    fireEvent.click(button(az['journal.action.post']))
    await yes()

    fireEvent.click(await screen.findByRole('button', { name: `${az['count.recounted']} (sətir 1)` }))

    await waitFor(() => expect(screen.getByRole('alert').textContent).toContain(az['refusal.inventory.count_stale']))
    expect(bodyRows()[0].dataset.refused).toBe('quantity')
  })

  it('names the row of a refused post by the stored count’s line order, not the order on screen', async () => {
    // On screen the lines stand by name: Kağız A4 (p-2) over Süd 1 L (p-1).
    const lines = [
      { id: 'l-1', productId: 'p-1', countedQuantity: '7.0000', expectedQuantity: null, difference: null },
      { id: 'l-2', productId: 'p-2', countedQuantity: '1.0000', expectedQuantity: null, difference: null },
    ]
    stubApi({
      [`GET ${COUNTS}`]: () => json(200, [summary]),
      [`GET ${COUNTS}/c-1`]: () => json(200, { ...draftCount, version: 1, lines }),
      // The saved count lists its lines by product: here the second one on screen comes first.
      [`PUT ${COUNTS}/c-1/lines`]: () => json(200, { ...draftCount, version: 2, lines }),
      [`POST ${COUNTS}/c-1/post`]: () =>
        json(422, {
          title: "The product 'Kağız A4' is a service and has no stock.",
          code: 'inventory.product_not_stocked',
          errors: { '/lines/1/productId': ['A service product has no stock.'] },
        }),
    })
    await openStoredCount()
    fireEvent.click(button(az['journal.action.post']))
    await yes()

    expect(await screen.findByRole('button', { name: 'Sətir 1: Kağız A4' })).toBeTruthy()
    expect(screen.getByRole('alert').textContent).toContain(az['refusal.inventory.product_not_stocked'])
    expect(bodyRows().map((row) => row.dataset.refused)).toEqual(['quantity', undefined])
  })

  it('asks before leaving unsaved work', async () => {
    stubApi({ [`GET ${COUNTS}`]: () => json(200, []) })
    await openNewCount()
    await fillCount()

    fireEvent.click(button(az['form.close']))

    expect(screen.getByRole('alertdialog', { name: az['form.leave.confirm'] })).toBeTruthy()
    fireEvent.click(button(az['form.leave.no']))
    expect((screen.getByLabelText(quantity) as HTMLInputElement).value).toBe('7,5')
    fireEvent.click(button(az['form.close']))
    fireEvent.click(button(az['form.leave.yes']))
    await screen.findByText(az['journal.empty.rows'])
    expect(hasUnsavedChanges()).toBe(false)
  })

  it('says so when the user may not change stock, and keeps what was typed', async () => {
    stubApi({ [`GET ${COUNTS}`]: () => json(200, []), [`POST ${COUNTS}`]: () => json(403, {}) })
    await openNewCount()
    await fillCount()

    fireEvent.click(button(az['form.action.save']))

    expect((await screen.findByRole('alert')).textContent).toContain(az['inventory.forbidden'])
    expect(hasUnsavedChanges()).toBe(true)
  })

  it('shows why a count could not be loaded', async () => {
    stubApi({ [`GET ${COUNTS}`]: () => json(200, [summary]), [`GET ${COUNTS}/c-1`]: () => json(404, { title: 'No such count.' }) })
    await openStoredCount()

    expect((await screen.findByRole('alert')).textContent).toContain('No such count.')
  })

  it('has no accessibility violations', async () => {
    stubApi({ [`GET ${COUNTS}`]: () => json(200, []) })
    await openNewCount()

    expect(await violations()).toEqual([])
  })
})

describe('warehouse create and edit (ERPCO-249)', () => {
  const PATH = '/api/inventory/warehouses'

  async function openList() {
    show(<Warehouses />)
    await waitFor(() => expect(bodyRows()).toHaveLength(2))
  }

  it('creates a warehouse from + Yarat', async () => {
    const api = stubApi({
      [`POST ${PATH}`]: () => json(201, { id: 'w-3', code: 'B', name: 'Yeni', isActive: true, kind: 'shop', version: 1 }),
      'PUT /api/parties/retail-buyers/w-3': () => new Response(null, { status: 204 }),
    })
    await openList()
    fireEvent.click(button(az['journal.action.create']))
    // The company has no shop, so the new warehouse starts as one (ERPCO-937).
    await waitFor(() => expect(screen.getByRole<HTMLSelectElement>('combobox', { name: az['journal.column.kind'] }).value).toBe('shop'))
    type(az['journal.column.code'], 'B')
    type(`${az['journal.column.name']} *`, 'Yeni')

    fireEvent.click(button(az['record.save']))

    await screen.findByText(az['form.saved'])
    expect(api.sent('POST', PATH)[0].body).toEqual({ code: 'B', name: 'Yeni', isActive: true, kind: 'shop' })
    expect(screen.getByRole('heading', { name: 'Yeni' })).toBeTruthy()
    expect(hasUnsavedChanges()).toBe(false)
  })

  it('edits an opened warehouse and marks it inactive', async () => {
    const api = stubApi({ [`PUT ${PATH}/w-1`]: () => json(200, { ...warehouses[0], isActive: false }) })
    await openList()
    fireEvent.click(within(bodyRows()[0]).getByRole('button', { name: 'MAIN' }))
    fireEvent.click(screen.getByRole('checkbox', { name: az['warehouse.active'] }))

    fireEvent.click(button(az['record.save']))

    await screen.findByText(az['form.saved'])
    expect(api.sent('PUT', `${PATH}/w-1`)[0].body).toEqual({ code: 'MAIN', name: 'Əsas anbar', isActive: false, kind: 'warehouse' })
  })

  it('sets the kind of a warehouse to shop and shows the saved one (ERPCO-688)', async () => {
    // Decision 182: the manager's choice of the kind also asks for the shop's retail buyer.
    const api = stubApi({
      [`PUT ${PATH}/w-1`]: () => json(200, { ...warehouses[0], kind: 'shop' }),
      'GET /api/parties/retail-buyers': () => json(200, []),
      'PUT /api/parties/retail-buyers/w-1': () => new Response(null, { status: 204 }),
    })
    await openList()
    fireEvent.click(within(bodyRows()[0]).getByRole('button', { name: 'MAIN' }))
    const kind = () => screen.getByLabelText<HTMLSelectElement>(az['journal.column.kind'])
    expect([...kind().options].map((option) => option.textContent)).toEqual(['Anbar', 'Mağaza'])
    expect(kind().value).toBe('warehouse')

    fireEvent.change(kind(), { target: { value: 'shop' } })
    fireEvent.click(button(az['record.save']))

    await screen.findByText(az['form.saved'])
    expect(api.sent('PUT', `${PATH}/w-1`)[0].body).toEqual({ code: 'MAIN', name: 'Əsas anbar', isActive: true, kind: 'shop' })
    expect(api.sent('PUT', '/api/parties/retail-buyers/w-1')[0].body).toEqual({ offered: true })
    expect(kind().value).toBe('shop')
    expect(hasUnsavedChanges()).toBe(false)
  })

  it('says the warehouse was saved and its retail buyer was not, when the second call fails (ERPCO-757)', async () => {
    stubApi({
      [`PUT ${PATH}/w-1`]: () => json(200, { ...warehouses[0], kind: 'shop' }),
      'GET /api/parties/retail-buyers': () => json(200, []),
      'PUT /api/parties/retail-buyers/w-1': () => json(500, { title: 'Alınmadı.' }),
    })
    await openList()
    fireEvent.click(within(bodyRows()[0]).getByRole('button', { name: 'MAIN' }))
    fireEvent.change(screen.getByLabelText(az['journal.column.kind']), { target: { value: 'shop' } })

    fireEvent.click(button(az['record.save']))

    const start = az['retail.admin.buyerFailed'].split('{reason}')[0]
    expect((await screen.findByRole('alert')).textContent).toContain(start)
    expect(screen.queryByText(az['form.saved'])).toBeNull()
  })

  it('keeps the saved tick when the buyer list cannot be read again (ERPCO-757)', async () => {
    let reads = 0
    stubApi({
      [`PUT ${PATH}/w-1`]: () => json(200, { ...warehouses[0], kind: 'shop' }),
      'GET /api/parties/retail-buyers': () => (reads++ === 0 ? json(200, []) : json(500, { title: 'Alınmadı.' })),
      'PUT /api/parties/retail-buyers/w-1': () => new Response(null, { status: 204 }),
    })
    await openList()
    fireEvent.click(within(bodyRows()[0]).getByRole('button', { name: 'MAIN' }))
    fireEvent.change(screen.getByLabelText(az['journal.column.kind']), { target: { value: 'shop' } })

    fireEvent.click(button(az['record.save']))

    await screen.findByText(az['form.saved'])
    expect(screen.getByRole<HTMLInputElement>('checkbox', { name: az['retail.admin.toggle'] }).checked).toBe(true)
    expect(screen.queryByRole('alert')).toBeNull()
    expect(hasUnsavedChanges()).toBe(false)
  })

  it('locks the fields while the warehouse is being saved, so nothing typed is lost', async () => {
    const save = held()
    stubApi({ [`PUT ${PATH}/w-1`]: save.response })
    await openList()
    fireEvent.click(within(bodyRows()[0]).getByRole('button', { name: 'MAIN' }))
    const fields = () => [
      screen.getByLabelText(`${az['journal.column.code']} *`),
      screen.getByLabelText(`${az['journal.column.name']} *`),
      screen.getByRole('checkbox', { name: az['warehouse.active'] }),
    ]

    fireEvent.click(button(az['record.save']))

    expect(fields().map(locked)).toEqual([true, true, true])

    save.answer(json(200, warehouses[0]))
    await screen.findByText(az['form.saved'])
    expect(fields().map(locked)).toEqual([false, false, false])
  })

  it('puts the server refusal on the field it names', async () => {
    stubApi({
      [`POST ${PATH}`]: () =>
        json(409, { title: 'Code taken.', code: 'inventory.warehouse_code_taken', errors: { '/code': ['Already used.'] }, holder: { code: 'MAIN', name: 'Əsas anbar', isActive: false } }),
    })
    await openList()
    fireEvent.click(button(az['journal.action.create']))
    type(az['journal.column.code'], 'MAIN')
    type(`${az['journal.column.name']} *`, 'İkinci')

    fireEvent.click(button(az['record.save']))

    expect((await screen.findByRole('alert')).textContent).toBe(az['warehouse.error.fields'])
    const code = screen.getByLabelText(az['journal.column.code'])
    expect(code.getAttribute('aria-invalid')).toBe('true')
    expect(document.getElementById(code.getAttribute('aria-describedby')!)?.textContent).toBe(
      'MAIN kodu artıq “Əsas anbar” anbarındadır (aktiv deyil). Başqa kod yazın.',
    )
  })

  it('names what is missing, asks before leaving unsaved work, and has no accessibility violations', async () => {
    const api = stubApi()
    await openList()
    expect(await violations()).toEqual([])
    fireEvent.click(button(az['journal.action.create']))

    fireEvent.click(button(az['record.save']))
    // A new warehouse may leave the code to the program, so only the name is asked for.
    expect(screen.getByRole('alert').textContent).toBe(`${az['validation.summary.notSaved']} ${az['journal.column.name']}: ${az['validation.required']}`)
    expect(api.sent('POST', PATH)).toHaveLength(0)

    type(az['journal.column.code'], 'B')
    expect(screen.getByRole('alert').textContent).toBe(`${az['validation.summary.notSaved']} ${az['journal.column.name']}: ${az['validation.required']}`)
    expect(await violations()).toEqual([])
    fireEvent.click(button(az['product.close']))
    expect(screen.getByRole('alertdialog', { name: az['form.leave.confirm'] })).toBeTruthy()
    fireEvent.click(button(az['form.leave.yes']))
    await waitFor(() => expect(bodyRows()).toHaveLength(2))
  })
})
