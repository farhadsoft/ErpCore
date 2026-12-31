import { cleanup, fireEvent, render, renderHook, screen, waitFor, within } from '@testing-library/react'
import { IntlProvider } from 'react-intl'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { CountForm } from '../inventory/CountForm'
import az from '../locales/az.json'
import { resetUnsavedChanges } from '../unsaved'
import { fakeSeries, held, json, VOILE, type Sent } from './testing'
import { useSeries } from './useSeries'

vi.setConfig({ testTimeout: 15_000 })

/** What limits the member to some warehouses; nothing by default. */
const limit = vi.hoisted(() => ({ value: {} as Record<string, unknown> }))
vi.mock('../auth/AuthProvider', () => ({
  useAuth: () => ({
    user: { userId: 'u-1', email: 'a@example.com', tenantId: 't-a', permissions: ['catalog.read', 'inventory.read'], ...limit.value },
  }),
}))

vi.mock('../documents/ReferenceSelect', async () => (await import('./testing')).referenceSelectMock)
vi.mock('../documents/WarehouseSelect', async () => (await import('./testing')).warehouseSelectMock)
// The product of a stored line is read by id; its name and unit come from here.
vi.mock('../metadata/references', async (original) => ({
  ...(await original<object>()),
  loadRecords: async (_tenant: string, _entity: string, ids: string[]) =>
    Object.fromEntries(ids.map((id) => [id, { name: 'Voile VL-280', code: 'VL', unit: null }])),
}))

type Line = { productId: string; characteristicId?: string; characteristic?: string; countedQuantity: string }

const count = (lines: object[], more: object = {}) => ({
  id: 'c-1',
  warehouseId: 'w-1',
  status: 'draft',
  version: 1,
  lines,
  ...more,
})

const stored = (characteristicId: string | null, countedQuantity: string, booked: object = {}) => ({
  productId: VOILE,
  characteristicId,
  countedQuantity,
  expectedQuantity: null,
  difference: null,
  ...booked,
})

/** Keeps a saved count as the server does: a new name becomes a series, and a line comes back with its id only. */
function saves(more: Parameters<typeof fakeSeries>[0] = {}) {
  return fakeSeries({
    ...more,
    post: (call: Sent) => {
      const lines = (call.path === '/api/inventory/counts' ? call.body.lines : call.body) as Line[]
      return json(
        201,
        count(lines.map((line) => ({ ...stored(line.characteristicId ?? null, line.countedQuantity), productId: line.productId }))),
      )
    },
  })
}

function show(id: string | null = null) {
  render(
    <IntlProvider locale="az" messages={az} defaultLocale="en">
      <main>
        <CountForm id={id} onClose={() => {}} />
      </main>
    </IntlProvider>,
  )
}

/** Serves one stored count on top of the series reads. */
function withCount(body: object) {
  const series = globalThis.fetch
  vi.stubGlobal(
    'fetch',
    vi.fn(async (input: RequestInfo | URL, init?: RequestInit) =>
      String(input) === '/api/inventory/counts/c-1' && (init?.method ?? 'GET') === 'GET' ? json(200, body) : series(input, init),
    ),
  )
}

const type = (label: string, value: string) => fireEvent.change(screen.getByLabelText(label), { target: { value } })
const seriesName = (line: number) => `${az['series.label']} (sətir ${line})`
const series = (line = 1) => screen.findByRole<HTMLInputElement>('combobox', { name: seriesName(line) })
const counted = (line: number, quantity: string) => type(`${az['count.counted']} (sətir ${line})`, quantity)
const toolbar = () => within(screen.getByRole('toolbar'))
const save = () => fireEvent.click(toolbar().getByRole('button', { name: new RegExp(`^${az['form.action.save']}`) }))
const addLine = () => fireEvent.click(screen.getByRole('button', { name: az['form.line.add'] }))
const options = () => within(screen.getByRole('listbox')).getAllByRole('option')

function fill(line: number, quantity: string) {
  type(`Məhsul (sətir ${line})`, VOILE)
  counted(line, quantity)
}

async function choose(line: number, text: string) {
  fireEvent.focus(await series(line))
  fireEvent.click(options().find((option) => option.textContent!.startsWith(text))!)
}

/** Saves and waits for the answer; returns the lines that were sent. */
async function savedLines(api: ReturnType<typeof fakeSeries>) {
  const before = api.sent.length
  save()
  await waitFor(() => expect(api.sent.length).toBeGreaterThan(before))
  await screen.findByText(az['form.saved'])
  const call = api.sent[api.sent.length - 1]
  return call.method === 'POST' ? call.body.lines : call.body
}

