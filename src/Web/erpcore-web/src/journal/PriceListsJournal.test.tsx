import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react'
import { IntlProvider } from 'react-intl'
import { afterEach, describe, expect, it, vi } from 'vitest'
import az from '../locales/az.json'
import { PriceListsJournal } from './CatalogJournals'

// A query by role walks the whole accessibility tree, which takes several times as long on a machine busy with other work.
vi.setConfig({ testTimeout: 15_000 })

const permissions = { current: ['catalog.read', 'catalog.write', 'catalog.prices.post'] }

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

const rows = () => Array.from(document.querySelectorAll('tbody tr')).map((row) => row.firstElementChild?.textContent)
const createButton = () => screen.queryByRole('button', { name: az['journal.action.create'] })

async function openDialog() {
  const create = await screen.findByRole('button', { name: az['journal.action.create'] })
  // Nothing is added while the list is still being read.
  await waitFor(() => expect(document.querySelector('.journal')?.getAttribute('aria-busy')).toBe('false'))
  fireEvent.click(create)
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
    permissions.current = ['catalog.read', 'catalog.write', 'catalog.prices.post']
  })

  it('shows the lists as the server sends them, with no default mark and no offer to create standard ones', async () => {
    stubServer(['Maya', 'Satış', 'Topdan'], 'Satış')
    show()

    await waitFor(() => expect(rows()).toEqual(['Maya', 'Satış', 'Topdan']))
    expect(screen.queryByText(az['journal.default'])).toBeNull()
    expect(screen.queryByRole('button', { name: /standart/i })).toBeNull()
  })

  it('offers no way to create a list without catalog.prices.post, though prices may be written', async () => {
    permissions.current = ['catalog.read', 'catalog.write']
    stubServer()
    show()

    expect(await screen.findByText(az['journal.empty.rows'])).not.toBeNull()
    expect(createButton()).toBeNull()
    expect(screen.queryByRole('button', { name: new RegExp(az['state.empty.create']) })).toBeNull()
  })

  it('keeps + Yarat off until the lists are read, and on failure says why (GH #1583)', async () => {
    let answer: (response: Response) => void = () => undefined
    vi.stubGlobal('fetch', vi.fn(() => new Promise<Response>((resolve) => (answer = resolve))))
    show()

    const create = await screen.findByRole<HTMLButtonElement>('button', { name: az['journal.action.create'] })
    expect(create.disabled).toBe(true)
    answer(json({ title: 'Broken' }, 500))

    await waitFor(() => expect(createButton()!.getAttribute('aria-disabled')).toBe('true'))
    expect(screen.queryByRole('dialog')).toBeNull()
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

    await waitFor(() => expect(rows()).toEqual(['Satış', 'Topdan', 'Aksiya']))
    expect(server.posted).toEqual([{ name: 'Aksiya', isDefault: false }])
    expect(screen.queryByRole('dialog')).toBeNull()
  })

  it('sends the default mark of a new list that takes it', async () => {
    const server = stubServer(['Satış', 'Topdan'])
    show()

    const form = await openDialog()
    fireEvent.change(form.name, { target: { value: 'Aksiya' } })
    fireEvent.click(form.isDefault)
    fireEvent.click(form.save)

    await waitFor(() => expect(rows()).toEqual(['Satış', 'Topdan', 'Aksiya']))
    expect(server.posted).toEqual([{ name: 'Aksiya', isDefault: true }])
  })

  it('makes the first list the default, with the box ticked and locked', async () => {
    const server = stubServer()
    show()
    await screen.findByText(az['journal.empty.rows'])

    const form = await openDialog()
    expect(form.isDefault.checked).toBe(true)
    expect(form.isDefault.disabled).toBe(true)
    expect(within(form.dialog).queryByText(az['priceList.form.defaultNote'])).toBeNull()
    fireEvent.change(form.name, { target: { value: 'Pərakəndə' } })
    fireEvent.click(form.save)

    await waitFor(() => expect(rows()).toEqual(['Pərakəndə']))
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
