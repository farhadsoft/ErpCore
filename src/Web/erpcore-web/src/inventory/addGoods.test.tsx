import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react'
import { IntlProvider } from 'react-intl'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { LookupField } from '../documents/LookupField'
import az from '../locales/az.json'
import { hasUnsavedChanges, resetUnsavedChanges } from '../unsaved'
import type { DocumentKind } from './api'
import { forgetWarehouses, lastWarehouse, rememberWarehouse } from './lastWarehouse'
import { StockPostingForm } from './StockPostingForm'

/* ERPCO-946: on a phone goods are added by one button under the lines, and the warehouse is the one last chosen there. */

// The first test of a file loads the whole form: slow on a busy machine, not stuck (GH #809).
vi.setConfig({ testTimeout: 15_000 })

const member = vi.hoisted(() => ({ userId: 'u-1', tenantId: 't-a' }))

vi.mock('../auth/AuthProvider', () => ({
  useAuth: () => ({ user: { ...member, email: 'a@example.com', permissions: ['*'] } }),
}))

// The picker has its own tests; here the button or the field chooses one product in one click.
vi.mock('../documents/ReferenceSelect', () => ({
  ReferenceSelect: ({
    ariaLabel,
    value,
    label,
    opener,
    onChange,
  }: {
    ariaLabel: string
    value: string
    label: string
    opener?: { text: string }
    onChange: (id: string, label: string, row?: { unitCode?: string; code?: string }) => void
  }) => (
    <button
      type="button"
      aria-label={opener ? undefined : ariaLabel}
      onClick={() => onChange('p-1', 'Detal', { unitCode: 'C62', code: 'WIDGET' })}
    >
      {opener ? opener.text : value ? label : '…'}
    </button>
  ),
}))

vi.mock('../documents/WarehouseSelect', () => ({
  WarehouseSelect: ({
    ariaLabel,
    value,
    onChange,
  }: {
    ariaLabel: string
    value: string
    onChange: (id: string, label: string) => void
  }) => (
    <select
      aria-label={ariaLabel}
      value={value}
      onChange={(event) => onChange(event.target.value, event.target.selectedOptions[0].textContent ?? '')}
    >
      <option value="">-</option>
      <option value="w-1">Əsas anbar</option>
      <option value="w-2">Mağaza</option>
    </select>
  ),
}))

const json = (status: number, body: unknown) =>
  new Response(JSON.stringify(body), { status, headers: { 'Content-Type': 'application/json' } })

let warehouses: { id: string; name: string; isActive: boolean }[]
let posted: { lines: unknown[] }[]

beforeEach(() => {
  resetUnsavedChanges()
  localStorage.clear()
  member.userId = 'u-1'
  member.tenantId = 't-a'
  warehouses = [
    { id: 'w-1', name: 'Əsas anbar', isActive: true },
    { id: 'w-2', name: 'Mağaza', isActive: true },
  ]
  posted = []
  vi.stubGlobal(
    'fetch',
    vi.fn(async (input: RequestInfo | URL, init?: RequestInit) => {
      const { pathname } = new URL(String(input), window.location.origin)
      if (pathname === '/api/inventory/warehouses') return json(200, warehouses)
      if (pathname === '/api/identity/company') return json(200, { baseCurrency: 'AZN' })
      if (pathname === '/api/inventory/issues') {
        posted.push(JSON.parse(String(init?.body)) as { lines: unknown[] })
        return json(201, { documentId: 'd-1', movements: [] })
      }
      return json(404, { title: 'Not stubbed' })
    }),
  )
})

afterEach(() => {
  cleanup()
  vi.unstubAllGlobals()
})

const onPhone = () =>
  vi.stubGlobal('matchMedia', (query: string) => ({ matches: query.includes('600px'), addEventListener() {}, removeEventListener() {} }))

function show(kind: DocumentKind) {
  render(
    <IntlProvider locale="az" messages={az} defaultLocale="en">
      <main>
        <StockPostingForm kind={kind} onClose={() => {}} />
      </main>
    </IntlProvider>,
  )
}

const addButton = () => screen.queryByRole('button', { name: az['count.find.add'] })
const toolbarAdd = () => screen.queryByRole('button', { name: new RegExp(`^${az['form.line.add']}`) })
const rows = () => document.querySelectorAll('.document-lines tbody tr')
const removeName = az['form.line.remove'].replace('{product}', 'Detal')
const warehouse = () => screen.getByLabelText<HTMLSelectElement>(az['form.field.warehouse'])
const choose = (id: string) => fireEvent.change(warehouse(), { target: { value: id } })
const settled = () => new Promise((resolve) => setTimeout(resolve, 30))

