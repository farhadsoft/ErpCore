import { cleanup, fireEvent, screen, waitFor, within } from '@testing-library/react'
import { readFileSync } from 'node:fs'
import { useState } from 'react'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import az from '../locales/az.json'
import { ProblemError } from '../metadata/api'
import { ReferenceSelect } from './ReferenceSelect'
import { wrap } from './testing'

const api = vi.hoisted(() => ({ listRecords: vi.fn(), createRecord: vi.fn() }))

const session = vi.hoisted(() => ({ permissions: ['*'] as string[], article: false }))
vi.mock('../auth/AuthProvider', () => ({ useAuth: () => ({ user: { tenantId: 't-a', permissions: session.permissions } }) }))
vi.mock('../metadata/references', () => ({
  getDefinitionCached: async (_tenantId: string, entity: string) => ({
    name: entity,
    label: { en: entity },
    fields: [
      ...(entity === 'customer'
        ? [
            { name: 'country', type: 'enum', required: true, label: { en: 'Country', az: 'Ölkə' }, options: ['PL', 'AZ'].map((value) => ({ value, label: { en: value } })) },
            { name: 'phone', type: 'string', label: { en: 'Phone', az: 'Telefon' } },
          ]
        : []),
      { name: 'code', type: 'string', required: true, label: { en: 'Code', az: 'Kod' } },
      { name: 'name', type: 'string', required: true, label: { en: 'Name', az: 'Ad' } },
      {
        name: 'kind',
        type: 'enum',
        label: { en: 'Kind', az: 'Növ' },
        options: [{ value: 'goods', label: { en: 'Goods', az: 'Mal' } }],
      },
      ...(entity === 'product' && session.article ? [{ name: 'article', type: 'string', label: { en: 'Article', az: 'Artikul' } }] : []),
      { name: 'isActive', type: 'boolean', label: { en: 'Active', az: 'Aktiv' } },
    ],
  }),
}))
vi.mock('../metadata/api', async (original) => ({ ...(await original<object>()), ...api }))

const record = (id: string, code: string, name: string) => ({ id, version: 1, data: { code, name, kind: 'goods' } })

beforeEach(() => {
  api.listRecords.mockResolvedValue({ items: [record('p-1', 'A-1', 'Alma'), record('p-2', 'A-2', 'Armud')], nextCursor: null })
  api.createRecord.mockResolvedValue(record('p-9', 'N-9', 'Nar'))
})

afterEach(() => {
  cleanup()
  vi.clearAllMocks()
  session.permissions = ['*']
})

const chosen = vi.fn()

function Field() {
  const [value, setValue] = useState({ id: '', label: '' })
  return (
    <ReferenceSelect
      entity="product"
      ariaLabel="Məhsul"
      value={value.id}
      label={value.label}
      onChange={(id, label) => {
        chosen(id, label)
        setValue({ id, label })
      }}
    />
  )
}

function open() {
  wrap(<Field />)
  return screen.getByRole('combobox', { name: 'Məhsul' }) as HTMLInputElement
}

const dialog = () => screen.findByRole('dialog', { name: 'Məhsul: seçim' })

describe('two customers with one name (ERPCO-1026)', () => {
  it('shows the phone beside the name in the list under the field', async () => {
    const customer = (id: string, phone: string | null) => ({ id, version: 1, data: { name: 'Elvin', phone } })
    api.listRecords.mockResolvedValue({ items: [customer('c-1', '050 111 22 33'), customer('c-2', null)], nextCursor: null })
    wrap(<ReferenceSelect entity="customer" ariaLabel="Müştəri" value="" label="" onChange={() => undefined} />)

    fireEvent.change(screen.getByRole('combobox', { name: 'Müştəri' }), { target: { value: 'el' } })

    const list = await screen.findByRole('listbox', { name: 'Müştəri' })
    expect(within(list).getAllByRole('option').map((option) => option.textContent)).toEqual(['Elvin050 111 22 33', 'Elvin'])
  })
})

