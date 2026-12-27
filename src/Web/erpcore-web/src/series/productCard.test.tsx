import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react'
import { IntlProvider } from 'react-intl'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import en from '../locales/en.json'
import { resetUnsavedChanges } from '../unsaved'
import { RecordCard } from '../pages/RecordCard'
import { held, json, SERIES, STOCK, VOILE, type Sent } from './testing'

const member = vi.hoisted(() => ({ user: {} as Record<string, unknown> }))
vi.mock('../auth/AuthProvider', () => ({ useAuth: () => ({ user: member.user }) }))

const definition = {
  name: 'product',
  label: { en: 'Product' },
  fields: [
    { name: 'code', type: 'string', label: { en: 'Code' } },
    { name: 'name', type: 'string', label: { en: 'Name' } },
    {
      name: 'kind',
      type: 'enum',
      required: true,
      label: { en: 'Kind' },
      options: [
        { value: 'goods', label: { en: 'Goods' } },
        { value: 'service', label: { en: 'Service' } },
      ],
    },
    { name: 'unit', type: 'string', label: { en: 'Unit' } },
    { name: 'isActive', type: 'boolean', label: { en: 'Active' } },
  ],
}

type Options = {
  kind?: 'goods' | 'service'
  tracked?: boolean
  /** The company does not keep series. */
  off?: boolean
  stock?: ReturnType<typeof held>[]
  total?: { productId: string; warehouseId: string; quantity: string }[]
  states?: { isNew: boolean }[]
  /** The answer to a request that changes something; by default it is done. */
  answer?: (call: Sent) => Response | undefined
}

function serve(options: Options = {}) {
  const sent: Sent[] = []
  let tracked = options.tracked ?? true
  let version = 1
  let series = SERIES.map((one) => ({ ...one }))
  let recordReads = 0
  const data = () => ({ code: 'VL', name: 'Voile VL-280', kind: options.kind ?? 'goods', unit: 'm', isActive: true })
  vi.stubGlobal(
    'fetch',
    vi.fn(async (input: RequestInfo | URL, init?: RequestInit) => {
      const path = new URL(String(input), window.location.origin).pathname
      const method = init?.method ?? 'GET'
      if (method !== 'GET') {
        const call = { method, path, body: JSON.parse(String(init?.body ?? '{}')) as Record<string, unknown> }
        sent.push(call)
        const refused = options.answer?.(call)
        if (refused) return refused
        if (path.endsWith('/characteristic-tracking')) {
          tracked = Boolean(call.body.isTracked)
          version += 1
          return json(200, { isTracked: tracked, isSwitchedOn: true })
        }
        if (method === 'POST') {
          const added = { id: 's-new', value: String(call.body.value), isActive: true, version: 1 }
          series = [...series, added]
          return json(200, added)
        }
        if (path.includes('/characteristics/')) {
          const id = path.split('/').pop()!
          series = series.map((one) => (one.id === id ? { ...one, ...(call.body as object), version: one.version + 1 } : one))
          return json(200, series.find((one) => one.id === id))
        }
        version += 1
        return json(200, { id: VOILE, version, data: call.body.data })
      }
      if (path === '/api/metadata/entities/product') return json(200, definition)
      if (path === `/api/metadata/records/product/${VOILE}`) {
        recordReads += 1
        return json(200, { id: VOILE, version, data: data() })
      }
      if (path === `/api/catalog/products/${VOILE}/characteristic-tracking`) return json(200, { isTracked: tracked, isSwitchedOn: !options.off })
      if (path === `/api/catalog/products/${VOILE}/characteristics`) return json(200, series)
      if (path === '/api/inventory/stock/characteristics') return json(200, options.stock ?? STOCK)
      if (path === '/api/inventory/stock') {
        const inSeries = (options.stock ?? STOCK).map(({ productId, warehouseId, quantity }) => ({ productId, warehouseId, quantity }))
        return json(200, options.total ?? inSeries)
      }
      if (path === '/api/inventory/states') return json(200, options.states ?? [{ isNew: true }])
      if (path === '/api/identity/company/calendar') return json(200, { today: '2026-12-26' })
      if (path === '/api/identity/company') return json(200, { baseCurrency: 'AZN' })
      return json(200, [])
    }),
  )
  return { sent, recordReads: () => recordReads }
}