const total = (quantity: string) => [{ productId: VOILE, warehouseId: 'w-1', quantity }]

afterEach(() => {
  cleanup()
  vi.unstubAllGlobals()
})
beforeEach(() => {
  resetUnsavedChanges()
  limit.value = {}
})

describe('the series of a count line (plan 58 part B)', () => {
  it('offers the active series and those still held, and sends the chosen one or a new name', async () => {
    const api = saves()
    show()
    type(az['form.field.warehouse'], 'w-1')
    fill(1, '4')

    fireEvent.focus(await series())
    // L-2301 is switched off but holds 4; nothing is without a series, so that is not offered. A count is blind: no
    // quantity is said beside a series (ERPCO-805).
    expect(options().map((option) => option.textContent)).toEqual([
      'L-2301',
      'L-2409',
      'L-2410',
    ])
    fireEvent.click(options()[1])
    addLine()
    fill(2, '16')
    fireEvent.change(await series(2), { target: { value: ' L-2411 ' } })

    expect(await savedLines(api)).toEqual([
      { productId: VOILE, characteristicId: 's-2409', countedQuantity: '4' },
      { productId: VOILE, characteristic: 'L-2411', countedQuantity: '16' },
    ])
  })

  it('keeps the series on screen after a save and sends its id next time', async () => {
    const api = saves()
    show()
    type(az['form.field.warehouse'], 'w-1')
    fill(1, '4')
    await choose(1, 'L-2409')
    await savedLines(api)

    expect((await series()).value).toBe('L-2409')
    expect(screen.queryByText(az['form.unsaved'])).toBeNull()

    counted(1, '5')
    expect(await savedLines(api)).toEqual([{ productId: VOILE, characteristicId: 's-2409', countedQuantity: '5' }])
  })

  it('offers "No series" while stock is not split, and sends a line without one', async () => {
    // 20 in the warehouse, 10 of them in series; the 5 of the shop do not count here.
    const api = saves({ total: [...total('20'), { productId: VOILE, warehouseId: 'w-2', quantity: '7' }] })
    show()
    type(az['form.field.warehouse'], 'w-1')
    fill(1, '3')

    await choose(1, az['series.none'])

    expect((await series()).value).toBe(az['series.none'])
    expect(await savedLines(api)).toEqual([{ productId: VOILE, countedQuantity: '3' }])
    expect((await series()).value).toBe(az['series.none'])
  })

  it('refuses to count stock without a series upwards', async () => {
    const api = saves({ total: total('20') })
    show()
    type(az['form.field.warehouse'], 'w-1')
    fill(1, '12')
    await choose(1, az['series.none'])

    save()

    expect((await series()).getAttribute('aria-invalid')).toBe('true')
    expect(screen.getAllByText(new RegExp(az['series.countDownOnly'].slice(0, -1)))).toHaveLength(2)
    expect(api.sent).toEqual([])
  })

  it('names the product of a line with no series, and a click goes to its box (decision 174)', async () => {
    const api = saves({ total: total('10') })
    show()
    type(az['form.field.warehouse'], 'w-1')
    fill(1, '3')
    const box = await series()

    save()

    fireEvent.click(within(screen.getByRole('alert')).getByRole('button', { name: 'Sətir 1, Voile VL-280, VL: seriyanı seçin.' }))
    expect(document.activeElement).toBe(box)
    expect(api.sent).toEqual([])
  })

  it('asks for the series when nothing is without one', async () => {
    const api = saves({ total: total('10') })
    show()
    type(az['form.field.warehouse'], 'w-1')
    fill(1, '3')
    await series()

    save()

    expect(screen.getByRole('alert').textContent).toContain('Sətir 1, Voile VL-280, VL: seriyanı seçin.')
    expect((await series()).getAttribute('aria-invalid')).toBe('true')
    expect(api.sent).toEqual([])
  })

  it('takes the New goods with no series from the split where the company keeps goods in states', async () => {
    // 20 in all, of which only 2 are New and of no series: counting 3 of those is counting upwards.
    const split = [
      {
        productId: VOILE,
        warehouseId: 'w-1',
        quantity: '20',
        parts: [
          { state: 'New', canBeSold: true, quantity: '2' },
          { state: 'Damaged', stateId: 'st-1', canBeSold: false, quantity: '8' },
          { characteristicId: 's-2409', characteristic: 'L-2409', state: 'New', canBeSold: true, quantity: '10' },
        ],
      },
    ]
    const api = saves({ total: split, states: [{ isNew: true }, { isNew: false }] })
    show()
    type(az['form.field.warehouse'], 'w-1')
    fill(1, '3')
    await choose(1, az['series.none'])

    save()

    expect(screen.getAllByText(new RegExp(az['series.countDownOnly'].slice(0, -1)))).toHaveLength(2)
    expect(api.sent).toEqual([])
    counted(1, '1')
    expect(await savedLines(api)).toEqual([{ productId: VOILE, countedQuantity: '1' }])
  })

  it('tells nothing of a warehouse that is not the limited member’s, whose split the server does not send', async () => {
    limit.value = { restrictLocations: true, warehouseIds: ['w-2'] }
    const api = saves({ total: total('2'), states: [{ isNew: true }, { isNew: false }] })
    show()
    type(az['form.field.warehouse'], 'w-1')
    fill(1, '3')
    await choose(1, az['series.none'])

    expect(await savedLines(api)).toEqual([{ productId: VOILE, countedQuantity: '3' }])
  })

  it('refuses the same series twice', async () => {
    const api = saves()
    show()
    type(az['form.field.warehouse'], 'w-1')
    fill(1, '4')
    await choose(1, 'L-2409')
    addLine()
    fill(2, '2')
    fireEvent.change(await series(2), { target: { value: 'l-2409' } })

    save()

    const note = az['series.taken'].replace('{line}', '1')
    const field = await series(2)
    expect(field.getAttribute('aria-invalid')).toBe('true')
    expect(document.getElementById(field.getAttribute('aria-describedby')!)!.textContent).toBe(note)
    expect((await series(1)).getAttribute('aria-invalid')).toBeNull()
    expect(api.sent).toEqual([])
  })

  it('asks about one product only in a company that keeps no series', async () => {
    const api = saves({ off: true })
    const { result } = renderHook(() => useSeries([VOILE, 'p-plain', 'p-1'], { unnamed: true }))

    // The book is filled once every product is answered for, so a further request would have been made by now.
    await waitFor(() => expect(result.current.book.size).toBe(3))

    expect(api.tracked).toHaveLength(1)
  })

  it('words the refusal of a switched-off name the server knows of', async () => {
    fakeSeries({ post: () => json(409, { code: 'catalog.characteristic_inactive', title: 'deactivated' }) })
    show()
    type(az['form.field.warehouse'], 'w-1')
    fill(1, '4')
    fireEvent.change(await series(), { target: { value: 'L-2500' } })

    save()

    expect(await screen.findByText(new RegExp(az['refusal.catalog.characteristic_inactive'].slice(0, -1)))).toBeTruthy()
  })

  it('names the series of a reopened draft', async () => {
    const api = saves()
    withCount(count([stored('s-2409', '4')]))
    show('c-1')

    expect(await screen.findByText(/Seriya: L-2409/)).toBeTruthy()
    counted(1, '5')

    expect(await savedLines(api)).toEqual([{ productId: VOILE, characteristicId: 's-2409', countedQuantity: '5' }])
  })

  it('keeps the box of a line told of its series while a name is typed into it (ERPCO-805)', async () => {
    // Nothing is without a series any more, so the stored line has to be told one.
    const api = saves({ total: total('10') })
    withCount(count([stored(null, '3')]))
    show('c-1')
    await screen.findByText(new RegExp(az['series.none']))

    save()
    fireEvent.change(await series(), { target: { value: 'L' } })
    fireEvent.change(await series(), { target: { value: 'L-2500' } })

    expect((await series()).value).toBe('L-2500')
    expect(await savedLines(api)).toEqual([{ productId: VOILE, characteristic: 'L-2500', countedQuantity: '3' }])
  })

  /** A new count of w-1 filled from the warehouse. */
  function filled() {
    show()
    type(az['form.field.warehouse'], 'w-1')
    fireEvent.click(screen.getByRole('button', { name: az['count.fill'] }))
  }

  it('asks the series of a filled line counted above what has none (ERPCO-805)', async () => {
    // 4 lie in the warehouse, none of them in a series yet.
    const api = saves({ stock: [held('s-2410', '5.0000', 'w-2')], total: total('4') })
    filled()
    await screen.findByText('Voile')
    counted(1, '7')
    await screen.findByText(new RegExp(az['series.none']))

    save()

    expect((await series()).getAttribute('aria-invalid')).toBe('true')
    expect(screen.getAllByText(new RegExp(az['series.countDownOnly'].slice(0, -1)))).toHaveLength(2)
    expect(api.sent).toEqual([])

    await choose(1, 'L-2409')
    expect(await savedLines(api)).toEqual([{ productId: VOILE, characteristicId: 's-2409', countedQuantity: '7' }])
  })

  it('fills a product split between a series and none, and expects of each only its own (ERPCO-805)', async () => {
    const parts = [
      { state: 'New', canBeSold: true, quantity: '4' },
      { characteristicId: 's-2409', characteristic: 'L-2409', state: 'New', canBeSold: true, quantity: '6' },
    ]
    const api = saves({ stock: [held('s-2409', '6')], total: [{ productId: VOILE, warehouseId: 'w-1', quantity: '10', parts }] })
    filled()
    await screen.findAllByText('Voile')
    counted(1, '3')
    counted(2, '6')

    fireEvent.click(toolbar().getByRole('button', { name: az['journal.action.post'] }))
    const question = within(screen.getByRole('alertdialog'))
    const table = await question.findByRole('table')
    const figures = [...table.querySelectorAll('tbody td')].slice(1).map((cell) => cell.textContent?.replace(/\s/g, ' '))
    expect(figures).toEqual(['4', '3', expect.stringMatching(/^−1 /)])
    fireEvent.click(question.getByRole('button', { name: 'Voile' }))

    counted(1, '7')
    save()
    await choose(1, 'L-2410')

    // The line says the series chosen for it, no longer "No series".
    expect((await series()).value).toBe('L-2410')
    expect(await savedLines(api)).toEqual([
      { productId: VOILE, characteristicId: 's-2410', countedQuantity: '7' },
      { productId: VOILE, characteristicId: 's-2409', countedQuantity: '6' },
    ])
  })

  it('says the series of each posted line, with its own expected quantity', async () => {
    saves()
    withCount(
      count(
        [
          stored('s-2409', '4', { expectedQuantity: '6', difference: '-2' }),
          stored('s-2410', '16', { expectedQuantity: '14', difference: '2' }),
        ],
        { status: 'posted', number: 'IN/2026/0007', documentDate: '2026-12-25' },
      ),
    )
    show('c-1')

    await screen.findByText('Seriya: L-2409')
    const figures = (name: string) =>
      within(screen.getByText(name).closest('tr')!)
        .getAllByRole('cell')
        .slice(2)
        .map((cell) => cell.textContent)
    expect(figures('Seriya: L-2409')).toEqual(['6', '4', '−2'])
    expect(figures('Seriya: L-2410')).toEqual(['14', '16', '2'])
  })

  it('says the series of each line in the question before posting', async () => {
    saves({ total: total('20') })
    withCount(count([stored('s-2409', '4'), stored(null, '3')]))
    show('c-1')
    await screen.findByText(/Seriya: L-2409/)

    fireEvent.click(toolbar().getByRole('button', { name: az['journal.action.post'] }))

    const question = within(screen.getByRole('alertdialog'))
    expect(await question.findByText(/Seriya: L-2409/)).toBeTruthy()
    expect(question.getByText(new RegExp(az['series.none']))).toBeTruthy()
  })

  it('marks the lines whose stock moved and counts one of them again', async () => {
    const body = count([stored('s-2409', '4'), stored('s-2410', '16')])
    const api = fakeSeries({
      post: (call) =>
        call.path.endsWith('/post')
          ? json(409, { code: 'inventory.count_moved', title: 'moved', products: [{ productId: VOILE }] })
          : json(200, body),
    })
    withCount(body)
    show('c-1')
    await screen.findByText(/Seriya: L-2409/)

    fireEvent.click(toolbar().getByRole('button', { name: az['journal.action.post'] }))
    const yes = await within(screen.getByRole('alertdialog')).findByRole<HTMLButtonElement>('button', { name: az['journal.confirm.yes'] })
    await waitFor(() => expect(yes.disabled).toBe(false))
    fireEvent.click(yes)
    const again = await screen.findByRole('button', { name: `${az['count.recounted']} (sətir 2)` })
    // The form stays held until the refused post is over.
    await waitFor(() => expect(again.matches(':disabled')).toBe(false))
    fireEvent.click(again)
    await screen.findByText(az['form.saved'])

    expect(api.sent[api.sent.length - 1].body).toEqual([
      { productId: VOILE, characteristicId: 's-2409', countedQuantity: '4' },
      { productId: VOILE, characteristicId: 's-2410', countedQuantity: '16', recounted: true },
    ])
    expect(screen.queryByRole('button', { name: `${az['count.recounted']} (sətir 2)` })).toBeNull()
    expect(screen.getByRole('button', { name: `${az['count.recounted']} (sətir 1)` })).toBeTruthy()
  })
})
