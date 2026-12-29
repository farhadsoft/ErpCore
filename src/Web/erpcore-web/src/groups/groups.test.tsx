import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react'
import { IntlProvider } from 'react-intl'
import { afterEach, describe, expect, it, vi } from 'vitest'
import { ReferenceSelect } from '../documents/ReferenceSelect'
import az from '../locales/az.json'
import { InWindows } from '../documents/testingWindows'
import { EntityPage } from '../pages/EntityPage'
import type { Group } from './api'
import { subtreeIds, treeRows } from './tree'

const permissions = vi.hoisted(() => ({ current: ['*'] as string[] }))
vi.mock('../auth/AuthProvider', () => ({
  useAuth: () => ({ user: { userId: 'u-1', email: 'a@example.com', tenantId: 't-groups', permissions: permissions.current } }),
}))

const PATH = '/api/catalog/product-groups'
const PARTY_PATH = '/api/parties/groups'

// The server's order: by name.
const groups: Group[] = [
  { id: 'g-drinks', parentId: null, name: 'Drinks', version: 2 },
  { id: 'g-food', parentId: null, name: 'Food', version: 1 },
  { id: 'g-soft', parentId: 'g-drinks', name: 'Soft', version: 4 },
]

const definition = {
  name: 'product',
  label: { en: 'Product' },
  fields: [
    { name: 'code', type: 'string', label: { en: 'Code' }, required: true, filterable: true },
    { name: 'article', type: 'string', label: { en: 'Article' }, filterable: true },
    { name: 'group', type: 'string', label: { en: 'Group' }, filterable: true, hidden: true },
    { name: 'name', type: 'string', label: { en: 'Name' }, filterable: true },
  ],
  form: { layout: [{ fields: ['code', 'article', 'name'] }] },
}

const record = { id: 'p-1', version: 3, data: { code: 'A-1', article: 'ART-1', name: 'Cola', group: 'g-soft' } }

const json = (body: unknown, status = 200) =>
  new Response(JSON.stringify(body), { status, headers: { 'Content-Type': 'application/json' } })

type Call = { method: string; path: string; where: unknown; q: string | null; cursor: string | null; body: unknown }

function stub(refusals: Record<string, () => Response> = {}, tree: Group[] = groups, entity = 'product') {
  const groupsPath = entity === 'product' ? PATH : PARTY_PATH
  const records = `/api/metadata/records/${entity}`
  const calls: Call[] = []
  vi.stubGlobal(
    'fetch',
    vi.fn(async (input: RequestInfo | URL, init?: RequestInit) => {
      const url = new URL(String(input), 'http://localhost')
      const method = init?.method ?? 'GET'
      const where = url.searchParams.get('where')
      calls.push({
        method,
        path: url.pathname,
        where: where && JSON.parse(where),
        q: url.searchParams.get('q'),
        cursor: url.searchParams.get('cursor'),
        body: init?.body ? JSON.parse(String(init.body)) : undefined,
      })
      const refusal = refusals[`${method} ${url.pathname}`]
      if (refusal) return refusal()
      if (url.pathname === groupsPath && method === 'GET') return json(tree)
      if (method === 'DELETE') return new Response(null, { status: 204 })
      if (url.pathname === `/api/metadata/entities/${entity}`) return json({ ...definition, name: entity })
      if (url.pathname === `${records}/p-1`) return json({ ...record, version: method === 'PUT' ? 4 : 3 })
      if (url.pathname === records && method === 'GET') return json({ items: [record], nextCursor: null })
      // A create answers with the stored record, as the server does: the product card stays open on it.
      if (url.pathname === records && method === 'POST') return json(record)
      return json({})
    }),
  )
  return calls
}

const text = az as Record<string, string>

function wrap(node: React.ReactNode) {
  render(
    <IntlProvider locale="az" messages={az} defaultLocale="en">
      <InWindows>{node}</InWindows>
    </IntlProvider>,
  )
}

const writes = (calls: Call[]) =>
  calls.filter((call) => call.method !== 'GET').map(({ method, path, body }) => ({ method, path, body }))