describe('ReferenceSelect quick matches', () => {
  it('opens on typing, not on focus', async () => {
    const field = open()
    fireEvent.focus(field)
    await new Promise((resolve) => setTimeout(resolve, 400))
    expect(screen.queryByRole('listbox')).toBeNull()

    fireEvent.change(field, { target: { value: 'a' } })
    const list = await screen.findByRole('listbox', { name: 'Məhsul' })
    expect(within(list).getAllByRole('option').map((option) => option.textContent)).toEqual(['Alma', 'Armud'])
    expect(within(list).queryByRole('button')).toBeNull()
  })

  it('is driven by the arrows and Enter', async () => {
    const field = open()
    fireEvent.change(field, { target: { value: 'a' } })
    await screen.findByRole('listbox')
    // The first row is highlighted already (ERPCO-752): one ↓ is the second.
    fireEvent.keyDown(field, { key: 'ArrowDown' })
    fireEvent.keyDown(field, { key: 'Enter' })
    expect(chosen).toHaveBeenLastCalledWith('p-2', 'Armud')
    expect(screen.queryByRole('listbox')).toBeNull()
    expect(field.value).toBe('Armud')
  })

  it('closes on Escape and when focus leaves', async () => {
    const field = open()
    fireEvent.change(field, { target: { value: 'a' } })
    await screen.findByRole('listbox')
    fireEvent.keyDown(field, { key: 'Escape' })
    expect(screen.queryByRole('listbox')).toBeNull()

    fireEvent.keyDown(field, { key: 'ArrowDown' })
    await screen.findByRole('listbox')
    fireEvent.blur(field)
    expect(screen.queryByRole('listbox')).toBeNull()
  })

  it('overlays the page instead of pushing the fields down, without bullets', () => {
    const css = readFileSync('src/styles/components.css', 'utf8')
    const rule = css.match(/\.picker \[role='listbox'\] \{([^}]*)\}/)?.[1] ?? ''
    expect(rule).toContain('position: absolute')
    expect(rule).toContain('list-style: none')
    expect(css).toMatch(/\.picker \{[^}]*position: relative/)
  })
})

// jsdom has no layout and no scrollIntoView: what is testable is that the highlighted row asks to be shown.
describe('ReferenceSelect arrows keep the highlighted row in view', () => {
  const scrolled = vi.fn()

  beforeEach(() => {
    Element.prototype.scrollIntoView = function (this: Element, options?: boolean | ScrollIntoViewOptions) {
      scrolled(this.textContent, options)
    }
  })

  afterEach(() => {
    Reflect.deleteProperty(Element.prototype, 'scrollIntoView')
  })

  it('in the quick matches', async () => {
    const field = open()
    fireEvent.change(field, { target: { value: 'a' } })
    await screen.findByRole('listbox')
    // The first row is highlighted already (ERPCO-752): one ↓ is the second.
    fireEvent.keyDown(field, { key: 'ArrowDown' })
    expect(scrolled).toHaveBeenLastCalledWith('Armud', { block: 'nearest' })
  })

  it('in the selection window', async () => {
    fireEvent.keyDown(open(), { key: 'F4' })
    const window = await dialog()
    await within(window).findByRole('row', { name: /Armud/ })
    const search = within(window).getByRole('textbox', { name: 'Axtar' })
    fireEvent.keyDown(search, { key: 'ArrowDown' })
    expect(scrolled).toHaveBeenLastCalledWith('A-2ArmudMal', { block: 'nearest' })
    fireEvent.keyDown(search, { key: 'ArrowUp' })
    expect(scrolled).toHaveBeenLastCalledWith('A-1AlmaMal', { block: 'nearest' })
  })

  // Scrolling on a click would move the rows between the two clicks of a double-click, which then chooses the neighbour.
  it('but not when a row is clicked', async () => {
    fireEvent.keyDown(open(), { key: 'F4' })
    const window = await dialog()
    const row = await within(window).findByRole('row', { name: /Armud/ })
    scrolled.mockClear()
    fireEvent.click(row)
    expect(row.getAttribute('aria-selected')).toBe('true')
    expect(scrolled).not.toHaveBeenCalled()
    fireEvent.keyDown(within(window).getByRole('textbox', { name: 'Axtar' }), { key: 'ArrowUp' })
    expect(scrolled).toHaveBeenLastCalledWith('A-1AlmaMal', { block: 'nearest' })
  })
})

