/* What the series tests share: one warehouse's worth of a product kept by series, and pickers that choose in one step. */
import { vi } from 'vitest'
import type { TotalQuantity } from './api'

export const VOILE = 'p-voile'

export const json = (status: number, body: unknown) =>
  new Response(JSON.stringify(body), { status, headers: { 'Content-Type': 'application/json' } })

export const SERIES = [
  { id: 's-2301', value: 'L-2301', isActive: false, version: 1 },
  { id: 's-2409', value: 'L-2409', isActive: true, version: 1 },
  { id: 's-2410', value: 'L-2410', isActive: true, version: 1 },
]

const held = (characteristicId: string, quantity: string, warehouseId = 'w-1') => ({
  productId: VOILE,
  warehouseId,
  characteristicId,
  characteristic: SERIES.find((one) => one.id === characteristicId)!.value,
  isActive: SERIES.find((one) => one.id === characteristicId)!.isActive,
  quantity,
})

export type Sent = { method: string; path: string; body: Record<string, unknown> }

type Options = {
  /** What `VOILE` holds by series and in total. */
  stock?: ReturnType<typeof held>[]
  total?: TotalQuantity[]
  states?: { isNew: boolean }[]
  /** The company does not keep series. */
  off?: boolean
  /** The answer to any other request that changes something. */
  post?: (call: Sent) => Response
}

export const STOCK = [held('s-2409', '6.0000'), held('s-2301', '4.0000'), held('s-2410', '5.0000', 'w-2')]

export { held }

/** Serves the series reads of `VOILE`; every other product is not kept by series. Keeps what is sent. */
export function fakeSeries(options: Options = {}) {
  const sent: Sent[] = []
  const tracked: string[] = []
  vi.stubGlobal(
    'fetch',
    vi.fn(async (input: RequestInfo | URL, init?: RequestInit) => {
      const url = new URL(String(input), window.location.origin)
      const path = url.pathname
      const method = init?.method ?? 'GET'
      // A read that is sent as a POST.
      if (path === '/api/inventory/counts/unposted-documents') return json(200, { total: 0, documents: [] })
      if (method !== 'GET') {
        const call = { method, path, body: JSON.parse(String(init?.body ?? '{}')) as Record<string, unknown> }
        sent.push(call)
        return options.post?.(call) ?? json(201, { documentId: 'd-1', movements: [] })
      }
      const tracking = /^\/api\/catalog\/products\/([^/]+)\/characteristic-tracking$/.exec(path)
      if (tracking) {
        tracked.push(tracking[1])
        return json(200, { isTracked: tracking[1] === VOILE, isSwitchedOn: !options.off })
      }
      if (path === `/api/catalog/products/${VOILE}/characteristics`) return json(200, SERIES)
      // Every warehouse, as for a member who is not limited to some.
      if (path === '/api/inventory/stock/characteristics') return json(200, options.stock ?? STOCK)
      // Unless a test says otherwise, all the stock is in series.
      const inSeries = (options.stock ?? STOCK).map(({ productId, warehouseId, quantity }) => ({ productId, warehouseId, quantity }))
      const total = options.total ?? inSeries
      if (path === '/api/inventory/stock') return json(200, total)
      // What lies in one warehouse, for a count: the same stock with the product's name.
      if (path === '/api/inventory/stock/goods') {
        const here = total.filter((row) => row.warehouseId === url.searchParams.get('warehouseId'))
        return json(200, here.map((row) => ({ ...row, code: 'VL', name: 'Voile', unit: 'MTR' })))
      }
      // The names of a saved document's goods.
      if (path === '/api/metadata/records/product') {
        return json(200, { items: [{ id: VOILE, version: 1, data: { code: 'VL', name: 'Voile', unit: 'MTR' } }], nextCursor: null })
      }
      if (path === '/api/inventory/states') return json(200, options.states ?? [{ isNew: true }])
      if (path === '/api/identity/company/calendar') return json(200, { today: '2026-12-22' })
      if (path === '/api/identity/company') return json(200, { baseCurrency: 'AZN' })
      // The posted document, read for its paper: no test here prints.
      if (path === '/api/inventory/documents/d-1') return json(404, { title: 'Not stubbed' })
      return json(200, [])
    }),
  )
  return { sent, tracked, asked: (productId: string) => tracked.includes(productId) }
}

/** The product picker as a select: choosing is one change. */
export const referenceSelectMock = {
  ReferenceSelect: ({
    ariaLabel,
    value,
    disabled,
    onChange,
  }: {
    ariaLabel: string
    value: string
    disabled?: boolean
    onChange: (id: string, label: string, row?: { unitCode: string; code: string }) => void
  }) => (
    <select
      aria-label={ariaLabel}
      value={value}
      disabled={disabled}
      onChange={(event) => onChange(event.target.value, event.target.selectedOptions[0].text, { unitCode: 'MTR', code: 'VL' })}
    >
      <option value="">-</option>
      <option value={VOILE}>Voile VL-280</option>
      <option value="p-plain">Qarmaq</option>
      <option value="p-1">Süd 1 L</option>
    </select>
  ),
}

export const warehouseSelectMock = {
  WarehouseSelect: ({
    ariaLabel,
    value,
    disabled,
    onChange,
  }: {
    ariaLabel: string
    value: string
    disabled?: boolean
    onChange: (id: string, label: string) => void
  }) => (
    <select aria-label={ariaLabel} value={value} disabled={disabled} onChange={(event) => onChange(event.target.value, '')}>
      <option value="">-</option>
      <option value="w-1">Əsas anbar</option>
      <option value="w-2">Mağaza</option>
    </select>
  ),
}
