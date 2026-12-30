import { readFileSync } from 'node:fs'
import { act, cleanup, fireEvent, render, screen, waitFor, within, type RenderResult } from '@testing-library/react'
import { IntlProvider } from 'react-intl'
import { afterEach, describe, expect, it, vi } from 'vitest'
import az from '../locales/az.json'
import { WindowContext } from '../components/windowContext'
import { resetUnsavedChanges, useUnsavedChanges } from '../unsaved'
import type { CardType } from '../components/windows'
import { InWindows } from '../documents/testingWindows'
import { EntityPage } from './EntityPage'
import { RecordCard } from './RecordCard'

vi.mock('../auth/AuthProvider', () => ({
  useAuth: () => ({ user: { userId: 'u-1', email: 'a@example.com', tenantId: 't-a', permissions: ['*'] } }),
}))

const definition = {
  name: 'product',
  label: { en: 'Product', az: 'Məhsul' },
  fields: [
    { name: 'code', type: 'string', required: true, label: { en: 'Code', az: 'Kod' } },
    { name: 'name', type: 'string', label: { en: 'Name', az: 'Ad' } },
    {
      name: 'kind',
      type: 'enum',
      required: true,
      label: { en: 'Kind', az: 'Növ' },
      options: [
        { value: 'goods', label: { en: 'Goods', az: 'Mal' } },
        { value: 'service', label: { en: 'Service', az: 'Xidmət' } },
      ],
    },
    { name: 'colour', type: 'string', label: { en: 'Colour', az: 'Rəng' } },
  ],
}

const stored = { id: 'p-1', version: 1, data: { code: 'A-1', name: 'Alma', kind: 'goods' } }

const lists = [
  { id: 'l-1', name: 'Topdan', isDefault: false, currency: 'USD' },
  { id: 'l-2', name: 'Pərakəndə', isDefault: true, currency: 'AZN' },
  { id: 'l-3', name: 'Boş', isDefault: false, currency: 'AZN' },
]

const json = (body: unknown, status = 200) =>
  new Response(JSON.stringify(body), { status, headers: { 'Content-Type': 'application/json' } })

function stub(form?: { layout: { title?: Record<string, string>; fields: string[] }[] }, catalog = [...lists]) {
  const writes: { method: string; url: string; body: unknown }[] = []
  let record = stored
  // A price with more decimals than money carries, and one past what a float holds exactly.
  const prices: Record<string, { unitPrice: string; validFrom: string }> = {
    'l-1': { unitPrice: '0.1234', validFrom: '2026-01-05' },
    'l-2': { unitPrice: '12345678901234567.89', validFrom: '2026-02-01' },
  }
  vi.stubGlobal(
    'fetch',
    vi.fn(async (input: RequestInfo | URL, init?: RequestInit) => {
      if (String(input).endsWith('/company/calendar')) return new Response(JSON.stringify({ timeZone: 'Asia/Baku', today: new Date().toISOString().slice(0, 10) }))
      const url = new URL(String(input), 'http://localhost')
      const method = init?.method ?? 'GET'
      if (url.pathname === '/api/catalog/product-groups/assign') return json({ code: 'catalog.group_assignment_invalid' }, 400)
      if (method !== 'GET') {
        const body = JSON.parse(String(init?.body))
        writes.push({ method, url: url.pathname, body })
        const items = /price-lists\/(l-\d)\/items$/.exec(url.pathname)
        if (items) {
          prices[items[1]] = { unitPrice: body.unitPrice, validFrom: body.validFrom }
          return json(prices[items[1]])
        }
        record = { id: 'p-1', version: record.version + 1, data: body.data }
        return json(record)
      }
      if (url.pathname === '/api/metadata/entities/product') return json({ ...definition, form })
      if (url.pathname === '/api/metadata/entities/customer') return json({ ...definition, name: 'customer' })
      if (url.pathname === '/api/metadata/records/product/p-1') return json(record)
      if (url.pathname === '/api/catalog/price-lists') return json(catalog)
      const price = /price-lists\/(l-\d)\/price$/.exec(url.pathname)
      if (price) {
        const found = prices[price[1]]
        return found ? json(found) : json({ code: 'catalog.price_not_found' }, 404)
      }
      return json({ items: [record], nextCursor: null })
    }),
  )
  return writes
}