describe('ReferenceSelect selection window', () => {
  it('opens on F4 with a table of records, and Enter chooses the highlighted one', async () => {
    const field = open()
    fireEvent.keyDown(field, { key: 'F4' })
    const window = await dialog()
    await within(window).findByRole('row', { name: /Armud/ })
    expect(within(window).getAllByRole('columnheader').map((header) => header.textContent)).toEqual(['Kod', 'Ad', 'Növ'])
    expect(within(window).getByRole('row', { name: /Alma/ }).textContent).toBe('A-1AlmaMal')

    const search = within(window).getByRole('textbox', { name: 'Axtar' })
    fireEvent.keyDown(search, { key: 'ArrowDown' })
    fireEvent.keyDown(search, { key: 'Enter' })
    expect(chosen).toHaveBeenLastCalledWith('p-2', 'Armud')
    expect(screen.queryByRole('dialog')).toBeNull()
  })

  it('opens from the choose button, searches the server and chooses on double-click', async () => {
    open()
    fireEvent.click(screen.getByRole('button', { name: 'Məhsul: siyahıdan seç' }))
    const window = await dialog()
    fireEvent.change(within(window).getByRole('textbox', { name: 'Axtar' }), { target: { value: 'arm' } })
    await waitFor(() => expect(api.listRecords).toHaveBeenLastCalledWith('product', expect.objectContaining({ q: 'arm' })))
    fireEvent.doubleClick(await within(window).findByRole('row', { name: /Armud/ }))
    expect(chosen).toHaveBeenLastCalledWith('p-2', 'Armud')
    expect(screen.queryByRole('dialog')).toBeNull()
  })

  it('closes on Escape without choosing', async () => {
    fireEvent.keyDown(open(), { key: 'F4' })
    const window = await dialog()
    fireEvent.keyDown(within(window).getByRole('textbox', { name: 'Axtar' }), { key: 'Escape' })
    await waitFor(() => expect(screen.queryByRole('dialog')).toBeNull())
    expect(chosen).not.toHaveBeenCalled()
  })

  it('creates a record from the window and chooses it', async () => {
    fireEvent.keyDown(open(), { key: 'F4' })
    const window = await dialog()
    fireEvent.click(await within(window).findByRole('button', { name: 'Yarat' }))
    expect(within(window).getByRole<HTMLInputElement>('checkbox', { name: /Aktiv/ }).checked).toBe(true)
    fireEvent.change(within(window).getByRole('textbox', { name: /Kod/ }), { target: { value: 'N-9' } })
    fireEvent.change(within(window).getByRole('textbox', { name: /Ad/ }), { target: { value: 'Nar' } })
    fireEvent.click(within(window).getByRole('button', { name: 'Yadda saxla' }))
    await waitFor(() => expect(chosen).toHaveBeenLastCalledWith('p-9', 'Nar'))
    expect(api.createRecord.mock.calls[0][0]).toBe('product')
    expect(screen.queryByRole('dialog')).toBeNull()
  })

  it.each([
    ['under the Code box', { '/code': ['The server’s English words.'] }],
    ['above the form', {}],
  ])('words a refused new record in the app language, %s (GH #771)', async (_where, errors) => {
    api.createRecord.mockRejectedValueOnce(new ProblemError(409, 'The server’s English words.', 'numbering.series_busy', errors))
    fireEvent.keyDown(open(), { key: 'F4' })
    const window = await dialog()
    fireEvent.click(await within(window).findByRole('button', { name: 'Yarat' }))
    fireEvent.change(within(window).getByRole('textbox', { name: /Kod/ }), { target: { value: 'N-9' } })
    fireEvent.change(within(window).getByRole('textbox', { name: /Ad/ }), { target: { value: 'Nar' } })
    fireEvent.click(within(window).getByRole('button', { name: 'Yadda saxla' }))

    expect(await within(window).findByText(az['record.refusal.numbering.series_busy'])).toBeTruthy()
    expect(within(window).queryByText('The server’s English words.')).toBeNull()
  })
})

