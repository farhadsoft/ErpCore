import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react'
import { IntlProvider } from 'react-intl'
import { afterEach, describe, expect, it, vi } from 'vitest'
import az from '../locales/az.json'
import uk from '../locales/uk.json'
import { StatusBar } from '../components/StatusBar'
import { WindowContext } from '../components/windowContext'
import type { CardType } from '../components/windows'
import { InWindows } from '../documents/testingWindows'
import { EntityPage } from './EntityPage'
import { RecordCard } from './RecordCard'

vi.mock('../auth/AuthProvider', () => ({
  useAuth: () => ({ user: { userId: 'u-1', email: 'a@example.com', tenantId: 't-a', permissions: ['*'] } }),
}))

const definition = {
  name: 'product',
  label: { en: 'Product' },
  fields: [
    { name: 'code', type: 'string', label: { en: 'Code', az: 'Kod' }, required: true },
    { name: 'name', type: 'string', label: { en: 'Name', az: 'Ad' } },
    { name: 'isActive', type: 'boolean', label: { en: 'Active', az: 'Aktiv' } },
  ],
}

const records = [
  { id: 'p-1', version: 3, data: { code: 'A-1', name: 'Alma', isActive: true } },
  { id: 'p-2', version: 1, data: { code: 'B-2', name: 'Armud', isActive: true }, markedForDeletion: true },
  { id: 'p-3', version: 1, data: { code: 'C-3', name: 'Heyva', isActive: false }, markedForDeletion: false },
]

const json = (body: unknown, status = 200) =>
  new Response(JSON.stringify(body), { status, headers: { 'Content-Type': 'application/json' } })

type Refusal = {
  title: string
  code?: string
  errors?: Record<string, string[]>
  fieldRules?: Record<string, { rule: string; max?: number }[]>
}

function stub(refusal?: Refusal, reads: Partial<Record<'definition' | 'record' | 'list', Refusal>> = {}) {
  const writes: { method: string; url: string; body: unknown }[] = []
  vi.stubGlobal(
    'fetch',
    vi.fn(async (input: RequestInfo | URL, init?: RequestInit) => {
      if (String(input).endsWith('/company/calendar')) return new Response(JSON.stringify({ timeZone: 'Asia/Baku', today: new Date().toISOString().slice(0, 10) }))
      const url = new URL(String(input), 'http://localhost')
      const method = init?.method ?? 'GET'
      // The group panel asks whether the user may write its tree: nothing is written.
      if (url.pathname === '/api/catalog/product-groups/assign') {
        return json({ code: 'catalog.group_assignment_invalid' }, 400)
      }
      if (url.pathname === '/api/catalog/price-lists') return json([])
      if (method !== 'GET') {
        writes.push({ method, url: url.pathname, body: init?.body ? JSON.parse(String(init.body)) : undefined })
        if (refusal) return json(refusal, 409)
        if (url.pathname.startsWith('/api/catalog/products/')) return new Response(null, { status: 204 })
        return json({ ...records[0], version: 4 })
      }
      if (url.pathname === '/api/metadata/entities/product') {
        return reads.definition ? json(reads.definition, 404) : json(definition)
      }
      const one = /records\/product\/(p-\d)$/.exec(url.pathname)
      if (one) {
        if (reads.record) return json(reads.record, 404)
        const record = records.find((candidate) => candidate.id === one[1])
        return record ? json(record) : json({}, 404)
      }
      return reads.list ? json(reads.list, 400) : json({ items: records, nextCursor: null })
    }),
  )
  return writes
}

function renderPage(entity = 'product', initialRecordId?: string, locale: 'az' | 'uk' = 'az') {
  render(
    <IntlProvider locale={locale} messages={locale === 'az' ? az : uk} defaultLocale="en">
      <InWindows first={initialRecordId ? { type: entity as CardType, id: initialRecordId } : undefined}>
        <EntityPage entity={entity} />
      </InWindows>
    </IntlProvider>,
  )
}

const action = (key: string) => screen.getByRole('button', { name: new RegExp(`^(\\+ )?${(az as Record<string, string>)[key]}$`) })

afterEach(() => {
  cleanup()
  vi.unstubAllGlobals()
})