const lists = (calls: Call[], entity = 'product') =>
  calls.filter((call) => call.path === `/api/metadata/records/${entity}` && call.method === 'GET')
const button = (name: string) => screen.getByRole('button', { name })
/** A write button of the panel, there once the server has said the user may use it. */
const action = (name: string) => screen.findByRole('button', { name })
const node = async (name: string) => within(await screen.findByRole('list', { name: text['groups.title'] })).findByRole('button', { name })
const group = (value: string) => ({ field: 'group', op: 'eq', value })

afterEach(() => {
  permissions.current = ['*']
  cleanup()
  vi.unstubAllGlobals()
})

describe('the tree', () => {
  it('lists every group before its subgroups and knows what is below one', () => {
    expect(treeRows(groups).map((row) => [row.path, row.depth])).toEqual([
      ['Drinks', 0],
      ['Drinks / Soft', 1],
      ['Food', 0],
    ])
    expect(subtreeIds(groups, 'g-drinks')).toEqual(new Set(['g-drinks', 'g-soft']))
    expect(subtreeIds(groups, 'g-food')).toEqual(new Set(['g-food']))
  })
})

describe('the product list browsed by group', () => {
  it('filters by the chosen group together with the search, and All takes the filter off', async () => {
    const calls = stub()
    wrap(<EntityPage entity="product" />)

    fireEvent.click(await node('Drinks'))
    await waitFor(() => expect(lists(calls).at(-1)?.where).toEqual([group('g-drinks')]))
    expect((await node('Drinks')).getAttribute('aria-current')).toBe('true')

    fireEvent.change(screen.getByRole('searchbox'), { target: { value: 'col' } })
    await waitFor(() => expect(lists(calls).at(-1)).toMatchObject({ q: 'col', where: [group('g-drinks')] }))

    fireEvent.click(await node(text['groups.all']))
    await waitFor(() => expect(lists(calls).at(-1)).toMatchObject({ q: 'col', where: null }))
  })

  it('starts at the first page when another group is chosen', async () => {
    const calls = stub({ 'GET /api/metadata/records/product': () => json({ items: [record], nextCursor: 'c-2' }) })
    wrap(<EntityPage entity="product" />)
    await screen.findByText('A-1')
    fireEvent.click(button(text['records.pager.next']))
    await waitFor(() => expect(lists(calls).at(-1)?.cursor).toBe('c-2'))

    fireEvent.click(await node('Drinks'))

    await waitFor(() => expect(lists(calls).at(-1)).toMatchObject({ where: [group('g-drinks')] }))
    expect(lists(calls).filter((call) => call.where !== null).map((call) => call.cursor)).toEqual([null])
  })

  it('keeps the group when the search is narrowed to one column', async () => {
    const calls = stub()
    wrap(<EntityPage entity="product" />)
    fireEvent.click(await node('Drinks'))

    fireEvent.change(screen.getByLabelText(text['records.search.field']), { target: { value: 'article' } })
    fireEvent.change(screen.getByRole('searchbox'), { target: { value: 'art' } })

    await waitFor(() =>
      expect(lists(calls).at(-1)?.where).toEqual([{ field: 'article', op: 'contains', value: 'art' }, group('g-drinks')]),
    )
  })

  it('says below the tree which buttons wait for a group, and on a tap (GH #820)', async () => {
    stub()
    wrap(<EntityPage entity="product" />)
    await node('Drinks')
    const line = () => document.querySelector('.group-panel .off-reasons')?.textContent ?? null
    const names = [text['groups.rename'], text['groups.move'], text['groups.delete']]
    await waitFor(() => expect(line()).toBe(`${text['groups.chooseFirst'].replace(/\.$/, '')}: ${names.join(', ')}.`))
    // Below the tree, so nothing above the tree moves when a group is chosen.
    const list = screen.getByRole('list', { name: text['groups.title'] })
    expect(list.compareDocumentPosition(document.querySelector('.group-panel .off-reasons')!) & Node.DOCUMENT_POSITION_FOLLOWING).toBeTruthy()

    fireEvent.click(button(text['groups.move']))
    expect(document.querySelector('.off-bubble')?.textContent).toBe(text['groups.chooseFirst'])
    expect(screen.queryByRole('dialog')).toBeNull()

    fireEvent.click(await node('Drinks'))
    await waitFor(() => expect(line()).toBeNull())
    expect(button(text['groups.move']).getAttribute('aria-disabled')).toBeNull()
  })

  it('moves along the tree with the arrow keys', async () => {
    stub()
    wrap(<EntityPage entity="product" />)
    const all = await node(text['groups.all'])
    await node('Drinks')

    all.focus()
    fireEvent.keyDown(all, { key: 'ArrowDown' })

    expect(document.activeElement).toBe(await node('Drinks'))
  })

  it('creates under the chosen group and renames with the version it read', async () => {
    const calls = stub()
    wrap(<EntityPage entity="product" />)
    fireEvent.click(await node('Drinks'))

    fireEvent.click(await action(text['groups.create']))
    fireEvent.change(screen.getByLabelText(text['groups.name']), { target: { value: 'Juice' } })
    fireEvent.click(button(text['record.save']))
    await waitFor(() => expect(writes(calls)).toHaveLength(1))
    await waitFor(() => expect(screen.queryByLabelText(text['groups.name'])).toBeNull())

    fireEvent.click(button(text['groups.rename']))
    fireEvent.change(screen.getByLabelText(text['groups.name']), { target: { value: 'Beverages' } })
    fireEvent.click(button(text['record.save']))

    await waitFor(() => expect(writes(calls)).toHaveLength(2))
    expect(writes(calls)).toEqual([
      { method: 'POST', path: PATH, body: { name: 'Juice', parentId: 'g-drinks' } },
      { method: 'PUT', path: `${PATH}/g-drinks`, body: { name: 'Beverages', version: 2 } },
    ])
  })

  it('moves a group to the top, offering no place inside its own subtree', async () => {
    const calls = stub()
    wrap(<EntityPage entity="product" />)
    fireEvent.click(await node('Drinks'))

    fireEvent.click(await action(text['groups.move']))
    const dialog = await screen.findByRole('dialog')
    await within(dialog).findByText('Food')
    expect(within(dialog).queryByText('Drinks / Soft')).toBeNull()
    expect(within(dialog).queryByText('Drinks')).toBeNull()

    fireEvent.doubleClick(within(dialog).getByText(text['groups.top']))

    await waitFor(() =>
      expect(writes(calls)).toEqual([{ method: 'POST', path: `${PATH}/g-drinks/move`, body: { parentId: null, version: 2 } }]),
    )
  })

  it('asks before deleting, then shows the parent', async () => {
    const calls = stub()
    wrap(<EntityPage entity="product" />)
    fireEvent.click(await node('Soft'))

    fireEvent.click(await action(text['groups.delete']))
    expect(writes(calls)).toEqual([])
    const dialog = await screen.findByRole('alertdialog')
    fireEvent.click(within(dialog).getByRole('button', { name: text['groups.delete'] }))

    await waitFor(() => expect(writes(calls)).toEqual([{ method: 'DELETE', path: `${PATH}/g-soft`, body: undefined }]))
    await waitFor(async () => expect((await node('Drinks')).getAttribute('aria-current')).toBe('true'))
  })

  it.each([
    ['group_not_empty', 409],
    ['group_cycle', 422],
    ['group_too_deep', 422],
    ['group_stale', 409],
  ])('says in the reader’s language why %s refused', async (code, status) => {
    stub({ [`DELETE ${PATH}/g-food`]: () => json({ title: 'Server words', code: `catalog.${code}` }, status) })
    wrap(<EntityPage entity="product" />)
    fireEvent.click(await node('Food'))
    fireEvent.click(await action(text['groups.delete']))
    fireEvent.click(within(await screen.findByRole('alertdialog')).getByRole('button', { name: text['groups.delete'] }))

    expect((await screen.findByRole('alert')).textContent).toBe(text[`record.refusal.catalog.${code}`])
  })

  it('drops a refusal and an open name form when another group is chosen', async () => {
    stub({ [`DELETE ${PATH}/g-food`]: () => json({ title: 'Server words', code: 'catalog.group_not_empty' }, 409) })
    wrap(<EntityPage entity="product" />)
    fireEvent.click(await node('Food'))
    fireEvent.click(await action(text['groups.delete']))
    fireEvent.click(within(await screen.findByRole('alertdialog')).getByRole('button', { name: text['groups.delete'] }))
    await screen.findByRole('alert')

    fireEvent.click(await node('Drinks'))
    expect(screen.queryByRole('alert')).toBeNull()

    fireEvent.click(await action(text['groups.rename']))
    fireEvent.click(await node('Food'))
    expect(screen.queryByLabelText(text['groups.name'])).toBeNull()
  })
})