const say = (key: keyof typeof az) => az[key]
const button = (key: keyof typeof az) => screen.getByRole('button', { name: say(key) })
// A field of the card in the window on screen: its id carries the window's key.
const input = (id: string) => document.querySelector<HTMLInputElement>(`.window-pane:not([hidden]) [id$="-${id}"]`)!
const press = (key: string, more: KeyboardEventInit = {}) => fireEvent.keyDown(window, { key, ...more })
const listed = () => screen.findByRole('button', { name: new RegExp(`${say('journal.action.create')}$`) })

const columnLabels = () =>
  [...document.querySelectorAll('.card-form fieldset')].map((column) =>
    [...column.querySelectorAll('.field')].map((field) => field.querySelector('label, span')?.textContent?.replace(' *', '')),
  )

/**
 * The shortcuts listen from a passive effect (`useShellKey`). React runs the effects of a commit that no `act` wraps a moment later,
 * on a busy machine after the heading shows, and a key pressed in between is lost. Rendering again makes React run every pending
 * effect first, so a test calls this before it presses a key.
 */
const effectsRun = (view: RenderResult, tree: React.ReactElement) => act(async () => view.rerender(tree))

async function renderCard(id?: string, entity = 'product') {
  const tree = (
    <IntlProvider locale="az" messages={az} defaultLocale="en">
      <InWindows first={id ? { type: entity as CardType, id } : undefined}>
        <EntityPage entity={entity} />
      </InWindows>
    </IntlProvider>
  )
  const view = render(tree)
  if (id) await screen.findByRole('heading', { level: 2, name: 'Alma' })
  await effectsRun(view, tree)
}

/** Unsaved work in some other open window. */
function Elsewhere() {
  useUnsavedChanges(true)
  return null
}