describe('EntityPage as a catalog journal', () => {
  it('strikes only a marked record, never an inactive one, and can hide the marked ones', async () => {
    stub()
    renderPage()

    expect(await screen.findByText('3 qeyd')).toBeTruthy()
    const marked = screen.getByText('B-2').closest('tr')!
    expect(marked.className).toContain('marked')
    expect(within(marked).getByText(az['journal.marked'])).toBeTruthy()

    const inactive = screen.getByText('C-3').closest('tr')!
    expect(inactive.className).not.toContain('marked')
    expect(within(inactive).queryByText(az['journal.marked'])).toBeNull()

    fireEvent.click(screen.getByLabelText(az['journal.showMarked']))
    expect(screen.queryByText('B-2')).toBeNull()
    expect(screen.getByText('C-3')).toBeTruthy()
    expect(screen.getByText('2 qeyd')).toBeTruthy()
  })

  it('downloads without the marked records while the list hides them (GH #321)', async () => {
    stub()
    const listed = vi.mocked(fetch).getMockImplementation()!
    vi.mocked(fetch).mockImplementation(async (input, init) =>
      new URL(String(input), 'http://localhost').pathname.endsWith('/export') ? json({}, 400) : listed(input, init),
    )
    renderPage()
    await screen.findByText('B-2')

    const csv = async () => new URL((await screen.findByRole('link', { name: /CSV/i })).getAttribute('href')!, 'http://localhost')
    expect((await csv()).searchParams.has('hideMarked')).toBe(false)

    fireEvent.click(screen.getByLabelText(az['journal.showMarked']))
    expect((await csv()).searchParams.get('hideMarked')).toBe('true')

    fireEvent.click(screen.getByLabelText(az['journal.showMarked']))
    expect((await csv()).searchParams.has('hideMarked')).toBe(false)
  })

  it('heads the columns in the app language, not the browser language', async () => {
    stub()
    renderPage()
    await screen.findByText('A-1')

    expect(screen.getByRole('columnheader', { name: 'Kod' })).toBeTruthy()
    expect(screen.queryByRole('columnheader', { name: 'Code' })).toBeNull()
  })

  it('starts a new record with Active ticked', async () => {
    stub()
    renderPage()
    await screen.findByText('A-1')

    fireEvent.click(action('journal.action.create'))
    expect(((await screen.findByLabelText('Aktiv')) as HTMLInputElement).checked).toBe(true)
  })

  it('opens the new-record form from Yarat and the selected record, code cleared, from Kopyala', async () => {
    stub()
    renderPage()
    await screen.findByText('A-1')
    expect(action('journal.action.copy').getAttribute('aria-disabled')).toBe('true')

    fireEvent.click(action('journal.action.create'))
    expect(await screen.findByRole('heading', { name: /Yeni/ })).toBeTruthy()
    fireEvent.click(screen.getByRole('button', { name: az['product.close'] }))

    fireEvent.click((await screen.findByText('A-1')).closest('tr')!)
    fireEvent.click(action('journal.action.copy'))
    expect(await screen.findByDisplayValue('Alma')).toBeTruthy()
    expect((screen.getByLabelText(/Kod/) as HTMLInputElement).value).toBe('')
  })

  it('marks a selected product through the mark route, without touching the record', async () => {
    const writes = stub()
    renderPage()
    const row = (await screen.findByText('A-1')).closest('tr')!
    expect(action('journal.action.markDeleted').getAttribute('aria-disabled')).toBe('true')
    fireEvent.click(row)

    fireEvent.click(action('journal.action.markDeleted'))
    const question = screen.getByRole('alertdialog')
    expect(question.textContent).toContain('A-1 · Alma')
    expect(writes).toHaveLength(0)
    fireEvent.click(within(question).getByRole('button', { name: az['journal.confirm.yes'] }))

    await waitFor(() => expect(writes).toHaveLength(1))
    expect(writes[0]).toEqual({ method: 'POST', url: '/api/catalog/products/p-1/mark-for-deletion', body: undefined })
  })

  it('removes the mark from a marked product', async () => {
    const writes = stub()
    renderPage()
    fireEvent.click((await screen.findByText('B-2')).closest('tr')!)

    fireEvent.click(action('journal.action.unmarkDeleted'))

    await waitFor(() => expect(writes).toHaveLength(1))
    expect(writes[0]).toEqual({ method: 'POST', url: '/api/catalog/products/p-2/unmark-for-deletion', body: undefined })
  })

  it('offers only the actions a catalog has', async () => {
    stub()
    renderPage()
    await screen.findByText('A-1')

    for (const key of ['journal.action.post', 'journal.action.print'] as const) {
      expect(screen.queryByRole('button', { name: az[key] })).toBeNull()
    }
    expect(screen.queryByRole('button', { name: /^Dövr:/ })).toBeNull()
  })
})