describe.each([
  ['product', PATH],
  ['customer', PARTY_PATH],
  ['supplier', PARTY_PATH],
])('the write buttons beside the %s list', (entity) => {
  const actions = () =>
    (['create', 'rename', 'move', 'delete'] as const).filter((key) => screen.queryByRole('button', { name: text[`groups.${key}`] }))

  const write = entity === 'product' ? 'catalog.write' : 'parties.write'
  const other = entity === 'product' ? 'parties.write' : 'catalog.write'

  it.each([['*', ['*']], [`${write} alone`, [write]]])('are offered when the session permissions are %s, with no request to ask', async (_, granted) => {
    permissions.current = granted
    const calls = stub({}, groups, entity)
    wrap(<EntityPage entity={entity} />)

    await action(text['groups.create'])

    expect(actions()).toEqual(['create', 'rename', 'move', 'delete'])
    expect(calls.filter((call) => call.method !== 'GET')).toEqual([])
  })

  it.each([
    ['the list is empty', []],
    [`it holds only ${other} and the read permissions`, [other, 'catalog.read', 'parties.read']],
  ])('are not there when %s, and nothing is asked of the host', async (_, granted) => {
    permissions.current = granted
    const calls = stub({}, groups, entity)
    wrap(<EntityPage entity={entity} />)

    await node('Drinks')

    expect(actions()).toEqual([])
    expect(calls.filter((call) => call.method !== 'GET')).toEqual([])
  })
})