describe('product card (UI redesign v1)', () => {
  afterEach(() => {
    cleanup()
    resetUnsavedChanges()
    vi.unstubAllGlobals()
  })

  it('saves and stays on Ctrl+S, keeping the field the user was in', async () => {
    const writes = stub()
    await renderCard('p-1')
    expect(screen.queryByText(say('form.unsaved'))).toBeNull()

    input('name').focus()
    fireEvent.change(input('name'), { target: { value: 'Armud' } })
    expect(screen.getByText(say('form.unsaved'))).toBeTruthy()
    press('s', { code: 'KeyS', ctrlKey: true })

    await screen.findByRole('heading', { level: 2, name: 'Armud' })
    expect(writes).toEqual([
      { method: 'PUT', url: '/api/metadata/records/product/p-1', body: { version: 1, data: { code: 'A-1', name: 'Armud', kind: 'goods' } } },
    ])
    await waitFor(() => expect(document.activeElement).toBe(input('name')))
    expect(screen.queryByText(say('form.unsaved'))).toBeNull()
  })

  it('saves and returns to the list on Ctrl+Enter', async () => {
    const writes = stub()
    await renderCard('p-1')

    fireEvent.click(screen.getByRole('radio', { name: 'Xidmət' }))
    press('Enter', { ctrlKey: true })

    await listed()
    expect(writes).toHaveLength(1)
    expect(writes[0].body).toMatchObject({ data: { kind: 'service' } })
  })

  it('asks before Esc drops what was typed', async () => {
    stub()
    await renderCard('p-1')

    fireEvent.change(input('name'), { target: { value: 'Armud' } })
    press('Escape')
    fireEvent.click(within(screen.getByRole('alertdialog')).getByRole('button', { name: say('form.leave.no') }))
    expect(input('name').value).toBe('Armud')

    fireEvent.click(button('product.close'))
    fireEvent.click(within(screen.getByRole('alertdialog')).getByRole('button', { name: say('form.leave.yes') }))
    await listed()
  })

  // GH #477: every window stays mounted, so Back and Copy ask only about their own.
  it('asks nothing on Copy or Close over work another window holds', async () => {
    stub()
    const inWindow = (key: string, children: React.ReactNode) => (
      <WindowContext.Provider value={{ key, shown: true, visit: 0 }}>{children}</WindowContext.Provider>
    )
    const tree = (
      <IntlProvider locale="az" messages={az} defaultLocale="en">
        {inWindow('other', <Elsewhere />)}
        {inWindow('product', <InWindows first={{ type: 'product', id: 'p-1' }}>
          <EntityPage entity="product" />
        </InWindows>)}
      </IntlProvider>
    )
    const view = render(tree)
    await screen.findByRole('heading', { level: 2, name: 'Alma' })
    await effectsRun(view, tree)

    press('F9')
    await screen.findByRole('heading', { level: 2, name: 'Yeni məhsul' })
    expect(screen.queryByRole('alertdialog')).toBeNull()

    // The copy's window closes to the card it was copied from, and that one to the list.
    fireEvent.click(button('product.close'))
    expect(input('name').value).toBe('Alma')
    fireEvent.click(button('product.close'))
    await listed()
    expect(screen.queryByRole('alertdialog')).toBeNull()
  })

  it('copies the record on F9 with the code left empty', async () => {
    stub()
    await renderCard('p-1')

    press('F9')

    await screen.findByRole('heading', { level: 2, name: 'Yeni məhsul' })
    expect(input('code').value).toBe('')
    expect(input('name').value).toBe('Alma')
    // A new record has no copy; its price is asked for among its fields (ERPCO-936).
    expect(screen.queryByRole('button', { name: say('journal.action.copy') })).toBeNull()
    expect(await screen.findByLabelText(/^Satış qiyməti/)).toBeTruthy()
    expect(screen.queryByText(say('product.price.saveFirst'))).toBeNull()
  })

  // jsdom does no layout: what can be tested is that a rule spanning every column of the card's grid applies to the error list.
  it.each(['product', 'customer'])('puts the errors of a failed save on a row of their own above the fields, %s card (GH #818)', async (entity) => {
    stub()
    await renderCard(undefined, entity)
    fireEvent.click(await listed())
    // The product card is drawn only once the company's date has arrived.
    await waitFor(() => expect(document.querySelector('form.card-form')).not.toBeNull())

    // On a busy machine the form can be submitted before it listens; an empty one saves nothing, so it is submitted until it answers.
    const errors = await waitFor(() => {
      fireEvent.submit(document.querySelector('form.card-form')!)
      return screen.getByRole('alert')
    })
    const css = readFileSync(`${process.cwd()}/src/styles/components.css`, 'utf8').replace(/\/\*[\s\S]*?\*\//g, '')
    const fullRow = [...css.matchAll(/([^{}]+)\{([^{}]*)\}/g)]
      .filter(([, , body]) => /grid-column:\s*1\s*\/\s*-1/.test(body))
      .map(([, selector]) => selector.trim())
    expect(fullRow.filter((selector) => errors.matches(selector))).not.toEqual([])
    expect(errors.parentElement!.matches('form.card-form')).toBe(true)
    expect(errors.compareDocumentPosition(document.querySelector('.card-form fieldset')!)).toBe(Node.DOCUMENT_POSITION_FOLLOWING)
  })

  it('lays the fields out in columns, the company’s own field in the last', async () => {
    stub()
    await renderCard('p-1')

    expect(columnLabels()).toEqual([['Ad', 'Kod'], ['Növ'], ['Rəng']])
  })

  it('follows the layout the company set, its titles and order, with the rest in one more column', async () => {
    stub({ layout: [{ title: { az: 'Əsas', en: 'Main' }, fields: ['kind', 'name'] }] })
    await renderCard('p-1')

    expect(screen.getByRole('group', { name: 'Əsas' })).toBeTruthy()
    expect(columnLabels()).toEqual([['Növ', 'Ad'], ['Kod', 'Rəng']])
  })

  it('shows the price of each list that has one, with every digit the server sent', async () => {
    stub()
    await renderCard('p-1')

    const table = await screen.findByRole('table')
    const rows = within(table)
      .getAllByRole('row')
      .slice(1)
      .map((row) => [...row.children].map((cell) => cell.textContent!.replace(/\s/g, ' ')))
    expect(rows).toEqual([
      ['Topdan', '0,1234', 'USD', '05.01.2026'],
      ['Pərakəndə', '12 345 678 901 234 567,89', 'AZN', '01.02.2026'],
    ])
    expect(screen.getByRole('heading', { level: 3 }).textContent).toBe(`${say('product.prices')} (2)`)
  })

  // GH #477: the card stays mounted while the Price lists window is used.
  it('reads the prices again when its window is shown again', async () => {
    const catalog = [lists[0]]
    stub(undefined, catalog)
    const at = (visit: number) => (
      <IntlProvider locale="az" messages={az} defaultLocale="en">
        <WindowContext.Provider value={{ key: 'product', shown: true, visit }}>
          <RecordCard entity="product" id="p-1" onClose={() => {}} onCopy={() => {}} />
        </WindowContext.Provider>
      </IntlProvider>
    )
    const view = render(at(0))
    const table = await screen.findByRole('table')
    expect(within(table).getAllByRole('row')).toHaveLength(2)

    catalog.push(lists[1])
    view.rerender(at(1))

    await waitFor(() => expect(within(screen.getByRole('table')).getByRole('rowheader', { name: 'Pərakəndə' })).toBeTruthy())
  })

  it('shows a failed calendar read with a Reload that reads the date again', async () => {
    stub()
    const answers = vi.mocked(fetch).getMockImplementation()!
    let failing = true
    vi.mocked(fetch).mockImplementation(async (url, init) =>
      failing && String(url).includes('/company/calendar') ? new Response('{}', { status: 500 }) : answers(url, init),
    )
    await renderCard('p-1')

    const alert = await screen.findByRole('alert')
    expect(screen.queryByRole('table')).toBeNull()

    failing = false
    fireEvent.click(within(alert).getByRole('button', { name: say('record.reload') }))

    expect(await screen.findByRole('table')).toBeTruthy()
    expect(screen.queryByRole('alert')).toBeNull()
  })

  it('adds a price with Ins, sending it as a decimal string', async () => {
    const writes = stub()
    await renderCard('p-1')
    await screen.findByRole('table')

    press('Insert')
    const dialog = within(screen.getByRole('dialog'))
    // The default list is the one offered first.
    expect((dialog.getByRole('combobox') as HTMLSelectElement).value).toBe('l-2')
    fireEvent.change(dialog.getByRole('combobox'), { target: { value: 'l-3' } })
    fireEvent.change(dialog.getByLabelText(say('product.price.price')), { target: { value: '16,50' } })
    fireEvent.change(dialog.getByLabelText(say('product.price.from')), { target: { value: '2026-03-01' } })
    fireEvent.click(dialog.getByRole('button', { name: say('record.save') }))

    await waitFor(() => expect(screen.getByRole('table').textContent).toContain('Boş'))
    expect(writes).toEqual([
      { method: 'PUT', url: '/api/catalog/price-lists/l-3/items', body: { productId: 'p-1', unitPrice: '16.50', validFrom: '2026-03-01' } },
    ])
    expect(screen.queryByRole('dialog')).toBeNull()
  })
})
