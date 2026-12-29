import { act, cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react'
import { IntlProvider } from 'react-intl'
import { afterEach, describe, expect, it, vi } from 'vitest'
import { WindowContext } from '../components/windowContext'
import en from '../locales/en.json'
import { StockLookup } from './StockLookup'

/*
 * The stock screen (GH #893) against mocked answers of its reads: the product search, GET /api/inventory/stock and
 * GET /api/catalog/barcodes. Every answer carries cost and price fields the real reads do not send, so that a screen that
 * started to show one would be seen.
 */

const LEAKS = { cost: '21.94', unitCost: '21.94', value: '87.76', price: '35.50', purchasePrice: '21.94' }

type Item = { id: string; data: Record<string, unknown>; markedForDeletion?: boolean }

const product = (id: string, name: string, code = `C-${id}`, data: Record<string, unknown> = {}): Item => ({
  id,
  ...LEAKS,
  data: { code, name, kind: 'goods', unit: 'C62', isActive: true, ...LEAKS, ...data },
})

type Line = { productId: string; warehouseId: string; quantity: string; sellableQuantity?: string; parts?: object[] }
const line = (productId: string, warehouseId: string, quantity: string): Line => ({ productId, warehouseId, quantity })

const warehouses = [
  { id: 'w-main', code: 'M', name: 'Main', isActive: true, ...LEAKS },
  { id: 'w-shop', code: 'S', name: 'Shop', isActive: true },
  { id: 'w-old', code: 'O', name: 'Old', isActive: false },
]

type Catalog = {
  /** Pages of the name search, by the search text; a page holds what one answer lists. */
  search: Record<string, Item[][]>
  stock?: Line[]
  barcodes?: Record<string, string>
  codes?: Record<string, Item>
  byId?: Item[]
}

const answer = (body: unknown, status = 200) => new Response(JSON.stringify(body), { status })

/** Answers the reads from `catalog`; `hold` may take over one request and answer it later, whatever its signal says. */
function stubApi(catalog: Catalog, hold?: (url: URL) => Promise<Response> | undefined) {
  const requests: URL[] = []
  vi.stubGlobal(
    'fetch',
    vi.fn(async (input: RequestInfo | URL) => {
      const url = new URL(String(input), 'http://localhost')
      requests.push(url)
      const held = hold?.(url)
      if (held) return held

      if (url.pathname === '/api/inventory/warehouses') return answer(warehouses)
      if (url.pathname === '/api/inventory/stock') {
        const ids = url.searchParams.getAll('productId')
        return answer((catalog.stock ?? []).filter((row) => ids.includes(row.productId)).map((row) => ({ ...LEAKS, ...row })))
      }
      if (url.pathname === '/api/catalog/barcodes') {
        const code = url.searchParams.get('code') ?? ''
        const productId = catalog.barcodes?.[code]
        return answer(productId ? [{ id: 'b-1', productId, code, kind: 'ean13', ...LEAKS }] : [])
      }
      if (url.pathname.startsWith('/api/metadata/records/product/')) {
        const id = url.pathname.split('/').pop()
        const found = catalog.byId?.find((item) => item.id === id)
        return found ? answer(found) : answer({ title: 'Not found' }, 404)
      }
      if (url.pathname === '/api/metadata/records/product') {
        const where = url.searchParams.get('where')
        if (where) {
          const [{ value }] = JSON.parse(where) as [{ value: string }]
          const hit = catalog.codes?.[value]
          return answer({ items: hit ? [hit] : [], nextCursor: null })
        }
        const pages = catalog.search[url.searchParams.get('q') ?? ''] ?? [[]]
        const at = Number(url.searchParams.get('cursor') ?? 0)
        return answer({ items: pages[at] ?? [], nextCursor: at + 1 < pages.length ? String(at + 1) : null })
      }
      return answer({ title: `no stub for ${url.pathname}` }, 500)
    }),
  )
  const stockRequests = () => requests.filter((url) => url.pathname === '/api/inventory/stock')
  return { requests, stockRequests }
}

const ui = (visit = 0) => (
  <IntlProvider locale="en" messages={en}>
    <WindowContext.Provider value={{ key: 'stockLookup:::', shown: true, visit }}>
      <StockLookup />
    </WindowContext.Provider>
  </IntlProvider>
)

const box = () => screen.getByRole<HTMLInputElement>('searchbox')
const typeIn = (text: string) => fireEvent.change(box(), { target: { value: text } })
/** Types and presses Enter, which is also what a scanner does. */
const search = (text: string) => {
  typeIn(text)
  fireEvent.submit(screen.getByRole('search'))
}
const table = () => screen.findByRole('table')
const rows = () => within(screen.getByRole('table')).getAllByRole('row').slice(1)
const cells = () => rows().map((row) => [...row.querySelectorAll('th, td')].map((cell) => cell.textContent))
const groupNames = () => rows().flatMap((row) => row.querySelector('.name')?.textContent ?? [])

const milk = product('p-milk', 'Milk 1 L', 'XD-001')

afterEach(() => {
  cleanup()
  vi.useRealTimers()
  vi.unstubAllGlobals()
})

describe('stock screen: what it shows', () => {
  it('asks for nothing before something is typed', () => {
    const { requests } = stubApi({ search: {} })
    render(ui())

    expect(screen.getByText(en['stockLookup.prompt'])).toBeTruthy()
    expect(document.activeElement).toBe(box())
    expect(requests).toEqual([])
  })

  it('lists the warehouses of a product, most first, with its unit and total and without idle zeros', async () => {
    stubApi({
      search: { milk: [[milk]] },
      stock: [line('p-milk', 'w-shop', '12.5000'), line('p-milk', 'w-main', '136.0000')],
    })
    render(ui())

    search('milk')
    await table()

    expect(cells()).toEqual([
      ['▾Milk 1 L', 'XD-001', en['unit.C62'], '148.5'],
      ['Main', '136'],
      ['Shop', '12.5'],
    ])
    expect(screen.getByText('Found: 1 product')).toBeTruthy()
    expect(screen.getByText(en['stockLookup.onHand'])).toBeTruthy()
  })

  it('says there is none elsewhere when an active warehouse has none, and not for an inactive one', async () => {
    stubApi({
      search: { one: [[milk]], two: [[milk]] },
      stock: [line('p-milk', 'w-main', '3')],
    })
    const view = render(ui())
    search('one')
    await table()
    expect(screen.getByText(en['stockLookup.noOther'])).toBeTruthy()
    view.unmount()

    stubApi({ search: { two: [[milk]] }, stock: [line('p-milk', 'w-main', '3'), line('p-milk', 'w-shop', '1')] })
    render(ui())
    search('two')
    await table()
    expect(screen.queryByText(en['stockLookup.noOther'])).toBeNull()
  })

  it('shows a negative quantity with its minus, marked red, and last', async () => {
    stubApi({ search: { milk: [[milk]] }, stock: [line('p-milk', 'w-main', '-2'), line('p-milk', 'w-shop', '1')] })
    render(ui())

    search('milk')
    await table()

    expect(cells().map((row) => [row[0], row[row.length - 1]])).toEqual([
      ['▾Milk 1 L', '−1'],
      ['Shop', '1'],
      ['Main', '−2'],
    ])
    const red = [...screen.getByRole('table').querySelectorAll('td.negative')].map((cell) => cell.textContent)
    expect(red).toEqual(['−1', '−2'])
  })

  it('says "Service" and "Not in stock", with nothing to open', async () => {
    stubApi({
      search: { item: [[product('p-s', 'Delivery', 'S-1', { kind: 'service' }), product('p-n', 'Nothing left', 'N-1')]] },
    })
    render(ui())

    search('item')
    await table()

    expect(cells()).toEqual([
      ['Delivery', 'S-1', '', en['stockLookup.service']],
      ['Nothing left', 'N-1', en['unit.C62'], en['stockLookup.noStock']],
    ])
    expect(within(screen.getByRole('table')).queryAllByRole('button')).toEqual([])
  })

  it('lists an inactive or marked product only while it still has stock', async () => {
    const marked = { ...product('p-marked', 'Marked with stock'), markedForDeletion: true }
    const gone = { ...product('p-gone', 'Marked, sold out'), markedForDeletion: true }
    stubApi({
      search: {
        old: [[product('p-off', 'Inactive with stock', 'A', { isActive: false }), product('p-empty', 'Inactive, sold out', 'B', { isActive: false }), marked, gone]],
      },
      stock: [line('p-off', 'w-main', '1'), line('p-marked', 'w-main', '2')],
    })
    render(ui())

    search('old')
    await table()

    expect(groupNames()).toEqual(['Inactive with stock', 'Marked with stock'])
    expect(screen.getByText('Found: 2 products')).toBeTruthy()
  })

  it('never puts a cost, a value or a price on the screen, whatever an answer carries', async () => {
    stubApi({
      search: { milk: [[milk]] },
      stock: [line('p-milk', 'w-main', '4'), line('p-milk', 'w-shop', '1')],
      barcodes: { milk: 'p-milk' },
      codes: { milk },
    })
    render(ui())

    search('milk')
    await table()

    expect(rows()).toHaveLength(3)
    for (const figure of Object.values(LEAKS)) {
      expect(document.body.innerHTML).not.toContain(figure)
      expect(document.body.innerHTML).not.toContain(figure.replace('.', ','))
    }
  })
})

describe('stock screen: what opens', () => {
  const three = [product('p-1', 'One'), product('p-2', 'Two'), product('p-3', 'Three')]
  const four = [...three, product('p-4', 'Four')]
  const stock = four.map((item) => line(item.id, 'w-main', '5'))
  const openNames = () =>
    within(screen.getByRole('table'))
      .getAllByRole('button', { expanded: true })
      .map((button) => button.querySelector('.name')?.textContent)

  it('opens up to three products by themselves', async () => {
    stubApi({ search: { pro: [three] }, stock })
    render(ui())

    search('pro')
    await table()

    expect(openNames()).toEqual(['One', 'Two', 'Three'])
  })

  it('leaves more than three closed, and a tap on the row opens and closes one', async () => {
    stubApi({ search: { pro: [four] }, stock })
    render(ui())

    search('pro')
    await table()
    expect(rows()).toHaveLength(4)

    fireEvent.click(screen.getByRole('button', { name: /Two/ }))
    expect(openNames()).toEqual(['Two'])
    expect(rows()).toHaveLength(4 + 2)

    fireEvent.click(screen.getByRole('button', { name: /Two/ }))
    expect(rows()).toHaveLength(4)
  })

  it('puts the product of an exact barcode first and opens it, fetching it when the name search has not got it', async () => {
    const scanned = product('p-scan', 'Scanned', 'XD-099')
    const { requests } = stubApi({
      search: { '4006381333931': [four] },
      stock: [...stock, line('p-scan', 'w-shop', '7')],
      barcodes: { '4006381333931': 'p-scan' },
      byId: [scanned],
    })
    render(ui())

    search('4006381333931')
    await table()

    expect(groupNames()).toEqual(['Scanned', 'One', 'Two', 'Three', 'Four'])
    expect(openNames()).toEqual(['Scanned'])
    expect(requests.filter((url) => url.pathname === '/api/metadata/records/product/p-scan')).toHaveLength(1)
  })

  it('puts the product of an exact code first and opens it, listed once', async () => {
    stubApi({ search: { 'C-p-3': [four] }, stock, codes: { 'C-p-3': three[2] } })
    render(ui())

    search('C-p-3')
    await table()

    expect(groupNames()).toEqual(['Three', 'One', 'Two', 'Four'])
    expect(openNames()).toEqual(['Three'])
  })
})

describe('stock screen: when it reads', () => {
  it('searches by itself from two characters, after a pause; Enter searches one at once', async () => {
    vi.useFakeTimers()
    const { requests } = stubApi({ search: { mi: [[milk]], m: [[milk]] } })
    const searched = () => requests.filter((url) => url.searchParams.has('q')).map((url) => url.searchParams.get('q'))
    render(ui())

    typeIn('m')
    await act(() => vi.advanceTimersByTimeAsync(1000))
    expect(searched()).toEqual([])

    typeIn('mi')
    await act(() => vi.advanceTimersByTimeAsync(299))
    expect(searched()).toEqual([])
    await act(() => vi.advanceTimersByTimeAsync(1))
    expect(searched()).toEqual(['mi'])

    search('m')
    await act(() => vi.advanceTimersByTimeAsync(0))
    expect(searched()).toEqual(['mi', 'm'])
  })

  it('reads the stock of a page in one request, and one more for each further page', async () => {
    const first = [product('p-1', 'One'), product('p-2', 'Two'), product('p-3', 'Three')]
    const second = [product('p-4', 'Four'), product('p-5', 'Five')]
    const { stockRequests, requests } = stubApi({ search: { pro: [first, second] } })
    render(ui())

    search('pro')
    await table()
    expect(stockRequests().map((url) => url.searchParams.getAll('productId'))).toEqual([['p-1', 'p-2', 'p-3']])
    expect(screen.getByText('First 3 products shown')).toBeTruthy()

    fireEvent.click(screen.getByRole('button', { name: en['sales.list.more'] }))
    await screen.findByText('Found: 5 products')

    expect(stockRequests().map((url) => url.searchParams.getAll('productId'))).toEqual([
      ['p-1', 'p-2', 'p-3'],
      ['p-4', 'p-5'],
    ])
    expect(requests.filter((url) => url.pathname === '/api/catalog/barcodes')).toHaveLength(1)
    expect(screen.queryByRole('button', { name: en['sales.list.more'] })).toBeNull()
  })

  it('reads on past a page that lists nothing', async () => {
    const soldOut = product('p-off', 'Gone', 'A', { isActive: false })
    stubApi({ search: { gone: [[soldOut], [milk]] } })
    render(ui())

    search('gone')
    await table()

    expect(groupNames()).toEqual(['Milk 1 L'])
  })

  it('never lets the answer of an older search replace a newer one', async () => {
    let release: (response: Response) => void = () => undefined
    stubApi({ search: { new: [[product('p-new', 'Newer')]] } }, (url) =>
      url.searchParams.get('q') === 'old' ? new Promise<Response>((resolve) => (release = resolve)) : undefined,
    )
    render(ui())

    search('old')
    search('new')
    await table()
    expect(groupNames()).toEqual(['Newer'])

    // The older search answers last, as if its request had not been stopped in time.
    await act(async () => {
      release(answer({ items: [product('p-old', 'Older')], nextCursor: null }))
      await new Promise((resolve) => setTimeout(resolve, 20))
    })

    expect(screen.getByText('Found: 1 product')).toBeTruthy()
    expect(groupNames()).toEqual(['Newer'])
  })

  it('reads the quantities again when its window is shown again, keeping what was opened', async () => {
    const stock = [line('p-milk', 'w-main', '4')]
    const { stockRequests } = stubApi({ search: { milk: [[milk]] }, stock })
    const view = render(ui())
    search('milk')
    await table()
    fireEvent.click(screen.getByRole('button', { name: /Milk/ }))
    expect(rows()).toHaveLength(1)

    stock[0] = line('p-milk', 'w-main', '3')
    view.rerender(ui(1))

    await waitFor(() => expect(cells()[0][3]).toBe('3'))
    expect(rows()).toHaveLength(1)
    // Milk's own reads: an older search of the test before can still be reading when this one starts.
    expect(stockRequests().filter((url) => url.searchParams.get('productId') === 'p-milk')).toHaveLength(2)
  })

  it('says the stock could not be loaded, and tries again', async () => {
    let fail = true
    stubApi({ search: { milk: [[milk]] } }, (url) =>
      fail && url.pathname === '/api/inventory/stock' ? Promise.resolve(answer({ title: 'Broken' }, 500)) : undefined,
    )
    render(ui())

    search('milk')
    expect((await screen.findByRole('alert')).textContent).toContain(en['stockLookup.failed'])
    expect(screen.queryByRole('table')).toBeNull()

    fail = false
    fireEvent.click(screen.getByRole('button', { name: en['journal.retry'] }))
    await table()
    expect(screen.queryByRole('alert')).toBeNull()
  })

  it('says when nothing matches, and clears the search', async () => {
    stubApi({ search: {} })
    render(ui())

    search('zzz')
    expect(await screen.findByText(en['stockLookup.none'].replace('{q}', 'zzz'))).toBeTruthy()

    fireEvent.click(screen.getAllByRole('button', { name: en['stockLookup.clear'] })[1])
    expect(box().value).toBe('')
    expect(screen.getByText(en['stockLookup.prompt'])).toBeTruthy()
  })
})

describe('stock screen: series and states (ERPCO-679)', () => {
  const fresh = { state: 'New', canBeSold: true }
  const damaged = { state: 'Damaged', stateId: 'st-1', canBeSold: false }
  const series = (number: number) => ({ characteristicId: `c-${number}`, characteristic: `L-${number}` })
  const rowText = () => cells().map((row) => row.map((cell) => cell!.replace(/[▸▾]/g, '').trim()))

  it('shows the states under a warehouse and its series beneath it', async () => {
    stubApi({
      search: { milk: [[milk]] },
      stock: [
        {
          ...line('p-milk', 'w-main', '30'),
          sellableQuantity: '28',
          parts: [
            { ...fresh, quantity: '10' },
            { ...fresh, ...series(1), quantity: '18' },
            { ...damaged, ...series(1), quantity: '2' },
          ],
        },
      ],
    })
    render(ui())
    search('milk')
    await table()

    expect(rowText().slice(1)).toEqual([
      ['MainNew 28 Damaged 2', '30'],
      [en['series.none'], '10'],
      ['L-1New 18 Damaged 2', '20'],
      [en['stockLookup.noOther']],
    ])
    expect(screen.queryByText(en['stock.nothingToSell'])).toBeNull()
  })

  it('keeps series past the fifth behind a button', async () => {
    const parts = [1, 2, 3, 4, 5, 6, 7].map((number) => ({ ...fresh, ...series(number), quantity: '1' }))
    stubApi({ search: { milk: [[milk]] }, stock: [{ ...line('p-milk', 'w-main', '7'), sellableQuantity: '7', parts }] })
    render(ui())
    search('milk')
    await table()

    expect(screen.queryByText('L-6')).toBeNull()
    fireEvent.click(screen.getByRole('button', { name: '2 more series' }))

    expect(screen.getByText('L-6')).toBeTruthy()
    expect(screen.getByText('L-7')).toBeTruthy()
    expect(screen.queryByRole('button', { name: /more series/ })).toBeNull()
  })

  it('says there is nothing to sell only when no warehouse may sell any of it', async () => {
    const bad = (warehouseId: string) => ({
      ...line('p-milk', warehouseId, '2'),
      sellableQuantity: '0',
      parts: [{ ...damaged, quantity: '2' }],
    })
    stubApi({ search: { one: [[milk]], two: [[milk]] }, stock: [bad('w-main')] })
    const view = render(ui())
    search('one')
    await table()
    // A space before the mark, so that the name wraps on its own.
    expect(screen.getByText(en['stock.nothingToSell']).parentElement!.textContent).toContain(` ${en['stock.nothingToSell']}`)
    view.unmount()

    // The shop's row has no split: all of it may be sold.
    stubApi({ search: { two: [[milk]] }, stock: [bad('w-main'), line('p-milk', 'w-shop', '1')] })
    render(ui())
    search('two')
    await table()
    expect(screen.queryByText(en['stock.nothingToSell'])).toBeNull()
  })
})