describe('a card window opened on one record (ERPCO-254, decision 175)', () => {
  it('shows the record’s form at once, and leaves the list when it is closed', async () => {
    stub()
    renderPage('product', 'p-2')

    expect(await screen.findByDisplayValue('B-2')).toBeTruthy()
    fireEvent.click(screen.getByRole('button', { name: az['product.close'] }))

    expect(await screen.findByText('3 qeyd')).toBeTruthy()
  })

  it('says why in its window when the record cannot be read, and closes to the list', async () => {
    stub()
    renderPage('product', 'p-9')

    expect((await screen.findByRole('alert')).textContent).toBe('HTTP 404')
    fireEvent.click(screen.getByRole('button', { name: az['product.close'] }))
    expect(await screen.findByText('3 qeyd')).toBeTruthy()
    expect(screen.queryByRole('alert')).toBeNull()
  })
})

describe('what a shown-again window reads anew (ERPCO-739)', () => {
  it('names the selected row anew at the buttons when the list is read again', async () => {
    stub()
    const answers = vi.mocked(fetch).getMockImplementation()!
    let renamed = false
    vi.mocked(fetch).mockImplementation(async (input, init) =>
      renamed && new URL(String(input), 'http://localhost').pathname === '/api/metadata/records/product'
        ? json({ items: [{ ...records[0], data: { ...records[0].data, name: 'Nar' } }], nextCursor: null })
        : answers(input, init),
    )
    renderPage()
    fireEvent.click((await screen.findByText('A-1')).closest('tr')!)
    const named = (name: string) => screen.queryByText(az['journal.selected'].replace('{name}', name))
    expect(named('A-1 · Alma')).toBeTruthy()

    fireEvent.click(action('journal.action.open'))
    await screen.findByDisplayValue('Alma')
    renamed = true
    fireEvent.click(screen.getByRole('button', { name: az['product.close'] }))

    await waitFor(() => expect(named('A-1 · Nar')).toBeTruthy())
    expect(named('A-1 · Alma')).toBeNull()
  })

  it('tries a card again whose first read failed', async () => {
    const reads: Parameters<typeof stub>[1] = { record: { title: 'Not there.' } }
    stub(undefined, reads)
    const at = (visit: number) => (
      <IntlProvider locale="az" messages={az} defaultLocale="en">
        <WindowContext.Provider value={{ key: 'product', shown: true, visit }}>
          <RecordCard entity="product" id="p-1" onClose={() => {}} onCopy={() => {}} />
        </WindowContext.Provider>
      </IntlProvider>
    )
    const view = render(at(0))
    await screen.findByRole('alert')

    delete reads.record
    view.rerender(at(1))

    expect(await screen.findByDisplayValue('Alma')).toBeTruthy()
    expect(screen.queryByRole('alert')).toBeNull()
  })
})

