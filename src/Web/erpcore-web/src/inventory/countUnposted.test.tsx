import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react'
import { IntlProvider } from 'react-intl'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { isEmployeeList, OWN_EMPLOYEES } from '../employees/testing'
import az from '../locales/az.json'
import type { RecordSummary } from '../metadata/references'
import { WindowPane } from '../components/WindowPane'
import { resetUnsavedChanges } from '../unsaved'
import { CountForm } from './CountForm'

/* Decision 148: the unposted invoices and returns that hold a counted product are named on the count and before posting. */

vi.setConfig({ testTimeout: 15_000 })

const loadRecords = vi.hoisted(() => vi.fn())
const member = vi.hoisted(() => ({ permissions: ['*'] }))

vi.mock('../auth/AuthProvider', () => ({
  useAuth: () => ({ user: { userId: 'u-1', email: 'a@example.com', tenantId: 't-a', permissions: member.permissions } }),
}))
vi.mock('../metadata/references', () => ({ loadRecords }))
vi.mock('../documents/ReferenceSelect', () => ({ ReferenceSelect: () => null }))
vi.mock('../documents/WarehouseSelect', () => ({ WarehouseSelect: () => null }))

const READ = '/api/inventory/counts/unposted-documents'
const stored = {
  id: 'c-1',
  warehouseId: 'w-1',
  status: 'draft',
  documentId: null,
  lines: [{ id: 'l-1', productId: 'p-filter', countedQuantity: '8.0000', expectedQuantity: null, difference: null }],
}
const records: Record<string, Record<string, RecordSummary>> = {
  product: { 'p-filter': { name: 'Filtr YF-104', code: 'FL-1', unit: 'C62' } },
  customer: { 'k-1': { name: 'Nizami MMC', code: null, unit: null } },
}
const named = (kind: string, id: string) => ({
  id,
  kind,
  issueDate: '2026-12-25',
  customerId: 'k-1',
  goods: [{ productId: 'p-filter', quantity: '2.0000' }],
})

const json = (body: unknown, status = 200) =>
  new Response(JSON.stringify(body), { status, headers: { 'Content-Type': 'application/json' } })

const read = vi.fn<(body: unknown) => Response | Promise<Response>>()

beforeEach(() => {
  resetUnsavedChanges()
  member.permissions = ['*']
  loadRecords.mockImplementation(async (_tenant: string, entity: string) => records[entity])
  vi.stubGlobal(
    'fetch',
    vi.fn(async (input: RequestInfo | URL, init?: RequestInit) => {
      if (isEmployeeList(input)) return json(OWN_EMPLOYEES)
      if (String(input).endsWith(READ)) return read(JSON.parse(String(init?.body)))
      // The question before a count is posted reads the warehouse (ERPCO-805): it holds nothing here.
      if (String(input).includes('/api/metadata/records/product?')) return json({ items: [], nextCursor: null })
      if (String(input).includes('/api/inventory/stock?')) return json([])
      if (String(input).includes('/api/inventory/stock/goods?')) return json([])
      return json(String(input).includes('/counts/') ? stored : [])
    }),
  )
})

afterEach(() => {
  cleanup()
  vi.unstubAllGlobals()
  loadRecords.mockReset()
  read.mockReset()
})

function show(props: Partial<Parameters<typeof CountForm>[0]> = {}) {
  return render(
    <IntlProvider locale="az" messages={az} defaultLocale="en">
      <CountForm id="c-1" onClose={() => {}} {...props} />
    </IntlProvider>,
  )
}

/** The warning on the form, once its list is there. */
async function warning() {
  const title = await screen.findByText(az['count.unposted.title'])
  return title.closest<HTMLElement>('.count-warn')!
}

async function ask() {
  await screen.findByRole('toolbar')
  fireEvent.click(within(screen.getByRole('toolbar')).getByRole('button', { name: az['journal.action.post'] }))
  return within(screen.getByRole('alertdialog'))
}

const yes = () => screen.getByRole<HTMLButtonElement>('button', { name: az['journal.confirm.yes'] })
const text = (element: Element) => element.textContent?.replace(/\s/g, ' ')
const counted = (key: keyof typeof az, count: number) => az[key].replace('{count}', String(count))

