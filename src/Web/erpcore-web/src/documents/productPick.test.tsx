// @vitest-environment jsdom
import { act, cleanup, fireEvent, screen, waitFor, within } from '@testing-library/react'
import { useState } from 'react'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { DocumentLines } from './DocumentLines'
import { blankLine, type LineDraft } from './draft'
import { wrap } from './testing'

const api = vi.hoisted(() => ({ listRecords: vi.fn() }))
// What a company's Studio did to the product's fields: hid some, or listed them in another order.
const studio = vi.hoisted(() => ({ hidden: [] as string[], reversed: false }))

vi.mock('../auth/AuthProvider', () => ({ useAuth: () => ({ user: { tenantId: 't-a' } }) }))
vi.mock('../metadata/references', () => ({
  getDefinitionCached: async () => {
    const fields = [
      { name: 'code', type: 'string', label: { en: 'Code', az: 'Kod' } },
      { name: 'article', type: 'string', label: { en: 'Article', az: 'Artikul' } },
      { name: 'name', type: 'string', label: { en: 'Name', az: 'Ad' } },
      { name: 'kind', type: 'enum', label: { en: 'Kind', az: 'Növ' }, options: [{ value: 'goods', label: { az: 'Mal' } }] },
      {
        name: 'unit',
        type: 'enum',
        label: { en: 'Unit', az: 'Vahid' },
        options: [
          { value: 'C62', label: { az: 'Ədəd' } },
          { value: 'LTR', label: { az: 'Litr' } },
        ],
      },
    ].map((field) => ({ ...field, hidden: studio.hidden.includes(field.name) }))
    return { name: 'product', label: { en: 'Product' }, fields: studio.reversed ? fields.reverse() : fields }
  },
}))
vi.mock('../metadata/api', async (original) => ({ ...(await original<object>()), ...api }))

const record = (id: string, code: string, name: string, unit: string, article?: string) => ({
  id,
  version: 1,
  data: { code, name, unit, kind: 'goods', ...(article ? { article } : {}) },
})

beforeEach(() => {
  api.listRecords.mockResolvedValue({
    items: [record('p-1', 'YF-001', 'Yağ filtri', 'C62', 'OC-471'), record('p-2', 'MY-200', 'Mühərrik yağı', 'LTR')],
    nextCursor: null,
  })
})

afterEach(() => {
  cleanup()
  vi.clearAllMocks()
  studio.hidden = []
  studio.reversed = false
})

function Lines({ first = blankLine() }: { first?: LineDraft }) {
  const [lines, setLines] = useState<LineDraft[]>(() => [first, blankLine()])
  return <DocumentLines lines={lines} amounts={() => null} totals={null} currency="AZN" readOnly={false} onChange={setLines} />
}

const field = (n = 1) => screen.getByRole('combobox', { name: `Məhsul ${n}` })
const quantity = (n = 1) => screen.getByRole('textbox', { name: `Miqdar ${n}` }) as HTMLInputElement
const unitCell = (n = 1) => field(n).closest('tr')!.querySelector('td[data-label="Vahid"]')!

/** Lets the focus moves queued on animation frames run: a fixed sleep could end before them on a busy machine. */
async function frames(count = 4) {
  for (let frame = 0; frame < count; frame++) await new Promise((resolve) => requestAnimationFrame(resolve))
}

async function type(n = 1) {
  fireEvent.change(field(n), { target: { value: 'yağ' } })
  return screen.findByRole('listbox', { name: `Məhsul ${n}` })
}

async function pickWithKeys(position: number, n = 1) {
  await type(n)
  // The first row is highlighted already, so the arrows go from there (ERPCO-752).
  for (let step = 1; step < position; step++) fireEvent.keyDown(field(n), { key: 'ArrowDown' })
  fireEvent.keyDown(field(n), { key: 'Enter' })
}