describe('the record page in the app language (GH #350)', () => {
  it('heads a new and an existing record, and goes back, in az', async () => {
    stub()
    renderPage()
    await screen.findByText('A-1')
    expect(screen.getByRole('heading', { level: 2, name: az['nav.item.products'] })).toBeTruthy()

    fireEvent.click(action('journal.action.create'))
    expect(await screen.findByRole('heading', { name: 'Yeni məhsul' })).toBeTruthy()
    expect(screen.queryByRole('button', { name: 'Close' })).toBeNull()
    fireEvent.click(screen.getByRole('button', { name: 'Bağla' }))

    fireEvent.doubleClick((await screen.findByText('A-1')).closest('tr')!)
    expect(await screen.findByRole('heading', { level: 2, name: 'Alma' })).toBeTruthy()
  })

  it('explains a stale save and offers the reload in az', async () => {
    stub({ title: 'Refused by the server.', code: 'metadata.record_stale' })
    renderPage('product', 'p-1')
    await screen.findByDisplayValue('Alma')

    fireEvent.click(screen.getByRole('button', { name: 'Yadda saxla' }))

    expect(await screen.findByText('Qeyd yükləndikdən sonra dəyişib; yenidən yükləyib yenə saxlayın.')).toBeTruthy()
    expect(screen.queryByRole('button', { name: 'Reload' })).toBeNull()
    fireEvent.click(screen.getByRole('button', { name: 'Yenidən yüklə' }))
    await waitFor(() => expect(screen.queryByRole('button', { name: 'Yenidən yüklə' })).toBeNull())
  })

  it('says in az that it is loading', () => {
    vi.stubGlobal('fetch', vi.fn(() => new Promise<Response>(() => {})))
    renderPage()

    expect(screen.getByText('Yüklənir…')).toBeTruthy()
  })

  it('says in az that the definition could not be loaded', async () => {
    vi.stubGlobal('fetch', vi.fn(async () => json({}, 500)))
    renderPage()

    expect((await screen.findByRole('alert')).textContent).toBe('product təsviri yüklənmədi: ' + az['problem.generic'])
  })
})

describe('the record page’s refusals in the app language (GH #353)', () => {
  const taken: Refusal = {
    title: 'Another product already carries the code A-1.',
    code: 'catalog.code_taken',
    errors: { '/code': ['Another product already carries the code A-1.'] },
  }

  async function saveFirstProduct(locale: 'az' | 'uk' = 'az') {
    renderPage('product', 'p-1', locale)
    await screen.findByDisplayValue('Alma')
    fireEvent.click(screen.getByRole('button', { name: (locale === 'az' ? az : uk)['record.save'] }))
  }

  const fieldError = () => document.querySelector('[id$="-code-error"]')?.textContent

  /** What the box says of one refused field (GH #822). */
  const boxed = (line: string) => `${az['validation.summary.notSaved']} ${line}`

  it('words a known code in az, in the box over the form and beside the field, and nowhere a third time', async () => {
    stub(taken)
    await saveFirstProduct()

    // One alert: the box. A banner saying the same beside it would be a second one.
    expect((await screen.findByRole('alert')).textContent).toBe(boxed('Kod: Bu kod artıq başqa məhsulda var.'))
    const code = screen.getByDisplayValue('A-1')
    expect(code.getAttribute('aria-invalid')).toBe('true')
    expect(document.activeElement).toBe(code)
    expect(fieldError()).toBe('Bu kod artıq başqa məhsulda var.')
  })

  it('words a known code in uk', async () => {
    stub(taken)
    await saveFirstProduct('uk')

    expect((await screen.findByRole('alert')).textContent).toBe(`${uk['validation.summary.notSaved']} Code: Такий код уже має інший товар.`)
    expect(fieldError()).toBe('Такий код уже має інший товар.')
  })

  it('shows an unknown code as the server worded it', async () => {
    stub({ title: 'A rule of tomorrow.', code: 'catalog.not_yet_known', errors: { '/code': ['Too new.'] } })
    await saveFirstProduct()

    expect((await screen.findByRole('alert')).textContent).toBe(boxed('Kod: Too new.'))
    expect(fieldError()).toBe('Too new.')
  })

  it('keeps the server’s field message where the code does not say which rule was broken', async () => {
    stub({ title: '/code: too long', code: 'metadata.record_invalid', errors: { '/code': ['At most 64 characters.'] } })
    await saveFirstProduct()

    expect((await screen.findByRole('alert')).textContent).toBe(boxed('Kod: At most 64 characters.'))
    expect(fieldError()).toBe('At most 64 characters.')
  })

  it('words each broken rule beside its field, with the limit the server names (GH #356)', async () => {
    stub({
      title: '/code: too long',
      code: 'metadata.record_invalid',
      errors: { '/code': ['maxLength Value is longer than 64 characters'] },
      fieldRules: { '/code': [{ rule: 'max_length', max: 64 }] },
    })
    await saveFirstProduct()

    expect((await screen.findByRole('alert')).textContent).toBe(boxed('Kod: Ən çox 64 simvol.'))
    expect(fieldError()).toBe('Ən çox 64 simvol.')
  })

  it('keeps the server’s words for a rule this bundle does not know', async () => {
    stub({
      title: '/code: odd',
      code: 'metadata.record_invalid',
      errors: { '/code': ['A rule of tomorrow.'] },
      fieldRules: { '/code': [{ rule: 'not_yet_known' }] },
    })
    await saveFirstProduct()

    await screen.findByRole('alert')
    expect(fieldError()).toBe('A rule of tomorrow.')
  })

  it('keeps the banner for a refusal that names no field on the card (GH #822)', async () => {
    stub({ title: 'Odd.', code: 'metadata.record_invalid', errors: { '/nowhere': ['No such box.'] } })
    await saveFirstProduct()

    const said = (await screen.findAllByRole('alert')).map((alert) => alert.textContent)
    expect(said).toContain(az['record.refusal.metadata.record_invalid'])
    expect(said).toContain('No such box.')
  })

  it('words a refused read of the definition', async () => {
    stub(undefined, { definition: { title: "No entity is named 'product'.", code: 'metadata.entity_not_found' } })
    renderPage()

    expect((await screen.findByRole('alert')).textContent).toBe('product təsviri yüklənmədi: Belə qeyd növü yoxdur.')
  })

  it('words a record that cannot be opened, from a search hit and from the list', async () => {
    stub(undefined, { record: { title: 'No product record has the id p-1.', code: 'metadata.record_not_found' } })
    renderPage('product', 'p-1')
    expect((await screen.findByRole('alert')).textContent).toBe('Qeyd tapılmadı.')

    fireEvent.click(screen.getByRole('button', { name: az['product.close'] }))
    fireEvent.doubleClick((await screen.findByText('A-1')).closest('tr')!)
    expect((await screen.findByRole('alert')).textContent).toBe('Qeyd tapılmadı.')
  })

  it('words a refused list', async () => {
    stub(undefined, { list: { title: "'code' is not sortable.", code: 'metadata.sort_not_allowed' } })
    renderPage()

    expect((await screen.findByRole('alert')).textContent).toBe('Siyahını bu sahə üzrə sıralamaq olmur.')
  })

  it('words the reason a deletion mark was refused', async () => {
    stub({ title: 'Another change to this product happened at the same time; try again.', code: 'catalog.write_contended' })
    renderPage()
    fireEvent.click((await screen.findByText('A-1')).closest('tr')!)

    fireEvent.click(action('journal.action.markDeleted'))
    fireEvent.click(within(screen.getByRole('alertdialog')).getByRole('button', { name: az['journal.confirm.yes'] }))

    expect((await screen.findByRole('alert')).textContent).toContain(az['record.refusal.catalog.write_contended'])
    expect(screen.getByRole('alert').textContent).not.toContain('Another change')
  })
})