describe('the product form', () => {
  async function openProduct(calls: Call[]) {
    fireEvent.doubleClick((await screen.findByText('A-1')).closest('tr')!)
    await waitFor(() => expect(calls.some((call) => call.path.endsWith('/p-1'))).toBe(true))
    return (await screen.findByLabelText('Group')) as HTMLSelectElement
  }

  const save = () => fireEvent.click(button(text['record.save']))

  it('shows the product’s group and sends the one chosen', async () => {
    const calls = stub()
    wrap(<EntityPage entity="product" />)
    const select = await openProduct(calls)
    expect(select.value).toBe('g-soft')

    fireEvent.change(select, { target: { value: 'g-food' } })
    save()

    await waitFor(() => expect(writes(calls)).toHaveLength(1))
    expect(writes(calls)[0].body).toEqual({ version: 3, data: { code: 'A-1', article: 'ART-1', name: 'Cola', group: 'g-food' } })
  })

  it('takes the product out of its group apart, because the record form cannot send a null group', async () => {
    const calls = stub()
    wrap(<EntityPage entity="product" />)
    const select = await openProduct(calls)

    fireEvent.change(select, { target: { value: '' } })
    save()

    await waitFor(() => expect(writes(calls)).toHaveLength(2))
    expect(writes(calls)[1]).toEqual({ method: 'POST', path: `${PATH}/assign`, body: { productIds: ['p-1'], groupId: null } })
  })

  it('saves again with the new version after the group could not be cleared', async () => {
    const calls = stub({ [`POST ${PATH}/assign`]: () => json({ title: 'Forbidden' }, 403) })
    wrap(<EntityPage entity="product" />)
    const select = await openProduct(calls)
    fireEvent.change(select, { target: { value: '' } })
    save()
    // By its words: the price block beside it can have an alert of its own.
    await screen.findByText('Forbidden')

    // A second save is ignored until the first one is over.
    await waitFor(() => expect((button(text['record.save']) as HTMLButtonElement).disabled).toBe(false))
    save()

    await waitFor(() => expect(writes(calls).filter((call) => call.method === 'PUT')).toHaveLength(2))
    expect(writes(calls).filter((call) => call.method === 'PUT')[1].body).toMatchObject({ version: 4 })
  })

  it('leaves the group alone when the tree could not be read', async () => {
    const calls = stub({ [`GET ${PATH}`]: () => json({ title: 'Forbidden' }, 403) })
    wrap(<EntityPage entity="product" />)
    fireEvent.doubleClick((await screen.findByText('A-1')).closest('tr')!)
    await screen.findByDisplayValue('ART-1')
    expect(screen.queryByLabelText('Group')).toBeNull()

    save()

    await waitFor(() => expect(writes(calls)).toHaveLength(1))
    expect(writes(calls)[0].path).toBe('/api/metadata/records/product/p-1')
  })

  it('keeps the group on a copy', async () => {
    const calls = stub()
    wrap(<EntityPage entity="product" />)
    fireEvent.click((await screen.findByText('A-1')).closest('tr')!)
    fireEvent.click(screen.getByRole('button', { name: new RegExp(`${text['journal.action.copy']}$`) }))

    expect(((await screen.findByLabelText('Group')) as HTMLSelectElement).value).toBe('g-soft')
    fireEvent.change(screen.getByLabelText(/^Code/), { target: { value: 'A-2' } })
    fireEvent.click(button(text['record.save']))

    await waitFor(() => expect(writes(calls)).toHaveLength(1))
    expect(writes(calls)[0]).toMatchObject({ method: 'POST', body: { data: { code: 'A-2', group: 'g-soft' } } })
  })

  it('starts a new product in the group being browsed', async () => {
    stub()
    wrap(<EntityPage entity="product" />)
    fireEvent.click(await node('Food'))

    fireEvent.click(screen.getByRole('button', { name: new RegExp(`${text['journal.action.create'].replace('+', '\\+')}$`) }))

    expect(((await screen.findByLabelText('Group')) as HTMLSelectElement).value).toBe('g-food')
  })
})