async function renderCard() {
  render(
    <IntlProvider locale="en" messages={en} defaultLocale="en">
      <RecordCard entity="product" id={VOILE} onClose={() => {}} onCopy={() => {}} />
    </IntlProvider>,
  )
  await screen.findByRole('heading', { level: 2, name: 'Voile VL-280' })
}

const mark = () => screen.queryByRole('checkbox', { name: en['series.mark'] }) as HTMLInputElement | null
const marked = async () => screen.findByRole('checkbox', { name: en['series.mark'] }) as Promise<HTMLInputElement>
const list = async () => screen.findByRole('region', { name: en['series.card.title'] })
const row = async (name: string) => (await within(await list()).findByRole('rowheader', { name })).closest('tr')!
const cells = (tr: HTMLElement) => [...tr.querySelectorAll('td')].map((cell) => cell.textContent)
const without = () => document.querySelector('.series-mark-without')?.textContent

const problem = (code: string, more: object = {}) => json(409, { title: 'Refused', code, ...more })

describe('series on the product card', () => {
  beforeEach(() => {
    member.user = { userId: 'u-1', email: 'a@example.com', tenantId: 't-a', permissions: ['*'] }
  })
  afterEach(() => {
    cleanup()
    resetUnsavedChanges()
    vi.unstubAllGlobals()
  })

  it('lists the series of a marked product with what each has in all warehouses', async () => {
    serve({ stock: [...STOCK, held('s-2409', '2.5', 'w-2')] })
    await renderCard()
    expect((await marked()).checked).toBe(true)
    expect(screen.getByText(en['series.mark.hint'])).toBeTruthy()
    await within(await list()).findByRole('columnheader', { name: en['series.card.stock'] })
    expect(cells(await row('L-2409'))).toEqual(['8.5 m', en['series.card.active'], `${en['series.card.rename']}${en['series.card.switchOff']}`])
    expect(cells(await row('L-2301'))).toEqual(['4 m', en['series.card.off'], `${en['series.card.rename']}${en['series.card.switchOn']}`])
    // Everything is in series: nothing to warn of.
    expect(without()).toBeUndefined()
  })

  it('offers the mark on goods only, and only while the company keeps series', async () => {
    serve({ tracked: false })
    await renderCard()
    expect((await marked()).checked).toBe(false)
    expect(screen.queryByRole('region', { name: en['series.card.title'] })).toBeNull()
    cleanup()

    const off = serve({ off: true })
    await renderCard()
    await waitFor(() => expect(vi.mocked(fetch).mock.calls.some(([url]) => String(url).endsWith('/characteristic-tracking'))).toBe(true))
    expect(mark()).toBeNull()
    expect(screen.queryByRole('region', { name: en['series.card.title'] })).toBeNull()
    expect(off.sent).toEqual([])
    cleanup()

    serve({ kind: 'service' })
    await renderCard()
    await screen.findByText(en['product.price.noLists'])
    expect(mark()).toBeNull()
  })

  it('says how much stock has no series, counting only the warehouses the member works in', async () => {
    const total = [
      { productId: VOILE, warehouseId: 'w-1', quantity: '20' },
      { productId: VOILE, warehouseId: 'w-2', quantity: '5' },
      { productId: VOILE, warehouseId: 'w-3', quantity: '7' },
    ]
    serve({ total })
    await renderCard()
    await waitFor(() => expect(without()).toBe('Stock without a series: 17 m. Count it by series in a stock count.'))
    cleanup()

    member.user = { ...member.user, restrictLocations: true, warehouseIds: ['w-1', 'w-2'] }
    serve({ total })
    await renderCard()
    await waitFor(() => expect(without()).toBe('Stock without a series: 10 m. Count it by series in a stock count.'))
    expect(within(await list()).getByRole('columnheader', { name: en['series.card.stock.own'] })).toBeTruthy()
  })

  it('counts only New goods with no series where the company keeps goods states of its own', async () => {
    const part = { canBeSold: true, state: 'New' }
    const total = [
      // Split: only the New part with no series counts.
      {
        productId: VOILE,
        warehouseId: 'w-1',
        quantity: '20',
        parts: [
          { ...part, quantity: '6' },
          { ...part, stateId: 's-1', state: 'Damaged', canBeSold: false, quantity: '4' },
          { ...part, characteristicId: 'c-1', characteristic: 'L-2409', quantity: '10' },
        ],
      },
      // Split with no such part: nothing of it is without a series.
      { productId: VOILE, warehouseId: 'w-2', quantity: '3', parts: [{ ...part, stateId: 's-1', state: 'Damaged', quantity: '3' }] },
      // No split: the whole quantity is New without a series.
      { productId: VOILE, warehouseId: 'w-3', quantity: '7' },
    ]
    serve({ total, states: [{ isNew: true }, { isNew: false }] })
    await renderCard()
    await row('L-2409')
    expect(screen.getByText(en['series.card.stock.newOnly'])).toBeTruthy()
    await waitFor(() => expect(without()).toBe('Stock without a series: 13 m. Count it by series in a stock count.'))
    cleanup()

    member.user = { ...member.user, restrictLocations: true, warehouseIds: ['w-1'] }
    serve({ total, states: [{ isNew: true }, { isNew: false }] })
    await renderCard()
    await waitFor(() => expect(without()).toBe('Stock without a series: 6 m. Count it by series in a stock count.'))
  })

  it('sets the mark at once and reads the record again, so the next save is not refused', async () => {
    const server = serve({ tracked: false, total: [{ productId: VOILE, warehouseId: 'w-1', quantity: '10' }], stock: [] })
    await renderCard()
    fireEvent.click(await marked())
    await waitFor(() => expect(without()).toContain('10 m'))
    expect((await marked()).checked).toBe(true)
    expect(server.sent).toEqual([{ method: 'PUT', path: `/api/catalog/products/${VOILE}/characteristic-tracking`, body: { isTracked: true } }])
    expect(server.recordReads()).toBe(2)
    // Ticking is not typing: nothing is left unsaved.
    expect(screen.queryByText(en['form.unsaved'])).toBeNull()

    fireEvent.change(document.getElementById('name')!, { target: { value: 'Voile' } })
    fireEvent.click(screen.getByRole('button', { name: en['record.save'] }))
    await waitFor(() => expect(server.sent).toHaveLength(2))
    expect(server.sent[1].body.version).toBe(2)
  })

  it('asks to save the card before the mark changes while something typed is unsaved', async () => {
    const server = serve()
    await renderCard()
    const box = await marked()
    fireEvent.change(document.getElementById('name')!, { target: { value: 'Voile' } })
    await screen.findByText(en['form.unsaved'])
    fireEvent.click(box)
    expect(await screen.findByText(en['series.mark.saveFirst'])).toBeTruthy()
    expect((await marked()).checked).toBe(true)
    expect(server.sent).toEqual([])
  })

  it('keeps the mark and names the series and their stock when removing it is refused', async () => {
    serve({ answer: () => problem('catalog.tracking_in_stock', { values: ['L-2409', 'L-2410'] }) })
    await renderCard()
    await row('L-2409')
    fireEvent.click(await marked())
    expect((await screen.findByRole('alert')).textContent).toBe(
      'The mark was not removed: there is stock in series (L-2409 — 6 m, L-2410 — 5 m). That stock has to be zero first.',
    )
    expect((await marked()).checked).toBe(true)
  })

  it('names the unfinished orders, or counts them for who may not read sales', async () => {
    serve({ answer: () => problem('catalog.tracking_on_orders', { orders: ['SO-7', 'SO-9'], orderCount: 2 }) })
    await renderCard()
    fireEvent.click(await marked())
    expect((await screen.findByRole('alert')).textContent).toContain('(SO-7, SO-9)')
    cleanup()

    serve({ answer: () => problem('catalog.tracking_on_orders', { orderCount: 3 }) })
    await renderCard()
    fireEvent.click(await marked())
    expect((await screen.findByRole('alert')).textContent).toContain('(orders: 3)')
  })

  it('adds a series, and says beside the name that it is already there', async () => {
    let taken = true
    const server = serve({ answer: (call) => (call.method === 'POST' && taken ? problem('catalog.characteristic_value_taken') : undefined) })
    await renderCard()
    fireEvent.click(within(await list()).getByRole('button', { name: en['series.card.add'] }))
    const dialog = await screen.findByRole('dialog', { name: en['series.card.new'] })
    const name = within(dialog).getByRole('textbox', { name: en['series.card.name'] })
    fireEvent.change(name, { target: { value: 'L-2409' } })
    fireEvent.click(within(dialog).getByRole('button', { name: new RegExp(`^${en['record.save']}`) }))
    expect((await within(dialog).findByRole('alert')).textContent).toBe('This product already has series “L-2409”.')

    taken = false
    fireEvent.change(name, { target: { value: ' L-2412 ' } })
    fireEvent.click(within(dialog).getByRole('button', { name: new RegExp(`^${en['record.save']}`) }))
    await row('L-2412')
    expect(screen.queryByRole('dialog')).toBeNull()
    expect(server.sent.at(-1)).toEqual({ method: 'POST', path: `/api/catalog/products/${VOILE}/characteristics`, body: { value: 'L-2412' } })
  })

  it('renames a series with its version', async () => {
    const server = serve()
    await renderCard()
    fireEvent.click(within(await row('L-2410')).getByRole('button', { name: en['series.card.rename'] }))
    const dialog = await screen.findByRole('dialog', { name: en['series.card.renameTitle'] })
    const name = within(dialog).getByRole('textbox', { name: en['series.card.name'] }) as HTMLInputElement
    expect(name.value).toBe('L-2410')
    fireEvent.change(name, { target: { value: 'L-2410a' } })
    fireEvent.click(within(dialog).getByRole('button', { name: new RegExp(`^${en['record.save']}`) }))
    await row('L-2410a')
    expect(server.sent).toEqual([
      { method: 'PUT', path: `/api/catalog/products/${VOILE}/characteristics/s-2410`, body: { value: 'L-2410a', isActive: true, version: 1 } },
    ])
  })

  it('switches a series on and off, and says which one could not be switched off', async () => {
    const server = serve({ answer: (call) => (call.body.isActive === false ? problem('catalog.characteristic_in_stock') : undefined) })
    await renderCard()
    fireEvent.click(within(await row('L-2409')).getByRole('button', { name: en['series.card.switchOff'] }))
    expect((await within(await list()).findByRole('alert')).textContent).toBe('“L-2409” was not switched off: this series has stock.')

    fireEvent.click(within(await row('L-2301')).getByRole('button', { name: en['series.card.switchOn'] }))
    await waitFor(async () => expect(cells(await row('L-2301'))[1]).toBe(en['series.card.active']))
    expect(within(await list()).queryByRole('alert')).toBeNull()
    expect(server.sent.map((call) => call.body)).toEqual([
      { value: 'L-2409', isActive: false, version: 1 },
      { value: 'L-2301', isActive: true, version: 1 },
    ])
  })

  it('offers nothing that writes without the right, and no quantities without the right to read stock', async () => {
    member.user = { ...member.user, permissions: ['catalog.read'] }
    serve({ total: [{ productId: VOILE, warehouseId: 'w-1', quantity: '20' }] })
    await renderCard()
    await row('L-2409')
    expect((await marked()).disabled).toBe(true)
    expect(within(await list()).queryByRole('button')).toBeNull()
    expect(within(await list()).queryByRole('columnheader', { name: en['series.card.stock'] })).toBeNull()
    expect(without()).toBeUndefined()
  })
})