describe('typed values are not dropped without asking (GH #418)', () => {
  /** Saving is refused as stale, and the record read after that is the newer one. */
  function stubStale() {
    let refused = false
    vi.stubGlobal(
      'fetch',
      vi.fn(async (input: RequestInfo | URL, init?: RequestInit) => {
        if (String(input).endsWith('/company/calendar')) return new Response(JSON.stringify({ timeZone: 'Asia/Baku', today: new Date().toISOString().slice(0, 10) }))
        const url = String(input)
        if ((init?.method ?? 'GET') !== 'GET') {
          refused = true
          return json({ title: 'Refused by the server.', code: 'metadata.record_stale' }, 409)
        }
        if (url.endsWith('/entities/product')) return json(definition)
        if (url.endsWith('/price-lists')) return json([])
        if (url.endsWith('/records/product/p-1')) {
          return json(refused ? { ...records[0], version: 4, data: { ...records[0].data, name: 'Alma 2' } } : records[0])
        }
        return json({ items: records, nextCursor: null })
      }),
    )
  }

  // The id carries the key of the card's window.
  const field = () => document.querySelector<HTMLInputElement>('[id$="-name"]')!
  const name = () => field().value
  const type = (value: string) => fireEvent.change(field(), { target: { value } })
  const press = (label: string) => fireEvent.click(screen.getByRole('button', { name: label }))

  it('asks before Reload replaces what was typed, and Stay keeps it', async () => {
    stubStale()
    renderPage('product', 'p-1')
    await screen.findByDisplayValue('Alma')
    type('Nar')
    press(az['record.save'])
    await screen.findByRole('button', { name: az['record.reload'] })

    press(az['record.reload'])
    expect(screen.getByRole('alertdialog').textContent).toContain(az['record.reload.confirm'])
    press(az['form.leave.no'])
    expect(screen.queryByRole('alertdialog')).toBeNull()
    expect(name()).toBe('Nar')

    press(az['record.reload'])
    const dialog = screen.getByRole('alertdialog')
    fireEvent.click(within(dialog).getByRole('button', { name: az['record.reload'] }))
    await waitFor(() => expect(name()).toBe('Alma 2'))
  })

  it('reloads at once when nothing was typed', async () => {
    stubStale()
    renderPage('product', 'p-1')
    await screen.findByDisplayValue('Alma')
    press(az['record.save'])
    await screen.findByRole('button', { name: az['record.reload'] })

    press(az['record.reload'])

    expect(screen.queryByRole('alertdialog')).toBeNull()
    await waitFor(() => expect(name()).toBe('Alma 2'))
  })

  it('asks before Close drops what was typed', async () => {
    stub()
    renderPage('product', 'p-1')
    await screen.findByDisplayValue('Alma')
    type('Nar')

    press(az['product.close'])
    press(az['form.leave.no'])
    expect(name()).toBe('Nar')

    press(az['product.close'])
    press(az['form.leave.yes'])
    expect(await screen.findByText('3 qeyd')).toBeTruthy()
  })
})

