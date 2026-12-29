import { act, cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react'
import { IntlProvider } from 'react-intl'
import { afterEach, describe, expect, it, vi } from 'vitest'
import az from '../locales/az.json'
import { InWindows } from '../documents/testingWindows'
import { LocaleProvider } from '../i18n/LocaleProvider'
import en from '../locales/en.json'
import { EntityPage } from '../pages/EntityPage'
import { ProductsTab } from '../settings/ProductsTab'
import { resetUnsavedChanges } from '../unsaved'
import { useArticleCheck } from './useArticleCheck'

/* Decision 188: a second product with the same article is never saved without a word. */

let permissions: string[] = ['*']
vi.mock('../auth/AuthProvider', () => ({
  useAuth: () => ({ user: { userId: 'u-1', email: 'a@example.com', tenantId: 't-a', permissions } }),
}))

const json = (body: unknown, status = 200) =>
  new Response(JSON.stringify(body), { status, headers: { 'Content-Type': 'application/json' } })

const definition = {
  name: 'product',
  label: { en: 'Product', az: 'Məhsul' },
  fields: [
    { name: 'code', type: 'string', label: { en: 'Code', az: 'Kod' } },
    { name: 'name', type: 'string', label: { en: 'Name', az: 'Ad' } },
    { name: 'article', type: 'string', label: { en: 'Article', az: 'Artikul' } },
  ],
}

const records: Record<string, Record<string, unknown>> = {
  'p-1': { code: 'A-1', name: 'Alma', article: 'AB-1' },
  'p-2': { code: 'A-2', name: 'Armud', article: 'ZZ-9' },
}

const taken = [{ id: 'p-2', code: 'A-2', name: 'Armud', markedForDeletion: false }]

type Answer = { uniqueArticle: boolean; total: number; products: typeof taken }

function serve(same: Partial<Answer> = {}, refusal?: object, held?: Promise<void>) {
  const writes: { method: string; path: string; data: Record<string, unknown> }[] = []
  const asked: string[] = []
  vi.stubGlobal(
    'fetch',
    vi.fn(async (input: RequestInfo | URL, init?: RequestInit) => {
      const url = new URL(String(input), 'http://localhost')
      const method = init?.method ?? 'GET'
      if (url.pathname.endsWith('/company/calendar')) return json({ timeZone: 'Asia/Baku', today: '2026-03-01' })
      if (url.pathname === '/api/catalog/products/same-article') {
        asked.push(url.search)
        await held
        const free = url.searchParams.get('article') === 'FREE'
        return json({ uniqueArticle: false, total: free ? 0 : 1, products: free ? [] : taken, ...(free ? {} : same) })
      }
      if (url.pathname === '/api/catalog/product-groups/assign') return json({ code: 'catalog.group_assignment_invalid' }, 400)
      if (method !== 'GET') {
        const { data } = JSON.parse(String(init?.body)) as { data: Record<string, unknown> }
        writes.push({ method, path: url.pathname, data })
        if (refusal) return json({ title: 'Refused', ...refusal }, 409)
        return json({ id: 'p-1', version: 2, data })
      }
      if (url.pathname === '/api/metadata/entities/product') return json(definition)
      const record = /records\/product\/(p-\d)$/.exec(url.pathname)
      if (record) return json({ id: record[1], version: 1, data: records[record[1]] })
      if (url.pathname.startsWith('/api/metadata/records/')) return json({ items: [], nextCursor: null })
      return json([])
    }),
  )
  return { writes, asked }
}

const input = (id: string) => document.querySelector<HTMLInputElement>(`.window-pane:not([hidden]) [id$="-${id}"]`)!
const press = (key: string, more: KeyboardEventInit = {}) => fireEvent.keyDown(window, { key, ...more })
const save = () => press('s', { code: 'KeyS', ctrlKey: true })
const type = (value: string) => fireEvent.change(input('article'), { target: { value } })
const link = () => screen.findByRole('button', { name: 'A-2, Armud' })

async function openCard() {
  const tree = (
    <IntlProvider locale="az" messages={az} defaultLocale="en">
      <InWindows first={{ type: 'product', id: 'p-1' }}>
        <EntityPage entity="product" />
      </InWindows>
    </IntlProvider>
  )
  const view = render(tree)
  await screen.findByRole('heading', { level: 2, name: 'Alma' })
  // The shortcuts listen from a passive effect: render again so it has run before a key is pressed.
  await act(async () => view.rerender(tree))
}

describe('the article on the product card', () => {
  afterEach(() => {
    cleanup()
    resetUnsavedChanges()
    vi.unstubAllGlobals()
    permissions = ['*']
  })

  it('names who has it when the field is left, and forgets it when it is typed over', async () => {
    const { asked, writes } = serve({ total: 5, products: [{ ...taken[0], markedForDeletion: true }] })
    await openCard()

    type('ab-1 ')
    fireEvent.blur(input('article'))

    const marked = await screen.findByRole('button', { name: 'A-2, Armud (silinməyə işarələnib)' })
    const note = marked.closest('[role="status"]')!
    expect(note.textContent).toBe(`${az['product.article.taken']} A-2, Armud (silinməyə işarələnib)və daha 4`)
    // The card's own product is left out of the question.
    expect(asked.at(-1)).toContain('except=p-1')
    expect(writes).toEqual([])

    type('FREE')
    expect(document.querySelector('.field-warning')).toBeNull()
  })

  it('names one product to a line, in the warning and in the question before saving', async () => {
    serve({ total: 5, products: [taken[0], { ...taken[0], id: 'p-3', code: 'A-3', name: 'Nar' }] })
    await openCard()
    type('ZZ-9')
    fireEvent.blur(input('article'))
    await link()

    const lines = (within_: Element) => [...within_.querySelectorAll('.article-holders > span')].map((line) => line.textContent)
    const each = ['A-2, Armud', 'A-3, Nar', 'və daha 3']
    expect(lines(document.querySelector('.field-warning')!)).toEqual(each)

    save()
    expect(lines(await screen.findByRole('alertdialog'))).toEqual(each)
  })

  it('leaves only the link under a refusal, and says the words again for an article typed since', async () => {
    const refusal = { code: 'catalog.article_taken', article: 'ZZ-9', total: 1, products: taken, errors: { '/article': ['Taken.'] } }
    serve({ uniqueArticle: true }, refusal)
    await openCard()
    type('ZZ-9')
    save()

    await waitFor(() => expect(document.querySelector('.field-error')).not.toBeNull())
    const note = () => document.querySelector('.field-warning')!
    await waitFor(() => expect(note().textContent).toBe('A-2, Armud'))
    expect(within(note() as HTMLElement).getByRole('button', { name: 'A-2, Armud' })).toBeTruthy()

    // The refusal stays on the field until the next save, but it is not about this article.
    type('AB-7')
    fireEvent.blur(input('article'))
    await waitFor(() => expect(note().textContent).toBe(`${az['product.article.taken']} A-2, Armud`))
  })

  it('opens the named product in its own window', async () => {
    serve()
    await openCard()
    type('ZZ-9')
    fireEvent.blur(input('article'))

    fireEvent.click(await link())

    await screen.findByRole('heading', { level: 2, name: 'Armud' })
  })

  it('asks before saving a typed article that is taken, and writes only on the yes', async () => {
    const { writes } = serve()
    await openCard()
    type('ZZ-9')
    save()

    const dialog = await screen.findByRole('alertdialog')
    expect(dialog.textContent).toContain('A-2, Armud')
    fireEvent.click(within(dialog).getByRole('button', { name: new RegExp(`^${az['product.article.back']}`) }))
    expect(screen.queryByRole('alertdialog')).toBeNull()
    expect(writes).toEqual([])
    expect(input('article').value).toBe('ZZ-9')

    save()
    fireEvent.click(within(await screen.findByRole('alertdialog')).getByRole('button', { name: az['product.article.saveAnyway'] }))
    await waitFor(() => expect(writes).toHaveLength(1))
    expect(writes[0].data.article).toBe('ZZ-9')
  })

  it('saves once when Save is pressed again while the article is looked up', async () => {
    let answer = () => {}
    const { writes, asked } = serve({}, undefined, new Promise<void>((resolve) => (answer = resolve)))
    await openCard()
    type('FREE')
    save()
    save()
    fireEvent.submit(input('article').closest('form')!)

    expect(asked).toHaveLength(1)
    const buttons = screen.getAllByRole('button', { name: new RegExp(`^${az['record.save']}`) }) as HTMLButtonElement[]
    expect(buttons.map((button) => button.disabled)).toEqual(buttons.map(() => true))
    await act(async () => answer())

    await waitFor(() => expect(writes).toHaveLength(1))
    expect(asked).toHaveLength(1)
  })

  it('asks nothing when the article is as it was', async () => {
    const { writes, asked } = serve()
    await openCard()
    fireEvent.change(input('name'), { target: { value: 'Alma 2' } })
    save()

    await waitFor(() => expect(writes).toHaveLength(1))
    expect(asked).toEqual([])
    expect(screen.queryByRole('alertdialog')).toBeNull()
  })

  it('leaves the refusal to the server where the company does not let articles repeat', async () => {
    const { writes } = serve({ uniqueArticle: true }, { code: 'catalog.article_taken', article: 'ZZ-9', total: 1, products: taken })
    await openCard()
    type('ZZ-9')
    save()

    const said = az['record.refusal.catalog.article_taken'].replace('{article}', 'ZZ-9').replace('{products}', 'A-2, Armud')
    expect((await screen.findAllByText(said)).length).toBeGreaterThan(0)
    expect(writes).toHaveLength(1)
    expect(screen.queryByRole('alertdialog')).toBeNull()
  })

  it('starts a copy with an empty article', async () => {
    serve()
    await openCard()

    press('F9')

    await screen.findByRole('heading', { level: 2, name: 'Yeni Məhsul' })
    expect(input('article').value).toBe('')
    expect(input('name').value).toBe('Alma')
  })
})

/** The product picker's new record: no window to open a product in. */
function QuickNew({ refused }: { refused: boolean }) {
  const check = useArticleCheck({ active: true, stored: '', refused })
  return (
    <div {...check.watch}>
      <input name="article" />
      <button type="button" onClick={() => void check.beforeSave('ZZ-9', () => {})}>
        go
      </button>
      {check.note}
    </div>
  )
}

describe('the article on a new product inside a document', () => {
  afterEach(() => {
    cleanup()
    vi.unstubAllGlobals()
  })

  it('does not repeat the names under a refusal that has said them', async () => {
    const { asked } = serve({ uniqueArticle: true })
    const tree = (refused: boolean) => (
      <IntlProvider locale="az" messages={az} defaultLocale="en">
        <QuickNew refused={refused} />
      </IntlProvider>
    )
    const view = render(tree(false))
    fireEvent.change(document.querySelector('input')!, { target: { value: 'ZZ-9' } })
    fireEvent.click(screen.getByRole('button', { name: 'go' }))
    await screen.findByRole('status')
    expect(asked).toHaveLength(1)

    view.rerender(tree(true))
    expect(document.querySelector('.field-warning')).toBeNull()
  })
})

/** The company's switch: switching it on is answered by `refusal` when there is one. */
function serveSettings(refusal?: object) {
  const saved: unknown[] = []
  let settings = { uniqueArticle: false }
  vi.stubGlobal(
    'fetch',
    vi.fn(async (input: string, init: RequestInit = {}) => {
      if (input.split('?')[0] !== '/api/catalog/settings/article') return json([])
      if ((init.method ?? 'GET') === 'GET') return json(settings)
      const body = JSON.parse(String(init.body)) as typeof settings
      saved.push(body)
      if (refusal) return json({ title: 'Refused', ...refusal }, 409)
      settings = body
      return json(settings)
    }),
  )
  return saved
}

const openTab = () =>
  render(
    <LocaleProvider initialLocale="en" initialMessages={en}>
      <ProductsTab />
    </LocaleProvider>,
  )

const toggle = () => screen.findByRole('checkbox', { name: en['settings.products.uniqueArticle'] }) as Promise<HTMLInputElement>
const saveTab = () => fireEvent.click(screen.getByRole('button', { name: en['settings.save'] }))

describe('the company switch that stops articles repeating', () => {
  afterEach(() => {
    cleanup()
    resetUnsavedChanges()
    vi.unstubAllGlobals()
    permissions = ['*']
  })

  it('is off at first and is switched on', async () => {
    const saved = serveSettings()
    openTab()
    const box = await toggle()
    expect(box.checked).toBe(false)

    fireEvent.click(box)
    saveTab()

    await screen.findByText(en['settings.saved'])
    expect(saved).toEqual([{ uniqueArticle: true }])
    expect((await toggle()).checked).toBe(true)
  })

  it('stays off and lists the doubles that stand in the way', async () => {
    serveSettings({ code: 'catalog.article_doubles', total: 3, doubles: [{ article: 'ZZ-9', total: 2, products: taken }] })
    openTab()
    fireEvent.click(await toggle())
    saveTab()

    const list = await screen.findByRole('list', { name: en['settings.products.doubles.list'] })
    expect(list.textContent).toBe('ZZ-9: A-2, Armudand 1 more')
    const refused = await screen.findByRole('alert')
    expect(refused.textContent).toBe(en['settings.products.doubles'].replace('{count}', '3'))
    // Directly under the sentence that announces it, not below the switch and its hint.
    expect(refused.nextElementSibling).toBe(list)
    expect(screen.getByText(en['settings.products.doubles.more'].replace('{count}', '2'))).toBeTruthy()
    await waitFor(async () => expect((await toggle()).checked).toBe(false))
  })

  it('cannot be changed without the right to change catalog settings', async () => {
    permissions = ['catalog.read']
    serveSettings()
    openTab()

    expect((await toggle()).disabled).toBe(true)
  })
})
