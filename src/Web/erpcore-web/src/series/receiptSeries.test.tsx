import { cleanup, fireEvent, render, screen, within } from '@testing-library/react'
import { IntlProvider } from 'react-intl'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { StockPostingForm } from '../inventory/StockPostingForm'
import az from '../locales/az.json'
import { resetUnsavedChanges } from '../unsaved'
import { fakeSeries, json, VOILE } from './testing'

vi.setConfig({ testTimeout: 15_000 })

// Not `*`: the receipt would then also ask for a supplier and the user's employee name, which these tests are not about.
const auth = vi.hoisted(() => ({ permissions: ['catalog.read', 'inventory.read'] }))
vi.mock('../auth/AuthProvider', () => ({
  useAuth: () => ({
    user: { userId: 'u-1', email: 'a@example.com', tenantId: 't-a', permissions: auth.permissions },
  }),
}))

vi.mock('../documents/ReferenceSelect', async () => (await import('./testing')).referenceSelectMock)
vi.mock('../documents/WarehouseSelect', async () => (await import('./testing')).warehouseSelectMock)

function show(kind: 'receipt' | 'issue' = 'receipt') {
  render(
    <IntlProvider locale="az" messages={az} defaultLocale="en">
      <main>
        <StockPostingForm kind={kind} onClose={() => {}} />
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
  auth.permissions = ['catalog.read', 'inventory.read']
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

describe('the series of two goods issue lines (ERPCO-1133)', () => {
  it('names the line that already takes a series and dims what is then short', async () => {
    fakeSeries()
    show('issue')
    type(az['form.field.warehouse'], 'w-1')
    type('Məhsul (sətir 1)', VOILE)
    type(`${az['posting.quantity']} (sətir 1)`, '5')
    fireEvent.focus(await series())
    fireEvent.click(within(screen.getByRole('listbox')).getAllByRole('option')[1])
    fireEvent.blur(await series())
    fireEvent.click(screen.getByRole('button', { name: az['form.line.add'] }))
    type('Məhsul (sətir 2)', VOILE)
    type(`${az['posting.quantity']} (sətir 2)`, '2')

    fireEvent.focus(await series(2))

    const [, second] = within(screen.getByRole('listbox')).getAllByRole('option')
    // Line 1 takes 5 of the 6, so 1 is left for a line that asks for 2.
    expect(second.textContent).toContain(az['series.taken'].replace('{line}', '1'))
    expect(second.hasAttribute('data-short')).toBe(true)
  })
})

describe('a transfer line of goods in another state (ERPCO-1133)', () => {
  it('is counted against no series stock and takes none from another line', async () => {
    // A saved draft is only read without the right to change it, and then says nothing of what is left.
    auth.permissions = [...auth.permissions, 'inventory.write']
    fakeSeries()
    const served = globalThis.fetch
    const line = (id: string, quantity: string, stateId: string | null) => ({
      id,
      productId: VOILE,
      quantity,
      unitCost: null,
      stateId,
      characteristicId: 's-2409',
      characteristic: 'L-2409',
    })
    const draft = {
      id: 's-1',
      kind: 'transfer',
      version: 1,
      warehouseId: 'w-1',
      targetWarehouseId: 'w-2',
      supplierId: null,
      savedOn: '2026-12-22',
      lines: [line('l-1', '5', null), line('l-2', '9', 'st-used')],
    }
    // A saved draft is not shown before its goods are named, which needs the product's fields.
    const product = { fields: [{ name: 'name', type: 'string' }] }
    vi.stubGlobal('fetch', (input: RequestInfo | URL, init?: RequestInit) => {
      if (String(input).endsWith('/documents/drafts/s-1')) return Promise.resolve(json(200, draft))
      if (String(input).endsWith('/metadata/entities/product')) return Promise.resolve(json(200, product))
      return served(input, init)
    })
    render(
      <IntlProvider locale="az" messages={az} defaultLocale="en">
        <main>
          <StockPostingForm kind="transfer" draftId="s-1" onClose={() => {}} />
        </main>
      </IntlProvider>,
    )
    const left = az['series.left'].replace('{quantity}', '6 Metr')
    await screen.findByText(left)
    // Only the New line says what is left, and neither names the other.
    expect(screen.getAllByText(left)).toHaveLength(1)
    const taken = new RegExp(az['series.taken'].split('{')[0].trim())
    expect(screen.queryByText(taken)).toBeNull()

    fireEvent.focus(await series(2))
    const [option] = within(screen.getByRole('listbox')).getAllByRole('option')
    expect(option.hasAttribute('data-short')).toBe(false)
    expect(option.textContent).not.toMatch(taken)
  })
})