describe('a new customer or supplier starts in the company\u2019s country', () => {
  async function newCard(entity: string, countryCode: string) {
    vi.stubGlobal(
      'fetch',
      vi.fn(async (input: RequestInfo | URL) => {
        if (String(input).endsWith('/company/calendar')) return new Response(JSON.stringify({ timeZone: 'Asia/Baku', today: new Date().toISOString().slice(0, 10) }))
        const url = new URL(String(input), 'http://localhost').pathname
        if (url === '/api/identity/company') return json({ countryCode })
        if (url === `/api/metadata/entities/${entity}`) {
          const options = ['PL', 'AZ'].map((value) => ({ value, label: { en: value } }))
          return json({ name: entity, label: { en: entity }, fields: [{ name: 'country', type: 'enum', label: { en: 'Country', az: '\u00d6lk\u0259' }, required: true, options }] })
        }
        return json({ items: [], nextCursor: null })
      }),
    )
    renderPage(entity)
    await screen.findByRole('button', { name: new RegExp(`${az['journal.action.create']}$`) })
    fireEvent.click(action('journal.action.create'))
    return await screen.findByRole<HTMLSelectElement>('combobox', { name: /\u00d6lk\u0259/ })
  }

  it.each(['customer', 'supplier'])('fills it in on a new %s', async (entity) => {
    expect((await newCard(entity, 'AZ')).value).toBe('AZ')
  })

  it('leaves it empty when the company\u2019s country is not on the list', async () => {
    expect((await newCard('customer', 'GE')).value).toBe('')
  })
})