describe('a product added from the picker with an article another one has', () => {
  beforeEach(() => {
    session.article = true
  })
  afterEach(() => {
    session.article = false
    vi.unstubAllGlobals()
  })

  it('is asked about before it is created (decision 188)', async () => {
    const same = { uniqueArticle: false, total: 1, products: [{ id: 'p-2', code: 'A-2', name: 'Armud', markedForDeletion: false }] }
    vi.stubGlobal('fetch', vi.fn(async () => new Response(JSON.stringify(same), { headers: { 'Content-Type': 'application/json' } })))
    fireEvent.keyDown(open(), { key: 'F4' })
    const window = await dialog()
    fireEvent.click(await within(window).findByRole('button', { name: 'Yarat' }))
    fireEvent.change(within(window).getByRole('textbox', { name: /Kod/ }), { target: { value: 'N-9' } })
    fireEvent.change(within(window).getByRole('textbox', { name: /Ad/ }), { target: { value: 'Nar' } })
    fireEvent.change(within(window).getByRole('textbox', { name: /Artikul/ }), { target: { value: 'ZZ-9' } })
    fireEvent.click(within(window).getByRole('button', { name: 'Yadda saxla' }))

    const question = await screen.findByRole('alertdialog')
    expect(question.textContent).toContain('A-2, Armud')
    expect(api.createRecord).not.toHaveBeenCalled()
    fireEvent.click(within(question).getByRole('button', { name: az['product.article.saveAnyway'] }))
    await waitFor(() => expect(chosen).toHaveBeenLastCalledWith('p-9', 'Nar'))
  })
})

describe('a customer added from the picker', () => {
  afterEach(() => vi.unstubAllGlobals())

  it('starts in the company’s country', async () => {
    vi.stubGlobal('fetch', vi.fn(async () => new Response(JSON.stringify({ countryCode: 'AZ' }), { headers: { 'Content-Type': 'application/json' } })))
    wrap(<ReferenceSelect entity="customer" ariaLabel="Müştəri" value="" label="" onChange={chosen} />)
    fireEvent.keyDown(screen.getByRole('combobox', { name: 'Müştəri' }), { key: 'F4' })
    const window = await screen.findByRole('dialog')
    fireEvent.click(await within(window).findByRole('button', { name: 'Yarat' }))

    expect((await within(window).findByRole<HTMLSelectElement>('combobox', { name: /Ölkə/ })).value).toBe('AZ')
  })
})

describe('adding a record from the picker (GH #919)', () => {
  async function creating(permissions: string[]) {
    session.permissions = permissions
    fireEvent.keyDown(open(), { key: 'F4' })
    const window = await dialog()
    await within(window).findByText('Armud')
    return within(window).queryByRole('button', { name: 'Yarat' })
  }

  it('offers no new product without catalog.write, though other records may be written', async () => {
    expect(await creating(['catalog.read', 'parties.write', 'metadata.records.write'])).toBeNull()
  })

  it('offers one with catalog.write', async () => {
    expect(await creating(['catalog.read', 'catalog.write'])).toBeTruthy()
  })

  it('offers a new customer to who only adds them (ERPCO-787)', async () => {
    session.permissions = ['parties.read', 'parties.add_customer']
    wrap(<ReferenceSelect entity="customer" ariaLabel="Müştəri" value="" label="" onChange={chosen} />)
    fireEvent.keyDown(screen.getByRole('combobox', { name: 'Müştəri' }), { key: 'F4' })
    const window = await screen.findByRole('dialog')

    fireEvent.click(await within(window).findByRole('button', { name: 'Yarat' }))

    expect(await within(window).findByRole('textbox', { name: /Ad/ })).toBeTruthy()
  })

  it('offers no new supplier with that right', async () => {
    session.permissions = ['parties.read', 'parties.add_customer']
    wrap(<ReferenceSelect entity="supplier" ariaLabel="Təchizatçı" value="" label="" onChange={chosen} />)
    fireEvent.keyDown(screen.getByRole('combobox', { name: 'Təchizatçı' }), { key: 'F4' })
    const window = await screen.findByRole('dialog')
    await within(window).findByText('Armud')

    expect(within(window).queryByRole('button', { name: 'Yarat' })).toBeNull()
  })
})