describe('adding goods on a phone', () => {
  it.each(['receipt', 'issue', 'transfer'] as const)('starts a %s with no line and one button under the lines', (kind) => {
    onPhone()
    show(kind)

    expect(rows()).toHaveLength(0)
    expect(toolbarAdd()).toBeNull()
    expect(addButton()).not.toBeNull()
    expect(screen.getByText(az['posting.addGoods.hint'])).toBeTruthy()
  })

  it('makes a line of the chosen product, with the cursor in its quantity', async () => {
    onPhone()
    show('receipt')

    fireEvent.click(addButton()!)

    expect(rows()).toHaveLength(1)
    const card = rows()[0].querySelector('[data-card="title"]')!
    expect(card.querySelector('.line-name')!.textContent).toBe('Detal')
    expect(card.textContent).toContain('WIDGET')
    expect(screen.queryByText(az['posting.addGoods.hint'])).toBeNull()
    await waitFor(() => expect(document.activeElement).toBe(screen.getByLabelText(`${az['posting.quantity']} (sətir 1)`)))
  })

  it('takes a line out by its own ✕', () => {
    onPhone()
    show('issue')
    fireEvent.click(addButton()!)
    fireEvent.click(addButton()!)
    expect(rows()).toHaveLength(2)

    fireEvent.click(within(rows()[0] as HTMLElement).getByRole('button', { name: removeName }))

    expect(rows()).toHaveLength(1)
    expect(document.activeElement).toBe(addButton())
  })

  it('leaves a line with nothing typed out of what it posts', async () => {
    onPhone()
    show('issue')
    choose('w-1')
    // A keyboard's Ins still adds an empty line.
    fireEvent.keyDown(warehouse(), { key: 'Insert' })
    fireEvent.click(addButton()!)
    fireEvent.change(screen.getByLabelText(`${az['posting.quantity']} (sətir 2)`), { target: { value: '3' } })
    expect(rows()).toHaveLength(2)

    fireEvent.click(within(screen.getByRole('toolbar')).getByRole('button', { name: az['journal.action.post'] }))
    fireEvent.click(within(screen.getByRole('alertdialog')).getByRole('button', { name: az['journal.confirm.yes'] }))

    await waitFor(() => expect(posted).toHaveLength(1))
    expect(posted[0].lines).toEqual([{ productId: 'p-1', quantity: '3', unitCost: null }])
  })

  it('leaves the desk its toolbar and first empty line', () => {
    show('receipt')

    expect(toolbarAdd()).not.toBeNull()
    expect(rows()).toHaveLength(1)
    expect(addButton()).toBeNull()
  })

  it('leaves opening stock as it was', () => {
    onPhone()
    show('opening')

    expect(toolbarAdd()).not.toBeNull()
    expect(rows()).toHaveLength(1)
    expect(addButton()).toBeNull()
  })
})

describe('the warehouse last chosen on this phone', () => {
  const hint = () => screen.queryByText(az['posting.lastWarehouse'])

  async function chooseAndReopen(kind: DocumentKind, id = 'w-2') {
    show(kind)
    choose(id)
    cleanup()
    resetUnsavedChanges()
  }

  it.each(['receipt', 'issue'] as const)('stands on the next %s, and is no unsaved change', async (kind) => {
    onPhone()
    await chooseAndReopen('receipt')

    show(kind)

    await waitFor(() => expect(warehouse().value).toBe('w-2'))
    expect(hint()).not.toBeNull()
    expect(hasUnsavedChanges()).toBe(false)
  })

  it('goes without its note once another is chosen', async () => {
    onPhone()
    await chooseAndReopen('receipt')
    show('receipt')
    await waitFor(() => expect(hint()).not.toBeNull())

    choose('w-1')

    expect(hint()).toBeNull()
  })

  it('is not put into a transfer, and a transfer does not change it', async () => {
    onPhone()
    await chooseAndReopen('receipt')
    show('transfer')
    await settled()
    expect(screen.getByLabelText<HTMLSelectElement>(az['posting.from']).value).toBe('')
    fireEvent.change(screen.getByLabelText(az['posting.from']), { target: { value: 'w-1' } })
    expect(lastWarehouse('u-1.t-a')).toBe('w-2')
  })

  it('is neither kept nor used on the desk', async () => {
    await chooseAndReopen('receipt')
    expect(lastWarehouse('u-1.t-a')).toBe('')

    rememberWarehouse('u-1.t-a', 'w-2')
    show('receipt')
    await settled()

    expect(warehouse().value).toBe('')
  })

  it.each([
    ['another user', () => (member.userId = 'u-2')],
    ['another company', () => (member.tenantId = 't-b')],
    ['it is out of use', () => (warehouses[1].isActive = false)],
  ])('is not taken for %s', async (_why, change) => {
    onPhone()
    await chooseAndReopen('receipt')
    change()

    show('receipt')
    await settled()

    expect(warehouse().value).toBe('')
    expect(hint()).toBeNull()
  })

  it('is forgotten with every other on sign-out and a company switch', () => {
    rememberWarehouse('u-1.t-a', 'w-2')
    rememberWarehouse('u-2.t-b', 'w-1')

    forgetWarehouses()

    expect([lastWarehouse('u-1.t-a'), lastWarehouse('u-2.t-b')]).toEqual(['', ''])
  })
})

it('opens the selection window from a picker that is one button, and answers with the row', async () => {
  const onChange = vi.fn()
  render(
    <IntlProvider locale="az" messages={az} defaultLocale="en">
      <LookupField
        ariaLabel={az['form.line.product']}
        value=""
        label=""
        columns={[az['select.name']]}
        search={async () => [{ id: 'p-1', label: 'Detal', cells: ['Detal'] }]}
        onChange={onChange}
        opener={{ text: az['count.find.add'], className: 'journal-button' }}
      />
    </IntlProvider>,
  )
  expect(screen.queryByRole('combobox')).toBeNull()

  fireEvent.click(screen.getByRole('button', { name: az['count.find.add'] }))
  const dialog = await screen.findByRole('dialog')
  fireEvent.click(await within(dialog).findByText('Detal'))
  fireEvent.click(within(dialog).getByRole('button', { name: az['select.choose'] }))

  await waitFor(() => expect(onChange).toHaveBeenCalled())
  expect(onChange.mock.calls[0].slice(0, 2)).toEqual(['p-1', 'Detal'])
})
