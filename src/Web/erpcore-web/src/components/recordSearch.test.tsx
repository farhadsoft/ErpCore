import { cleanup, fireEvent, render, screen, waitFor } from '@testing-library/react'
import { IntlProvider } from 'react-intl'
import { afterEach, describe, expect, it, vi } from 'vitest'
import az from '../locales/az.json'
import { InWindows } from '../documents/testingWindows'
import { EntityPage } from '../pages/EntityPage'

vi.mock('../auth/AuthProvider', () => ({
  useAuth: () => ({ user: { userId: 'u-1', email: 'a@example.com', tenantId: 't-a', permissions: ['*'] } }),
}))

const definition = {
  name: 'product',
  label: { en: 'Product' },
  fields: [
    { name: 'code', type: 'string', filterable: true, label: { en: 'Code', az: 'Kod' } },
    { name: 'name', type: 'string', filterable: true, label: { en: 'Name', az: 'Ad' } },
    { name: 'note', type: 'string', label: { en: 'Note', az: 'Qeyd' } },
    { name: 'kind', type: 'enum', filterable: true, label: { en: 'Kind', az: 'Növ' }, options: [] },
  ],
}

const records = [{ id: 'p-1', version: 1, data: { code: 'A-1', name: 'Alma' } }]

const json = (body: unknown, status = 200) =>
  new Response(JSON.stringify(body), { status, headers: { 'Content-Type': 'application/json' } })

/** Answers the list; `lists` keeps the query of every list request, in order. A search waits for `gate` when there is one. */
function stub({ empty = false, gate }: { empty?: boolean; gate?: Promise<void> } = {}) {
  const lists: URLSearchParams[] = []
  vi.stubGlobal(
    'fetch',
    vi.fn(async (input: RequestInfo | URL) => {
      const url = new URL(String(input), 'http://localhost')
      if (url.pathname === '/api/metadata/entities/product') return json(definition)
      lists.push(url.searchParams)
      if (url.searchParams.has('q')) await gate
      const none = empty || url.searchParams.get('q') === 'yoxdur'
      return json({ items: none ? [] : records, nextCursor: none ? null : 'next-1' })
    }),
  )
  return lists
}

async function renderList() {
  render(
    <IntlProvider locale="az" messages={az} defaultLocale="en">
      <InWindows>
        <EntityPage entity="product" />
      </InWindows>
    </IntlProvider>,
  )
  await screen.findByText('A-1')
  await screen.findByRole('link', { name: /CSV/ })
}

const box = () => screen.getByRole('searchbox') as HTMLInputElement
const selector = () => screen.getByRole('combobox', { name: az['records.search.field'] }) as HTMLSelectElement
const type = (value: string) => fireEvent.change(box(), { target: { value } })
const exported = () => new URL(screen.getByRole('link', { name: /CSV/ }).getAttribute('href')!, 'http://localhost').searchParams
const row = () => screen.getByText('A-1').closest('tr')!

afterEach(() => {
  cleanup()
  vi.unstubAllGlobals()
})

describe('searching a record list (ERPCO-283)', () => {
  it('offers all fields and each filterable text field', async () => {
    stub()
    await renderList()

    expect([...selector().options].map((option) => option.textContent)).toEqual([az['records.search.all'], 'Kod', 'Ad'])
  })

  it('asks the server, from the first page, and exports the same filter', async () => {
    const lists = stub()
    await renderList()
    fireEvent.click(screen.getByRole('button', { name: 'Növbəti' }))
    await waitFor(() => expect(lists.at(-1)!.get('cursor')).toBe('next-1'))
    fireEvent.click(row())
    expect(row().getAttribute('aria-current')).toBe('true')

    type('  50%_  ')
    await waitFor(() => expect(lists.at(-1)!.get('q')).toBe('50%_'))
    expect(lists.at(-1)!.get('cursor')).toBeNull()
    expect(lists.at(-1)!.get('where')).toBeNull()
    expect(exported().get('q')).toBe('50%_')
    await waitFor(() => expect(row().getAttribute('aria-current')).toBeNull())

    // The next page keeps the search.
    fireEvent.click(screen.getByRole('button', { name: 'Növbəti' }))
    await waitFor(() => expect(lists.at(-1)!.get('cursor')).toBe('next-1'))
    expect(lists.at(-1)!.get('q')).toBe('50%_')
  })

  it('narrows to one field, and an empty box removes the filter', async () => {
    const lists = stub()
    await renderList()

    fireEvent.change(selector(), { target: { value: 'name' } })
    type('alma')
    const where = JSON.stringify([{ field: 'name', op: 'contains', value: 'alma' }])
    await waitFor(() => expect(lists.at(-1)!.get('where')).toBe(where))
    expect(lists.at(-1)!.get('q')).toBeNull()
    expect(exported().get('where')).toBe(where)
    expect(exported().get('q')).toBeNull()

    type('')
    await waitFor(() => expect(lists.at(-1)!.get('where')).toBeNull())
    expect(exported().get('where')).toBeNull()
  })

  it('says nothing was found rather than that there are no records', async () => {
    stub()
    await renderList()

    type('yoxdur')

    expect(await screen.findByText(az['records.search.none'])).toBeTruthy()
    expect(screen.queryByText(az['records.empty'])).toBeNull()
  })

  it('shows the pager and the empty list in the language of the UI (GH #378)', async () => {
    stub({ empty: true })
    render(
      <IntlProvider locale="az" messages={az} defaultLocale="en">
        <InWindows>
          <EntityPage entity="product" />
        </InWindows>
      </IntlProvider>,
    )

    expect(await screen.findByText('Hələ qeyd yoxdur.')).toBeTruthy()
    expect(screen.getByRole('button', { name: 'Əvvəlki' })).toBeTruthy()
    expect(screen.getByRole('button', { name: 'Növbəti' })).toBeTruthy()
  })

  // The old rows stay on screen, and clickable, until the searched page arrives.
  it.each([
    ['is dropped by the result', 'yoxdur', null],
    ['is still in the result', 'alma', 'true'],
  ])('a row selected while the search loads, which %s', async (_, text, current) => {
    let arrive = () => {}
    const lists = stub({ gate: new Promise<void>((resolve) => (arrive = resolve)) })
    await renderList()
    const copy = () => screen.getByRole('button', { name: az['journal.action.copy'] })

    type(text)
    await waitFor(() => expect(lists.at(-1)!.get('q')).toBe(text))
    fireEvent.click(row())
    expect(copy().getAttribute('aria-disabled')).toBeNull()

    arrive()
    if (current === null) {
      await screen.findByText(az['records.search.none'])
      await waitFor(() => expect(copy().getAttribute('aria-disabled')).toBe('true'))
    } else {
      await waitFor(() => expect(row().getAttribute('aria-current')).toBe(current))
      await new Promise((resolve) => setTimeout(resolve, 20))
      expect(row().getAttribute('aria-current')).toBe(current)
      expect(copy().getAttribute('aria-disabled')).toBeNull()
    }
  })
})