describe('the product picker', () => {
  it('browses by group in the selection window, together with the search', async () => {
    const calls = stub()
    wrap(<ReferenceSelect entity="product" ariaLabel="Product" value="" label="" onChange={() => undefined} />)
    fireEvent.click(button(text['select.open'].replace('{field}', 'Product')))
    const dialog = await screen.findByRole('dialog')

    fireEvent.click(await within(dialog).findByRole('button', { name: 'Soft' }))
    await waitFor(() => expect(lists(calls).at(-1)?.where).toEqual([group('g-soft')]))

    fireEvent.change(within(dialog).getByLabelText(text['select.search']), { target: { value: 'col' } })
    await waitFor(() => expect(lists(calls).at(-1)).toMatchObject({ q: 'col', where: [group('g-soft')] }))
  })

  it('shows no tree to a company without groups', async () => {
    const calls = stub({}, [])
    wrap(<ReferenceSelect entity="product" ariaLabel="Product" value="" label="" onChange={() => undefined} />)
    fireEvent.click(button(text['select.open'].replace('{field}', 'Product')))
    const dialog = await screen.findByRole('dialog')
    await within(dialog).findByText('ART-1')

    expect(calls.some((call) => call.path === PATH)).toBe(true)
    expect(within(dialog).queryByRole('list')).toBeNull()
  })
})

