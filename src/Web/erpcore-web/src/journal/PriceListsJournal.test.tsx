import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react'
import { IntlProvider } from 'react-intl'
import { afterEach, describe, expect, it, vi } from 'vitest'
import az from '../locales/az.json'
import { PriceListsJournal } from './CatalogJournals'

// A query by role walks the whole accessibility tree, which takes several times as long on a machine busy with other work.
vi.setConfig({ testTimeout: 15_000 })

const permissions = { current: ['catalog.read', 'catalog.write'] }

vi.mock('../auth/AuthProvider', () => ({
  useAuth: () => ({ user: { userId: 'u-1', email: 'a@example.com', tenantId: 't-1', permissions: permissions.current } }),
}))

type List = { id: string; name: string; isDefault: boolean; currency: string }

const json = (body: unknown, status = 200) =>
  new Response(JSON.stringify(body), { status, headers: { 'Content-Type': 'application/json' } })

/** The price-list routes over an array, as the server keeps them: a new default takes the mark off the old one. */
function stubServer(names: ReadonlyArray<string> = [], defaultName = names[0]) {
  const lists: List[] = names.map((name, n) => ({ id: `l-${n}`, name, isDefault: name === defaultName, currency: 'AZN' }))
  const posted: { name: string; isDefault: boolean }[] = []
  /** Called before a POST is answered: a response refuses it, a promise holds it. */
  type Before = (name: string) => Response | Promise<void> | undefined
  const before: Before = () => undefined
  const server = { lists, posted, before }
  vi.stubGlobal(
    'fetch',
    vi.fn(async (input: RequestInfo | URL, init?: RequestInit) => {
      const url = new URL(String(input), 'http://localhost')
      if (url.pathname !== '/api/catalog/price-lists') return json({}, 404)
      if ((init?.method ?? 'GET') === 'GET') return json(lists)
      const body = JSON.parse(String(init?.body)) as { name: string; isDefault: boolean }
      posted.push(body)
      const answer = server.before(body.name)
      if (answer instanceof Response) return answer
      await answer
      if (body.isDefault) for (const list of lists) list.isDefault = false
      const list = { id: `l-${lists.length}`, ...body, currency: 'AZN' }
      lists.push(list)
      return json(list, 201)
    }),
  )
  return server
}

function show() {
  render(
    <IntlProvider locale="az" messages={az} defaultLocale="en">
      <PriceListsJournal />
    </IntlProvider>,
  )
}

const STANDARD = 'Standart qiymət siyahılarını yarat'
const rows = () => Array.from(document.querySelectorAll('tbody tr')).map((row) => row.firstElementChild?.textContent)
const standardButton = () => screen.queryByRole('button', { name: STANDARD })
const createButton = () => screen.queryByRole('button', { name: az['journal.action.create'] })

async function openDialog() {
  fireEvent.click(await screen.findByRole('button', { name: az['journal.action.create'] }))
  const dialog = screen.getByRole('dialog')
  return {
    dialog,
    name: within(dialog).getByRole<HTMLInputElement>('textbox'),
    isDefault: within(dialog).getByRole<HTMLInputElement>('checkbox'),
    save: within(dialog).getByRole<HTMLButtonElement>('button', { name: az['record.save'] }),
  }
}