describe('EntityPage partner details', () => {
  const partner = { id: 'x-1', version: 1, data: { name: 'Ganja Supplies', country: 'AZ' } }

  function stubPartner(entity: string) {
    const reads: string[] = []
    vi.stubGlobal(
      'fetch',
      vi.fn(async (input: RequestInfo | URL) => {
        if (String(input).endsWith('/company/calendar')) return new Response(JSON.stringify({ timeZone: 'Asia/Baku', today: new Date().toISOString().slice(0, 10) }))
        const url = new URL(String(input), 'http://localhost').pathname
        reads.push(url)
        if (url === `/api/metadata/entities/${entity}`) return json({ name: entity, label: { en: entity }, fields: [{ name: 'name', type: 'string', label: { en: 'Name' } }] })
        if (url === `/api/metadata/records/${entity}/x-1`) return json(partner)
        if (url === '/api/parties/x-1') return json({ addresses: [], contacts: [] })
        return json({}, 404)
      }),
    )
    return reads
  }

  it.each(['customer', 'supplier'])('shows addresses and contact persons on a stored %s', async (entity) => {
    const reads = stubPartner(entity)
    renderPage(entity, 'x-1')

    expect(await screen.findByRole('heading', { name: (az as Record<string, string>)['parties.addresses'] })).toBeTruthy()
    expect(screen.getByRole('heading', { name: (az as Record<string, string>)['parties.contacts'] })).toBeTruthy()
    expect(reads).toContain('/api/parties/x-1')
  })

  it('reads the record again after adding a role, which counts a new version', async () => {
    const reads: string[] = []
    let version = 1
    vi.stubGlobal(
      'fetch',
      vi.fn(async (input: RequestInfo | URL, init?: RequestInit) => {
        if (String(input).endsWith('/company/calendar')) return new Response(JSON.stringify({ timeZone: 'Asia/Baku', today: new Date().toISOString().slice(0, 10) }))
        const url = new URL(String(input), 'http://localhost').pathname
        if (url === '/api/parties/x-1/roles' && init?.method === 'POST') {
          version = 2
          return json({ isCustomer: true, isSupplier: true, addresses: [], contacts: [] })
        }
        if (url === '/api/metadata/entities/customer') return json({ name: 'customer', label: { en: 'customer' }, fields: [{ name: 'name', type: 'string', label: { en: 'Name' } }] })
        if (url === '/api/metadata/records/customer/x-1') {
          reads.push(`record v${version}`)
          return json({ ...partner, version })
        }
        if (url === '/api/parties/x-1') return json({ isCustomer: true, isSupplier: false, addresses: [], contacts: [] })
        return json({}, 404)
      }),
    )
    renderPage('customer', 'x-1')
    const add = (az as Record<string, string>)['parties.role.add.supplier']

    fireEvent.click(await screen.findByRole('button', { name: add }))
    fireEvent.click(within(screen.getByRole('alertdialog')).getByRole('button', { name: add }))

    await waitFor(() => expect(reads).toEqual(['record v1', 'record v2']))
  })

  it.each([
    ['customer', 'nav.item.customers', 'nav.document.new.customer'],
    ['supplier', 'nav.item.suppliers', 'nav.document.new.supplier'],
  ] as const)('heads the %s list as the menu does, and a new card as its tab does (GH #1692)', async (role, list, fresh) => {
    vi.stubGlobal(
      'fetch',
      vi.fn(async (input: RequestInfo | URL) => {
        const url = new URL(String(input), 'http://localhost').pathname
        if (url.endsWith('/company/calendar')) return json({ timeZone: 'Asia/Baku', today: '2026-12-29' })
        if (url === `/api/metadata/entities/${role}`) return json({ name: role, label: { en: 'Partner', az: 'Tərəf' }, fields: [{ name: 'name', type: 'string', label: { en: 'Name' } }] })
        if (url === `/api/metadata/records/${role}`) return json({ items: [], nextCursor: null })
        return json({}, 404)
      }),
    )
    renderPage(role)

    expect(await screen.findByRole('heading', { level: 2, name: az[list] })).toBeTruthy()
    fireEvent.click(action('journal.action.create'))
    expect(await screen.findByRole('heading', { level: 2, name: az[fresh] })).toBeTruthy()
  })

  it('heads the card with the role and catalog, puts the role button in the toolbar and names the row keys', async () => {
    vi.stubGlobal(
      'fetch',
      vi.fn(async (input: RequestInfo | URL) => {
        if (String(input).endsWith('/company/calendar')) return new Response(JSON.stringify({ timeZone: 'Asia/Baku', today: new Date().toISOString().slice(0, 10) }))
        const url = new URL(String(input), 'http://localhost').pathname
        if (url === '/api/metadata/entities/customer')
          return json({
            name: 'customer',
            label: { en: 'customer' },
            fields: [
              { name: 'name', type: 'string', label: { en: 'Name' } },
              { name: 'x_region', type: 'string', label: { en: 'Region' } },
            ],
          })
        if (url === '/api/metadata/records/customer/x-1') return json(partner)
        if (url === '/api/parties/x-1') return json({ isCustomer: true, isSupplier: false, addresses: [], contacts: [] })
        return json({}, 404)
      }),
    )
    const words = az as Record<string, string>
    render(
      <IntlProvider locale="az" messages={az} defaultLocale="en">
        <main>
          <InWindows first={{ type: 'customer', id: 'x-1' }}>
            <EntityPage entity="customer" />
          </InWindows>
        </main>
        <StatusBar />
      </IntlProvider>,
    )

    expect(await screen.findByRole('heading', { name: 'Ganja Supplies' })).toBeTruthy()
    expect(screen.getByText(words['partner.role.customer'])).toBeTruthy()
    expect(screen.getByText(words['partner.catalog.customer'])).toBeTruthy()
    expect(screen.getByRole('group', { name: words['partner.extraFields'] })).toBeTruthy()
    const role = await screen.findByRole('button', { name: words['parties.role.add.supplier'] })
    expect(role.closest('form')).not.toBeNull()
    expect(role.getAttribute('type')).toBe('button')
    expect(await screen.findByText(words['status.editRow'])).toBeTruthy()
    expect(screen.getByText(words['status.deleteRow'])).toBeTruthy()
  })

  it.each(['customer', 'supplier'])('follows the form layout the company set on the %s card', async (entity) => {
    vi.stubGlobal(
      'fetch',
      vi.fn(async (input: RequestInfo | URL) => {
        if (String(input).endsWith('/company/calendar')) return new Response(JSON.stringify({ timeZone: 'Asia/Baku', today: new Date().toISOString().slice(0, 10) }))
        const url = new URL(String(input), 'http://localhost').pathname
        if (url === `/api/metadata/entities/${entity}`)
          return json({
            name: entity,
            label: { en: entity },
            fields: [
              { name: 'name', type: 'string', label: { en: 'Name' } },
              { name: 'taxId', type: 'string', label: { en: 'Tax ID' } },
              { name: 'x_region', type: 'string', label: { en: 'Region' } },
            ],
            form: { layout: [{ title: { en: 'Where' }, fields: ['x_region', 'name'] }] },
          })
        if (url === `/api/metadata/records/${entity}/x-1`) return json(partner)
        if (url === '/api/parties/x-1') return json({ isCustomer: true, isSupplier: true, addresses: [], contacts: [] })
        return json({}, 404)
      }),
    )
    renderPage(entity, 'x-1')

    const own = await screen.findByRole('group', { name: 'Where' })
    expect(within(own).getAllByRole('textbox').map((box) => box.id)).toEqual(['document:0-x_region', 'document:0-name'])
    const rest = screen.getByRole('group', { name: (az as Record<string, string>)['partner.extraFields'] })
    expect(within(rest).getAllByRole('textbox').map((box) => box.id)).toEqual(['document:0-taxId'])
  })

  it('opens the chosen record with F2 from the list', async () => {
    stub()
    renderPage()
    const row = (await screen.findByText('A-1')).closest('tr')!
    const open = screen.getByRole('button', { name: new RegExp(`^${az['journal.action.open']}`) })
    expect(open.getAttribute('aria-disabled')).toBe('true')

    fireEvent.click(row)
    fireEvent.keyDown(row, { key: 'F2' })

    expect(await screen.findByRole('button', { name: az['product.close'] })).toBeTruthy()
  })

  it('asks no party routes for a product', async () => {
    const reads = stubPartner('product')
    renderPage('product', 'x-1')

    await screen.findByRole('button', { name: (az as Record<string, string>)['product.close'] })
    expect(screen.queryByRole('heading', { name: (az as Record<string, string>)['parties.addresses'] })).toBeNull()
    expect(reads.filter((url) => url.startsWith('/api/parties/x'))).toEqual([])
  })
})

describe('a record list on a phone', () => {
  it('keeps its import, its downloads, copy and the mark: the phone bar is for journals', async () => {
    vi.stubGlobal('matchMedia', (query: string) => ({
      matches: query === 'screen and (max-width: 600px)',
      addEventListener: () => undefined,
      removeEventListener: () => undefined,
    }))
    stub()
    renderPage()

    fireEvent.click((await screen.findByText('Alma')).closest('tr')!)

    expect(screen.getByRole('button', { name: az['import.button'] })).toBeTruthy()
    expect(screen.getByRole('link', { name: /CSV/ })).toBeTruthy()
    expect(screen.getByRole('link', { name: /XLSX/ })).toBeTruthy()
    expect(action('journal.action.copy')).toBeTruthy()
    expect(action('journal.action.markDeleted')).toBeTruthy()
  })
})