describe('unposted documents of a count (decision 148)', () => {
  it('names them on the form with customer and goods, and opens one in its own window', async () => {
    read.mockReturnValue(json({ total: 2, documents: [named('invoice', 'i-1'), named('credit_note', 'i-2')] }))
    const openItem = vi.fn()

    show({ openItem })
    const box = await warning()

    await waitFor(() => expect(box.textContent).toContain('Nizami MMC'))
    await waitFor(() => expect(box.textContent).toContain('Filtr YF-104'))
    const rows = within(box).getAllByRole('listitem').map(text)
    expect(rows[0]).toContain(az['count.unposted.invoice'])
    expect(rows[0]).toContain('Filtr YF-1042 Ədəd')
    expect(rows[1]).toContain(az['count.unposted.return'])
    expect(box.textContent).toContain(counted('count.unposted.total', 2))
    expect(box.textContent).not.toContain(az['count.unposted.noOpen'])
    expect(read).toHaveBeenCalledWith({ warehouseId: 'w-1', productIds: ['p-filter'] })

    const buttons = within(box).getAllByRole('button', { name: /sənədini aç/ })
    fireEvent.click(buttons[0])
    fireEvent.click(buttons[1])

    expect(openItem.mock.calls).toEqual([
      ['sales', 'sales.documents', 'i-1'],
      ['sales', 'sales.returns', 'i-2'],
    ])
  })

  it('offers no Open to a member without the sales right and says whom to ask', async () => {
    member.permissions = ['inventory.read', 'inventory.write', 'parties.read']
    read.mockReturnValue(json({ total: 1, documents: [named('invoice', 'i-1')] }))

    show({ openItem: vi.fn() })
    const box = await warning()

    expect(box.textContent).toContain(az['count.unposted.noOpen'])
    expect(within(box).queryByRole('button')).toBeNull()
  })

  it('folds a long list and says how many are older than the ones sent', async () => {
    const documents = Array.from({ length: 7 }, (_, n) => named('invoice', `i-${n}`))
    read.mockReturnValue(json({ total: 9, documents }))

    show()
    const box = await warning()

    expect(within(box).getAllByRole('listitem')).toHaveLength(5)
    expect(box.textContent).not.toContain(counted('count.unposted.unlisted', 2))
    fireEvent.click(within(box).getByRole('button', { name: counted('count.unposted.more', 2) }))

    expect(within(box).getAllByRole('listitem')).toHaveLength(7)
    expect(box.textContent).toContain(counted('count.unposted.unlisted', 2))
    expect(within(box).getByRole('button', { name: az['count.unposted.less'] })).toBeTruthy()
  })

  it('reads again for the question, keeps Yes off until then, and says only how many', async () => {
    let answer: (response: Response) => void = () => {}
    read.mockReturnValueOnce(json({ total: 0, documents: [] }))
    read.mockReturnValue(new Promise<Response>((resolve) => (answer = resolve)))

    show()
    await waitFor(() => expect(read).toHaveBeenCalledTimes(1))
    await waitFor(() => expect(screen.queryByText(az['count.unposted.checking'])).toBeNull())
    const question = await ask()

    expect(question.getByText(az['count.unposted.checking'])).toBeTruthy()
    expect(yes().disabled).toBe(true)

    answer(json({ total: 3, documents: [named('invoice', 'i-1')] }))

    await waitFor(() => expect(yes().disabled).toBe(false))
    expect(question.getByRole('alert').textContent).toBe(`${counted('count.unposted.sentence', 3)} ${az['count.postAnyway']}`)
    expect(question.queryByText('Nizami MMC')).toBeNull()
  })

  it('says nothing when there is none', async () => {
    read.mockImplementation(() => json({ total: 0, documents: [] }))

    show()
    const question = await ask()

    await waitFor(() => expect(yes().disabled).toBe(false))
    expect(question.queryByRole('alert')).toBeNull()
    expect(document.querySelector('.count-warn')).toBeNull()
  })

  it('says it could not look, still lets the count be posted, and looks again on request', async () => {
    read.mockImplementation(() => json({ title: 'Server error' }, 500))

    show()
    await screen.findByText(az['count.unposted.failed'])
    const question = await ask()

    expect((await question.findByRole('alert')).textContent).toBe(`${az['count.unposted.notChecked']} ${az['count.postAnyway']}`)
    expect(yes().disabled).toBe(false)
    fireEvent.click(question.getByRole('button', { name: az['journal.confirm.no'] }))

    read.mockImplementation(() => json({ total: 1, documents: [named('invoice', 'i-1')] }))
    fireEvent.click(await screen.findByRole('button', { name: az['count.unposted.retry'] }))

    expect((await warning()).textContent).toContain(az['count.unposted.advice'])
  })

  it('looks again when the person comes back to the count, as after posting the invoice in its own window', async () => {
    read.mockReturnValueOnce(json({ total: 1, documents: [named('invoice', 'i-1')] }))
    read.mockImplementation(() => json({ total: 0, documents: [] }))
    const window = (shown: boolean) => (
      <IntlProvider locale="az" messages={az} defaultLocale="en">
        <WindowPane windowKey="stocktaking" shown={shown}>
          <CountForm id="c-1" onClose={() => {}} />
        </WindowPane>
      </IntlProvider>
    )

    const view = render(window(true))
    await warning()
    view.rerender(window(false))
    view.rerender(window(true))

    await waitFor(() => expect(screen.queryByText(az['count.unposted.title'])).toBeNull())
    expect(read).toHaveBeenCalledTimes(2)
  })

  it('does not look for a member who cannot post the count', async () => {
    show({ viewOnly: true })

    await screen.findByRole('toolbar')
    await waitFor(() => expect(loadRecords).toHaveBeenCalled())
    expect(read).not.toHaveBeenCalled()
  })
})