describe('a product picked for a document line (GH #990)', () => {
  const pickFirst = async (name: string) => {
    api.listRecords.mockResolvedValue({ items: [record('p-3', 'A-3', name)], nextCursor: null })
    const picked = vi.fn()
    wrap(<ReferenceSelect entity="product" forLine ariaLabel="Məhsul" value="" label="" onChange={picked} />)
    const field = screen.getByRole('combobox', { name: 'Məhsul' })
    fireEvent.change(field, { target: { value: 'a' } })
    await screen.findByRole('listbox')
    fireEvent.keyDown(field, { key: 'ArrowDown' })
    fireEvent.keyDown(field, { key: 'Enter' })
    return picked.mock.lastCall!
  }

  it('gives no code when the label already is the code', async () => {
    const [, label, row] = await pickFirst('')

    expect(label).toBe('A-3')
    expect(row.code).toBeUndefined()
  })

  it('gives the code beside a name', async () => {
    const [, label, row] = await pickFirst('Ayva')

    expect(label).toBe('Ayva')
    expect(row.code).toBe('A-3')
  })
})

describe('a supplier that is not in the list yet (ERPCO-1039)', () => {
  const field = (entity: string) => {
    api.listRecords.mockResolvedValue({ items: [], nextCursor: null })
    wrap(<ReferenceSelect entity={entity} ariaLabel="Təchizatçı" value="" label="" onChange={chosen} />)
    const input = screen.getByRole('combobox', { name: 'Təchizatçı' })
    fireEvent.change(input, { target: { value: ' Yeni MMC ' } })
    return input
  }
  const filledName = async () => {
    const window = await screen.findByRole('dialog', { name: 'Təchizatçı: seçim' })
    return ((await within(window).findByRole('textbox', { name: /^Ad/ })) as HTMLInputElement).value
  }

  it('says it was not found and offers to create it under the typed name', async () => {
    field('supplier')

    const list = await screen.findByRole('listbox', { name: 'Təchizatçı' })
    expect(list.textContent).toContain('«Yeni MMC» tapılmadı.')
    fireEvent.click(within(list).getByRole('option', { name: '+ «Yeni MMC» yarat' }))

    expect(await filledName()).toBe('Yeni MMC')
  })

  it('opens the same form with Enter', async () => {
    const input = field('supplier')
    await screen.findByRole('option', { name: '+ «Yeni MMC» yarat' })

    fireEvent.keyDown(input, { key: 'Enter' })

    expect(await filledName()).toBe('Yeni MMC')
  })

  it.each(['ctrlKey', 'metaKey'])('does not open the form on Enter with %s, the key that saves', async (modifier) => {
    const input = field('supplier')
    await screen.findByRole('option', { name: '+ «Yeni MMC» yarat' })

    fireEvent.keyDown(input, { key: 'Enter', [modifier]: true })

    expect(screen.queryByRole('dialog')).toBeNull()
  })

  it('offers no such line where no record may be added', async () => {
    session.permissions = ['metadata.records.read']
    field('supplier')

    await new Promise((resolve) => setTimeout(resolve, 400))
    expect(screen.queryByRole('listbox')).toBeNull()
  })
})
