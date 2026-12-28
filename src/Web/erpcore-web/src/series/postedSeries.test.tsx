import { cleanup, fireEvent, render, screen, within, waitFor } from '@testing-library/react'
import { IntlProvider } from 'react-intl'
import { afterEach, describe, expect, it, vi } from 'vitest'
import type { StockDocument } from '../inventory/api'
import { StockDocumentView } from '../inventory/StockDocumentView'
import az from '../locales/az.json'
import { json, SERIES, VOILE } from './testing'

/* A posted stock document names the series of each line that has one (plan 58 part B). */

vi.setConfig({ testTimeout: 15_000 })

const OWN = vi.hoisted(() => ['catalog.read', 'inventory.read', 'inventory.transfer.receive'])
const member = vi.hoisted(() => ({ permissions: OWN, restrictLocations: false, warehouseIds: undefined as string[] | undefined }))

vi.mock('../auth/AuthProvider', () => ({
  useAuth: () => ({
    user: {
      userId: 'u-1',
      email: 'a@example.com',
      tenantId: 't-a',
      ...member,
    },
  }),
}))
vi.mock('../metadata/useRecordNames', () => ({
  useRecordSummaries: () => ({ 'p-voile': { name: 'Voile VL-280', code: null, unit: null } }),
}))
vi.mock('../components/usePhone', () => ({ usePhone: () => false }))

const line = (lineNo: number, characteristicId?: string) => ({
  lineNo,
  productId: VOILE,
  quantity: '2',
  unitCost: null,
  totalCost: null,
  ...(characteristicId ? { characteristicId } : {}),
})

const document = (over: Partial<StockDocument>): StockDocument => ({
  id: 'd-1',
  kind: 'receipt',
  status: 'posted',
  number: 'GR-1',
  documentDate: '2026-12-24',
  warehouseId: 'w-1',
  targetWarehouseId: null,
  lines: [line(1, 's-2409'), line(2, 's-2410')],
  ...over,
})

function show(shown: StockDocument, kind: 'receipt' | 'transfer' = 'receipt') {
  const asked: string[] = []
  vi.stubGlobal(
    'fetch',
    vi.fn(async (input: RequestInfo | URL) => {
      const path = new URL(String(input), window.location.origin).pathname
      if (path === '/api/inventory/documents/d-1') return json(200, shown)
      if (path === `/api/catalog/products/${VOILE}/characteristics`) {
        asked.push(path)
        return json(200, SERIES)
      }
      return json(200, [])
    }),
  )
  render(
    <IntlProvider locale="az" messages={az} defaultLocale="en">
      <StockDocumentView kind={kind} id="d-1" onClose={() => {}} />
    </IntlProvider>,
  )
  return { asked }
}

const named = (series: string) => az['series.value'].replace('{series}', series)
const rows = () => within(screen.getAllByRole('rowgroup')[1]).getAllByRole('row')

afterEach(() => {
  cleanup()
  vi.unstubAllGlobals()
  member.permissions = OWN
  member.restrictLocations = false
  member.warehouseIds = undefined
})

