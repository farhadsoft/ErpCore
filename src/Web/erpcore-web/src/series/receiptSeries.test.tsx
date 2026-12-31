import { cleanup, fireEvent, render, screen, within } from '@testing-library/react'
import { IntlProvider } from 'react-intl'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { StockPostingForm } from '../inventory/StockPostingForm'
import az from '../locales/az.json'
import { resetUnsavedChanges } from '../unsaved'
import { fakeSeries, json, VOILE } from './testing'

vi.setConfig({ testTimeout: 15_000 })

// Not `*`: the receipt would then also ask for a supplier and the user's employee name, which these tests are not about.
vi.mock('../auth/AuthProvider', () => ({
  useAuth: () => ({
    user: { userId: 'u-1', email: 'a@example.com', tenantId: 't-a', permissions: ['catalog.read', 'inventory.read'] },
  }),
}))

vi.mock('../documents/ReferenceSelect', async () => (await import('./testing')).referenceSelectMock)
vi.mock('../documents/WarehouseSelect', async () => (await import('./testing')).warehouseSelectMock)

function show() {
  render(
    <IntlProvider locale="az" messages={az} defaultLocale="en">
      <main>
        <StockPostingForm kind="receipt" onClose={() => {}} />
      </main>
    </IntlProvider>,
  )
}

const type = (label: string, value: string) => fireEvent.change(screen.getByLabelText(label), { target: { value } })
const series = (line = 1) => screen.findByRole('combobox', { name: `${az['series.label']} (sətir ${line})` })
const post = () => fireEvent.click(within(screen.getByRole('toolbar')).getByRole('button', { name: az['journal.action.post'] }))
const confirm = () =>
  fireEvent.click(within(screen.getByRole('alertdialog')).getByRole('button', { name: az['journal.confirm.yes'] }))

function fill(product: string) {
  type(az['form.field.warehouse'], 'w-1')
  type('Məhsul (sətir 1)', product)
  type(`${az['posting.quantity']} (sətir 1)`, '2')
  type(`${az['posting.unitCost']} (sətir 1)`, '3')
}

/** Posts and waits for the answer; returns the lines that were sent. */
async function posted(api: ReturnType<typeof fakeSeries>) {
  post()
  confirm()
  await screen.findByRole('status')
  return api.sent.find((call) => call.path === '/api/inventory/receipts')!.body.lines
}

afterEach(() => {
  cleanup()
  vi.unstubAllGlobals()
})
beforeEach(() => resetUnsavedChanges())

describe('the series of a goods receipt line (plan 58 part B)', () => {
  it('offers the active series with what the warehouse holds and sends the chosen one', async () => {
    const api = fakeSeries()
    show()
    fill(VOILE)

    fireEvent.focus(await series())
    const options = within(screen.getByRole('listbox')).getAllByRole('option')
    // The switched-off series takes no goods.
    expect(options.map((option) => option.textContent)).toEqual([
      'L-2409 · qalıq 6\u00a0Metr',
      'L-2410',
    ])
    fireEvent.click(options[0])

    expect(await posted(api)).toEqual([
      { productId: VOILE, quantity: '2', unitCost: '3', characteristicId: 's-2409' },
    ])
  })

  it('sends a typed new name as a new series', async () => {
    const api = fakeSeries()
    show()
    fill(VOILE)

    fireEvent.change(await series(), { target: { value: ' L-25 ' } })
    expect(within(screen.getByRole('listbox')).getByRole('option').textContent).toBe(
      az['series.new'].replace('{series}', 'L-25'),
    )

    expect(await posted(api)).toEqual([{ productId: VOILE, quantity: '2', unitCost: '3', characteristic: 'L-25' }])
  })

  it('takes a typed name of a series it has as that series, whatever the case', async () => {
    const api = fakeSeries()
    show()
    fill(VOILE)

    fireEvent.change(await series(), { target: { value: 'l-2410' } })
    fireEvent.blur(await series())

    expect((await series()).getAttribute('value')).toBe('L-2410')
    expect(await posted(api)).toEqual([{ productId: VOILE, quantity: '2', unitCost: '3', characteristicId: 's-2410' }])
  })

  it('asks for the series of a line that has none', async () => {
    const api = fakeSeries()
    show()
    fill(VOILE)
    await series()

    post()

    expect(screen.queryByRole('alertdialog')).toBeNull()
    const box = await series()
    fireEvent.click(within(screen.getByRole('alert')).getByRole('button', { name: 'Sətir 1, Voile VL-280, VL: seriyanı seçin.' }))
    expect(document.activeElement).toBe(box)
    expect(box.getAttribute('aria-invalid')).toBe('true')
    expect(api.sent).toHaveLength(0)
  })

  it('refuses a switched-off series by name', async () => {
    const api = fakeSeries()
    show()
    fill(VOILE)

    fireEvent.change(await series(), { target: { value: 'L-2301' } })
    const note = az['series.switchedOff'].replace('{series}', 'L-2301')
    expect(screen.getByText(note)).toBeTruthy()
    post()

    expect(screen.queryByRole('alertdialog')).toBeNull()
    expect(api.sent).toHaveLength(0)
  })

  it('drops the series when the product changes, and shows no field for a product not kept by series', async () => {
    const api = fakeSeries()
    show()
    fill(VOILE)
    fireEvent.change(await series(), { target: { value: 'L-25' } })

    type('Məhsul (sətir 1)', 'p-plain')

    await vi.waitFor(() => expect(api.asked('p-plain')).toBe(true))
    expect(screen.queryByRole('combobox', { name: `${az['series.label']} (sətir 1)` })).toBeNull()
    expect(await posted(api)).toEqual([{ productId: 'p-plain', quantity: '2', unitCost: '3' }])
  })

  it('shows the series of each line in the question before posting', async () => {
    fakeSeries()
    show()
    fill(VOILE)
    fireEvent.change(await series(), { target: { value: 'L-25' } })

    post()

    expect(screen.getByRole('alertdialog').textContent).toContain(az['series.value'].replace('{series}', 'L-25'))
  })

  it('says in its own words what the server refuses', async () => {
    const api = fakeSeries({
      post: () => json(422, { status: 422, title: 'x', code: 'inventory.characteristic_required' }),
    })
    show()
    fill(VOILE)
    fireEvent.change(await series(), { target: { value: 'L-25' } })

    post()
    confirm()

    await vi.waitFor(() => expect(api.sent).toHaveLength(1))
    expect((await screen.findByRole('alert')).textContent).toContain(az['refusal.inventory.characteristic_required'])
  })
})