describe.each(['customer', 'supplier'])('the %s list and picker', (entity) => {
  it('filters by a group of the one tree both lists share', async () => {
    const calls = stub({}, groups, entity)
    wrap(<EntityPage entity={entity} />)

    fireEvent.click(await node('Drinks'))

    await waitFor(() => expect(lists(calls, entity).at(-1)?.where).toEqual([group('g-drinks')]))
    expect(calls.some((call) => call.path === PARTY_PATH)).toBe(true)
  })

  it('keeps the group on a copy', async () => {
    const calls = stub({}, groups, entity)
    wrap(<EntityPage entity={entity} />)
    fireEvent.click((await screen.findByText('A-1')).closest('tr')!)
    fireEvent.click(screen.getByRole('button', { name: new RegExp(`${text['journal.action.copy']}$`) }))

    expect(((await screen.findByLabelText('Group')) as HTMLSelectElement).value).toBe('g-soft')
    fireEvent.change(screen.getByLabelText(/^Code/), { target: { value: 'A-2' } })
    fireEvent.click(button(text['record.save']))

    await waitFor(() => expect(writes(calls)).toHaveLength(1))
    expect(writes(calls)[0]).toMatchObject({ method: 'POST', body: { data: { code: 'A-2', group: 'g-soft' } } })
  })

  it('takes a party out of its group through the parties route', async () => {
    const calls = stub({}, groups, entity)
    wrap(<EntityPage entity={entity} />)
    fireEvent.doubleClick((await screen.findByText('A-1')).closest('tr')!)
    const select = (await screen.findByLabelText('Group')) as HTMLSelectElement

    fireEvent.change(select, { target: { value: '' } })
    fireEvent.click(button(text['record.save']))

    await waitFor(() => expect(writes(calls)).toHaveLength(2))
    expect(writes(calls)[1]).toEqual({ method: 'POST', path: `${PARTY_PATH}/assign`, body: { partyIds: ['p-1'], groupId: null } })
  })

  it('says in the reader’s language why a delete refused', async () => {
    stub({ [`DELETE ${PARTY_PATH}/g-food`]: () => json({ title: 'Server words', code: 'parties.group_not_empty' }, 409) }, groups, entity)
    wrap(<EntityPage entity={entity} />)
    fireEvent.click(await node('Food'))
    fireEvent.click(await action(text['groups.delete']))
    fireEvent.click(within(await screen.findByRole('alertdialog')).getByRole('button', { name: text['groups.delete'] }))

    expect((await screen.findByRole('alert')).textContent).toBe(text['record.refusal.parties.group_not_empty'])
  })

  it('browses by group in the selection window', async () => {
    const calls = stub({}, groups, entity)
    wrap(<ReferenceSelect entity={entity} ariaLabel="Party" value="" label="" onChange={() => undefined} />)
    fireEvent.click(button(text['select.open'].replace('{field}', 'Party')))

    fireEvent.click(await within(await screen.findByRole('dialog')).findByRole('button', { name: 'Soft' }))

    await waitFor(() => expect(lists(calls, entity).at(-1)?.where).toEqual([group('g-soft')]))
  })
})

describe('the group panel on a phone (GH #1005)', () => {
  afterEach(() => {
    cleanup()
    vi.unstubAllGlobals()
  })

  const narrow = () =>
    vi.stubGlobal('matchMedia', () => ({ matches: true, addEventListener: () => {}, removeEventListener: () => {} }))

  it('starts folded under its title, opens to the tree and the writes, and names the chosen group', async () => {
    narrow()
    stub()
    wrap(<EntityPage entity="product" />)
    const fold = await screen.findByRole('button', { name: 'Qruplar Hamısı' })
    expect(fold.getAttribute('aria-expanded')).toBe('false')
    expect(screen.queryByRole('list', { name: 'Qruplar' })).toBeNull()
    expect(screen.queryByRole('button', { name: text['groups.create'] })).toBeNull()

    fireEvent.click(fold)
    expect(fold.getAttribute('aria-expanded')).toBe('true')
    expect(screen.getByRole('button', { name: text['groups.create'] })).toBeTruthy()
    const tree = await screen.findByRole('list', { name: 'Qruplar' })
    fireEvent.click(await within(tree).findByRole('button', { name: 'Food' }))
    fireEvent.click(fold)
    expect(screen.getByRole('button', { name: 'Qruplar Food' }).getAttribute('aria-expanded')).toBe('false')
    expect(screen.queryByRole('list', { name: 'Qruplar' })).toBeNull()
  })

  it('stays open and has no fold button on a wide screen', async () => {
    stub()
    wrap(<EntityPage entity="product" />)
    const tree = await screen.findByRole('list', { name: 'Qruplar' })
    await within(tree).findByRole('button', { name: 'Food' })
    expect(document.querySelector('.group-fold')).toBeNull()
  })
})