describe('the series on a posted stock document', () => {
  it('stands under the product on each line', async () => {
    show(document({}))

    await screen.findByText(named('L-2409'))
    expect(rows().map((row) => within(row).getByText(/Seriya:/).textContent)).toEqual([named('L-2409'), named('L-2410')])
  })

  it('asks for no series where no line has one', async () => {
    const { asked } = show(document({ lines: [line(1)] }))

    await screen.findByText('Voile VL-280')
    expect(screen.queryByText(/Seriya:/)).toBeNull()
    expect(asked).toEqual([])
  })

  it('is on the sent lines of a transfer and in its history', async () => {
    member.restrictLocations = true
    member.warehouseIds = ['w-1']
    show(
      document({
        kind: 'transfer',
        number: 'TR-1',
        targetWarehouseId: 'w-2',
        transitState: 'open',
        lines: [
          { ...line(1, 's-2409'), open: '1', goingBack: '0' },
          { ...line(2, 's-2410'), open: '2', goingBack: '0' },
        ],
        receipts: [
          {
            id: 'r-1',
            kind: 'received',
            date: '2026-12-25',
            recordedAt: '2026-12-25T08:00:00Z',
            employeeName: 'Aysel',
            lines: [{ lineNo: 1, productId: VOILE, outcome: 'short', quantity: '1', reason: 'short' }],
          },
        ],
      } as Partial<StockDocument>),
      'transfer',
    )

    await screen.findAllByText(named('L-2409'))
    expect(rows().map((row) => within(row).getByText(/Seriya:/).textContent)).toEqual([named('L-2409'), named('L-2410')])
    expect(
      screen.getByText((_, node) => node?.tagName === 'P' && (node.textContent ?? '').startsWith('Voile VL-280, seriya L-2409: 1')),
    ).toBeTruthy()
  })

  it('tells two lines of one product apart where a transfer is received', async () => {
    member.restrictLocations = true
    member.warehouseIds = ['w-2']
    show(
      document({
        kind: 'transfer',
        number: 'TR-1',
        targetWarehouseId: 'w-2',
        transitState: 'open',
        lines: [
          { ...line(1, 's-2409'), open: '2', goingBack: '0' },
          { ...line(2, 's-2410'), open: '2', goingBack: '0' },
        ],
        receipts: [],
      }),
      'transfer',
    )

    expect(await screen.findByLabelText(`${az['transit.arrived']}: Voile VL-280, seriya L-2409`)).toBeTruthy()
    expect(screen.getByLabelText(`${az['transit.arrived']}: Voile VL-280, seriya L-2410`)).toBeTruthy()
    expect(screen.getByText(named('L-2410'))).toBeTruthy()
  })

  it('tells the lines apart on the sending side: confirming, taking back, writing off and on paper', async () => {
    member.permissions = [...OWN, 'inventory.write', 'inventory.transfer.writeoff']
    member.restrictLocations = true
    member.warehouseIds = ['w-1']
    vi.stubGlobal('print', vi.fn())
    show(
      document({
        kind: 'transfer',
        number: 'TR-1',
        targetWarehouseId: 'w-2',
        transitState: 'open',
        lines: [
          { ...line(1, 's-2409'), open: '2', goingBack: '1' },
          { ...line(2, 's-2410'), open: '2', goingBack: '1' },
        ],
        receipts: [],
      }),
      'transfer',
    )
    const field = (label: string, series: string) => `${label}: Voile VL-280, seriya ${series}`
    const press = (name: string) => fireEvent.click(screen.getByRole('button', { name: new RegExp(`^${name}(Esc|Enter|Ctrl\\+Enter)?$`) }))
    await screen.findByText(named('L-2409'))

    press(az['reports.print'])
    const sheet = await waitFor(() => {
      const found = window.document.querySelector<HTMLElement>('.transfer-print')
      expect(found).not.toBeNull()
      return found!
    })
    expect(within(sheet).getByText(named('L-2409'))).toBeTruthy()
    expect(within(sheet).getByText(named('L-2410'))).toBeTruthy()
    fireEvent(window, new Event('afterprint')) // jsdom prints nothing, so it never says it is done

    press(az['transit.return'])
    const taking = screen.getByRole('alertdialog')
    expect(within(taking).getByLabelText(field(az['transit.return.quantity'], 'L-2409'))).toBeTruthy()
    expect(within(taking).getByText(named('L-2410'))).toBeTruthy()
    fireEvent.click(within(taking).getByRole('button', { name: az['journal.confirm.no'] }))

    press(az['transit.writeOff'])
    const writing = screen.getByRole('alertdialog')
    expect(within(writing).getByLabelText(field(az['transit.column.writtenOff'], 'L-2410'))).toBeTruthy()
    expect(within(writing).getByLabelText(`${field(az['transit.column.writtenOff'], 'L-2410')}, ${az['transit.mark.back']}`)).toBeTruthy()
    fireEvent.click(within(writing).getByRole('button', { name: az['journal.confirm.no'] }))

    press(az['transit.confirmReturn'])
    expect(screen.getByLabelText(field(az['transit.arrived'], 'L-2409'))).toBeTruthy()
    expect(screen.getByLabelText(field(az['transit.arrived'], 'L-2410'))).toBeTruthy()
    expect(screen.getByText(named('L-2410'))).toBeTruthy()
  })
})