describe('creating price lists on screen (GH #775 PR A)', () => {
  afterEach(() => {
    cleanup()
    vi.unstubAllGlobals()
    permissions.current = ['catalog.read', 'catalog.write']
  })

  it('creates exactly Satış and Topdan from the empty journal, only Satış the default', async () => {
    const server = stubServer()
    show()

    fireEvent.click(await screen.findByRole('button', { name: STANDARD }))

    await waitFor(() => expect(rows()).toEqual(['SatışƏsas', 'Topdan']))
    expect(server.posted).toEqual([
      { name: 'Satış', isDefault: true },
      { name: 'Topdan', isDefault: false },
    ])
    expect(standardButton()).toBeNull()
    expect(screen.queryByRole('button', { name: new RegExp(az['state.empty.create']) })).toBeNull()
  })

  it('creates nothing on a second click while the first is still running', async () => {
    let release = () => {}
    const held = new Promise<void>((resolve) => (release = resolve))
    const server = stubServer()
    server.before = () => held
    show()

    const button = await screen.findByRole('button', { name: STANDARD })
    fireEvent.click(button)
    fireEvent.click(button)
    await waitFor(() => expect(server.posted).toHaveLength(1))
    fireEvent.click(button)
    release()

    await waitFor(() => expect(rows()).toEqual(['SatışƏsas', 'Topdan']))
    expect(server.posted).toHaveLength(2)
  })

  it('keeps the first list when the second fails, and then creates only the missing one', async () => {
    const server = stubServer()
    server.before = (name) => (name === 'Topdan' ? json({ title: 'Server dayandı', status: 500 }, 500) : undefined)
    show()

    fireEvent.click(await screen.findByRole('button', { name: STANDARD }))

    expect((await screen.findByRole('alert')).textContent).toContain(az['problem.generic'])
    await waitFor(() => expect(rows()).toEqual(['SatışƏsas']))
    expect(screen.getByText('Yaradılacaq: Topdan')).not.toBeNull()

    server.before = () => undefined
    server.posted.length = 0
    fireEvent.click(await screen.findByRole('button', { name: STANDARD }))

    await waitFor(() => expect(rows()).toEqual(['SatışƏsas', 'Topdan']))
    expect(server.posted).toEqual([{ name: 'Topdan', isDefault: false }])
    expect(screen.queryByRole('alert')).toBeNull()
  })

  it.each([
    ['both standard lists exist', ['Satış', 'Topdan']],
    ['the company has a list of its own', ['Pərakəndə']],
  ])('does not offer the standard lists when %s', async (_why, names) => {
    stubServer(names)
    show()

    await waitFor(() => expect(rows()).toHaveLength(names.length))
    expect(standardButton()).toBeNull()
  })

  it('offers no way to create a list without catalog.write', async () => {
    permissions.current = ['catalog.read']
    stubServer()
    show()

    expect(await screen.findByText(az['journal.empty.rows'])).not.toBeNull()
    expect(createButton()).toBeNull()
    expect(standardButton()).toBeNull()
    expect(screen.queryByRole('button', { name: new RegExp(az['state.empty.create']) })).toBeNull()
  })

  it('adds another list with an empty name and the default off, and shows it', async () => {
    const server = stubServer(['Satış', 'Topdan'])
    show()

    const form = await openDialog()
    expect(form.name.value).toBe('')
    expect(form.isDefault.checked).toBe(false)
    expect(form.isDefault.disabled).toBe(false)
    expect(within(form.dialog).getByText(az['priceList.form.defaultNote'])).not.toBeNull()
    fireEvent.change(form.name, { target: { value: '  Aksiya  ' } })
    fireEvent.click(form.save)

    await waitFor(() => expect(rows()).toEqual(['SatışƏsas', 'Topdan', 'Aksiya']))
    expect(server.posted).toEqual([{ name: 'Aksiya', isDefault: false }])
    expect(screen.queryByRole('dialog')).toBeNull()
  })

  it('moves the default mark to a new list that takes it', async () => {
    const server = stubServer(['Satış', 'Topdan'])
    show()

    const form = await openDialog()
    fireEvent.change(form.name, { target: { value: 'Aksiya' } })
    fireEvent.click(form.isDefault)
    fireEvent.click(form.save)

    await waitFor(() => expect(rows()).toEqual(['Satış', 'Topdan', 'AksiyaƏsas']))
    expect(server.posted).toEqual([{ name: 'Aksiya', isDefault: true }])
  })

  it('makes the first list the default, with the box ticked and locked', async () => {
    const server = stubServer()
    show()
    await screen.findByRole('button', { name: STANDARD })

    const form = await openDialog()
    expect(form.isDefault.checked).toBe(true)
    expect(form.isDefault.disabled).toBe(true)
    expect(within(form.dialog).queryByText(az['priceList.form.defaultNote'])).toBeNull()
    fireEvent.change(form.name, { target: { value: 'Pərakəndə' } })
    fireEvent.click(form.save)

    await waitFor(() => expect(rows()).toEqual(['PərakəndəƏsas']))
    expect(server.posted).toEqual([{ name: 'Pərakəndə', isDefault: true }])
  })

  it('sends one request for two submits while the first is pending', async () => {
    let release = () => {}
    const held = new Promise<void>((resolve) => (release = resolve))
    const server = stubServer(['Satış', 'Topdan'])
    server.before = () => held
    show()

    const form = await openDialog()
    fireEvent.change(form.name, { target: { value: 'Aksiya' } })
    fireEvent.submit(form.name.closest('form')!)
    fireEvent.submit(form.name.closest('form')!)
    expect(form.save.disabled).toBe(true)
    release()

    await waitFor(() => expect(rows()).toHaveLength(3))
    expect(server.posted).toHaveLength(1)
  })

  it('says in the app language that a name of spaces only is refused', async () => {
    const server = stubServer(['Satış', 'Topdan'])
    server.before = (name) =>
      name === ''
        ? json({ title: 'A price list name is 1 to 100 characters.', status: 400, code: 'catalog.price_list_invalid' }, 400)
        : undefined
    show()

    const form = await openDialog()
    fireEvent.change(form.name, { target: { value: '   ' } })
    fireEvent.click(form.save)

    const said = (await within(form.dialog).findByRole('alert')).textContent
    expect(said).toContain(az['record.refusal.catalog.price_list_invalid'])
    expect(said).not.toContain('A price list name')
  })

  it('keeps the dialog and the typed values when the server refuses', async () => {
    const server = stubServer(['Satış', 'Topdan'])
    server.before = () => json({ title: 'Ad düzgün deyil', status: 400, code: 'catalog.name_invalid' }, 400)
    show()

    const form = await openDialog()
    fireEvent.change(form.name, { target: { value: 'Aksiya' } })
    fireEvent.click(form.isDefault)
    fireEvent.click(form.save)

    expect((await within(form.dialog).findByRole('alert')).textContent).not.toBe('')
    expect(screen.getByRole('dialog')).toBe(form.dialog)
    expect(form.name.value).toBe('Aksiya')
    expect(form.isDefault.checked).toBe(true)
    expect(form.save.disabled).toBe(false)
  })
})