describe('choosing a product on a document line (GH #821)', () => {
  it('lists code, name and unit under the field', async () => {
    wrap(<Lines />)
    const list = await type()
    const cells = within(list)
      .getAllByRole('option')
      .map((option) => Array.from(option.children, (cell) => cell.textContent))
    await waitFor(() => expect(cells).toEqual([['YF-001', 'Yağ filtri', 'Ədəd'], ['MY-200', 'Mühərrik yağı', 'Litr']]))
    const head = list.parentElement!.querySelector('.picker-head')!
    expect(Array.from(head.children, (cell) => cell.textContent)).toEqual(['Kod', 'Ad', 'Vahid'])
  })

  it('shows code, article, name and unit in the selection window', async () => {
    wrap(<Lines />)
    fireEvent.keyDown(field(), { key: 'F4' })
    const dialog = await screen.findByRole('dialog', { name: 'Məhsul: seçim' })
    await within(dialog).findByRole('row', { name: /Yağ filtri/ })
    expect(within(dialog).getAllByRole('columnheader').map((head) => head.textContent)).toEqual(['Kod', 'Artikul', 'Ad', 'Vahid'])
    expect(within(dialog).getByRole('row', { name: /Yağ filtri/ }).textContent).toBe('YF-001OC-471Yağ filtriƏdəd')
  })

  it('keeps each value under its heading when the company hides a field', async () => {
    studio.hidden = ['code']
    wrap(<Lines />)
    const list = await type()
    await waitFor(() =>
      expect(Array.from(within(list).getAllByRole('option')[0].children, (cell) => cell.textContent)).toEqual(['', 'Yağ filtri', 'Ədəd']),
    )
    const head = list.parentElement!.querySelector('.picker-head')!
    expect(Array.from(head.children, (cell) => cell.textContent)).toEqual(['', 'Ad', 'Vahid'])
  })

  it('keeps its own column order when the company moves the fields', async () => {
    studio.reversed = true
    wrap(<Lines />)
    const list = await type()
    await waitFor(() =>
      expect(Array.from(within(list).getAllByRole('option')[0].children, (cell) => cell.textContent)).toEqual(['YF-001', 'Yağ filtri', 'Ədəd']),
    )
    fireEvent.keyDown(field(), { key: 'Escape' })
    fireEvent.keyDown(field(), { key: 'F4' })
    const dialog = await screen.findByRole('dialog', { name: 'Məhsul: seçim' })
    await within(dialog).findByRole('row', { name: /Yağ filtri/ })
    expect(within(dialog).getAllByRole('columnheader').map((head) => head.textContent)).toEqual(['Kod', 'Artikul', 'Ad', 'Vahid'])
  })

  it('takes a whole name when the box is left, without pulling the focus back (GH #913)', async () => {
    wrap(<Lines />)
    act(() => field(1).focus())
    fireEvent.change(field(1), { target: { value: 'Yağ filtri' } })
    await screen.findByRole('listbox', { name: 'Məhsul 1' })

    act(() => quantity(2).focus())

    await waitFor(() => expect((field(1) as HTMLInputElement).value).toBe('Yağ filtri'))
    await frames()
    expect(document.activeElement).toBe(quantity(2))
  })

  it('shows the unit as soon as the product is picked, and moves to the quantity', async () => {
    wrap(<Lines />)
    await screen.findByRole('textbox', { name: 'Miqdar 2' })
    expect(unitCell(2).textContent).toBe('—')

    await pickWithKeys(2, 2)

    expect(unitCell(2).textContent).toBe('Litr')
    expect(unitCell(1).textContent).toBe('—')
    await waitFor(() => expect(document.activeElement).toBe(quantity(2)))
    // The text is selected a frame after the focus lands.
    await waitFor(() => expect([quantity(2).selectionStart, quantity(2).selectionEnd]).toEqual([0, quantity(2).value.length]))
  })

  it('selects the whole quantity also when focusing it rewrites its text', async () => {
    wrap(<Lines first={{ ...blankLine(), quantity: '2.000' }} />)
    await pickWithKeys(1)

    await waitFor(() => expect(document.activeElement).toBe(quantity()))
    await frames()
    expect(quantity().value).toBe('2.000')
    expect([quantity().selectionStart, quantity().selectionEnd]).toEqual([0, 5])
  })

  it('does the same after a pick in the selection window', async () => {
    wrap(<Lines />)
    field().focus()
    fireEvent.keyDown(field(), { key: 'F4' })
    const dialog = await screen.findByRole('dialog', { name: 'Məhsul: seçim' })
    fireEvent.doubleClick(await within(dialog).findByRole('row', { name: /Yağ filtri/ }))

    expect(unitCell().textContent).toBe('Ədəd')
    await waitFor(() => expect(screen.queryByRole('dialog')).toBeNull())
    // The window gives the focus back to the field it opened from; the quantity must have it after that.
    await frames()
    expect(document.activeElement).toBe(quantity())
  })

  it('drops the unit when the choice is typed over, and takes the next product’s', async () => {
    wrap(<Lines />)
    await pickWithKeys(1)
    expect(unitCell().textContent).toBe('Ədəd')

    fireEvent.change(field(), { target: { value: 'x' } })
    expect(unitCell().textContent).toBe('—')

    await pickWithKeys(2)
    expect(unitCell().textContent).toBe('Litr')
  })
})
