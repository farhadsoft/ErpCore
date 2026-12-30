import { cleanup, configure, fireEvent, render, screen, waitFor, within } from '@testing-library/react'
import { IntlProvider } from 'react-intl'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { SessionBar } from '../auth/SessionBar'
import { TenantSwitcher } from '../auth/TenantSwitcher'
import { CreditNoteForm } from '../documents/CreditNoteForm'
import { InvoiceForm } from '../documents/InvoiceForm'
import { json, posted, stored, stubApi, wrap } from '../documents/testing'
import { CountForm } from '../inventory/CountForm'
import { StockPostingForm } from '../inventory/StockPostingForm'
import { DocumentJournal } from '../journal/DocumentJournal'
import az from '../locales/az.json'
import { ActionKeys } from '../sales/actionKeys'
import { resetUnsavedChanges } from '../unsaved'
import { forgetEmployeeChoices, parseChoice, rememberChoice, storedChoice } from './memory'

/* ERPCO-548: the employee chosen on a document, what the device remembers, and what a posting carries. */

vi.setConfig({ testTimeout: 15_000 })
// The whole suite runs many files at once, and a form's first draw can then take longer than the default second.
configure({ asyncUtilTimeout: 5000 })

const session = vi.hoisted(() => ({ userId: 'u-1', email: 'kassa.nizami@example.com', permissions: ['*'] as string[] }))

vi.mock('../auth/AuthProvider', () => ({ useAuth: () => ({ user: { ...session, tenantId: 't-a' } }) }))
vi.mock('../documents/pdfEngine', () => ({ drawPdf: async () => undefined }))
vi.mock('../documents/ReferenceSelect', async () => await import('../documents/testingSelect'))
vi.mock('../documents/WarehouseSelect', () => ({
  WarehouseSelect: ({ ariaLabel, value, onChange }: { ariaLabel: string; value: string; onChange: (id: string, label: string) => void }) => (
    <select aria-label={ariaLabel} value={value} onChange={(event) => onChange(event.target.value, 'Əsas anbar')}>
      <option value="">-</option>
      <option value="w-1">Əsas anbar</option>
    </select>
  ),
}))
vi.mock('../metadata/useRecordNames', () => ({
  useRecordNames: () => ({ 'p-1': 'Süd 1 L' }),
  useRecordSummaries: () => ({ 'p-1': { name: 'Süd 1 L', code: null, unit: null } }),
}))

const person = (id: string, name: string, patch: object = {}) => ({ id, name, warehouseId: 'w-1', userId: null, isActive: true, ...patch })
const aysel = person('e-1', 'Aysel Məmmədova', { userId: 'u-1' })
const orxan = person('e-2', 'Orxan Quliyev')
const lale = person('e-3', 'Lalə Həsənova', { warehouseId: 'w-9' })

const owner = 'u-1.t-a'
const remembered = (who = owner) => parseChoice(storedChoice(who))

/** A phone, a low phone or a wide screen. */
function screenIs(kind: 'phone' | 'low' | 'wide') {
  vi.stubGlobal('matchMedia', (query: string) => ({
    matches:
      (query === 'screen and (max-width: 600px)' && kind !== 'wide') || (query === '(max-height: 699px)' && kind === 'low'),
    addEventListener: () => undefined,
    removeEventListener: () => undefined,
  }))
}

const employees = (...rows: object[]) => () => json(200, rows)

/** A stored draft that can be posted, and the list of employees. */
function draftApi(rows: object[] = [aysel, orxan, lale], more: Parameters<typeof stubApi>[0] = {}) {
  return stubApi({
    'GET /api/sales/invoices/i-1': () => json(200, stored()),
    'GET /api/identity/employees': employees(...rows),
    'POST /api/sales/invoices/i-1/post': () => json(200, posted({ employeeName: 'x' })),
    ...more,
  })
}

const openInvoice = () => wrap(<InvoiceForm id="i-1" onClose={() => undefined} />)
const button = (name: string | RegExp) => screen.getByRole('button', { name })
/** The one button a document has on a phone: the chosen name, which opens the list. */
const lineName = (name: string) => az['employee.folded'].replace('{name}', name)
const line = (name: string) => screen.findByRole('button', { name: lineName(name) })
const anyLine = () => screen.queryByRole('button', { name: new RegExp(`^${lineName('')}`) })

async function askToPost() {
  // "Post and close" is the post button a phone has in its bar; every form has it.
  fireEvent.click(within(screen.getByRole('toolbar')).getByRole('button', { name: az['form.action.postClose'] }))
  return within(await screen.findByRole('alertdialog'))
}

async function confirm() {
  const yes = within(screen.getByRole('alertdialog')).getByRole<HTMLButtonElement>('button', { name: az['journal.confirm.yes'] })
  await waitFor(() => expect(yes.disabled).toBe(false))
  fireEvent.click(yes)
}

beforeEach(() => {
  resetUnsavedChanges()
  localStorage.clear()
  Object.assign(session, { userId: 'u-1', permissions: ['*'] })
  screenIs('phone')
})

afterEach(() => {
  cleanup()
  vi.unstubAllGlobals()
  vi.restoreAllMocks()
})

describe('a refused name while there is no list of names (GH #1583)', () => {
  const refusal = () => json(409, { title: 'x', code: 'identity.employee_inactive' })

  async function refusedWith(list: () => Response | Promise<Response>) {
    rememberChoice(owner, 'e-2', 'Orxan Quliyev')
    const api = draftApi([], { 'GET /api/identity/employees': list, 'POST /api/sales/invoices/i-1/post': refusal })
    openInvoice()
    await screen.findByRole('toolbar')
    await askToPost()
    await confirm()
    return { api, names: within(await screen.findByRole('dialog', { name: az['employee.choose.sale'] })) }
  }

  it('opens the list before the names have come, and shows them when they do', async () => {
    const answers: Array<(response: Response) => void> = []
    const { names } = await refusedWith(() => new Promise<Response>((resolve) => answers.push(resolve)))

    expect(names.getByRole('alert')).toBeTruthy()
    // The refused name is not sent again.
    expect(remembered()?.id ?? null).toBeNull()
    for (const answer of answers) answer(json(200, [aysel, orxan]))
    expect(await names.findByRole('button', { name: 'Aysel Məmmədova' })).toBeTruthy()
  })

  it('says the names could not be read, and reads them again on request', async () => {
    let broken = true
    const { names } = await refusedWith(() => (broken ? json(500, { title: 'x' }) : json(200, [aysel])))

    const retry = await names.findByRole('button', { name: az['journal.retry'] })
    broken = false
    fireEvent.click(retry)
    expect(await names.findByRole('button', { name: 'Aysel Məmmədova' })).toBeTruthy()
  })
})

describe('the employee on a sales invoice (ERPCO-548)', () => {
  it('starts with the signed-in user, stands above the post button, is asked about and is sent', async () => {
    const api = draftApi()
    openInvoice()

    const chosen = await line('Aysel Məmmədova')
    // Inside the bar of the post button: the sum, then the name, then the button. No row of names (ERPCO-810).
    const foot = chosen.closest('.document-primary') as HTMLElement
    expect([...foot.children].slice(0, 2)).toEqual([foot.querySelector('.bar-sum'), chosen.parentElement])
    expect(screen.queryByRole('group', { name: az['employee.label'] })).toBeNull()

    fireEvent.click(chosen)
    fireEvent.click(within(screen.getByRole('dialog', { name: az['employee.choose.sale'] })).getByRole('button', { name: 'Orxan Quliyev' }))
    expect(await line('Orxan Quliyev')).toBeTruthy()

    const question = await askToPost()
    expect(question.getByText('Orxan Quliyev')).toBeTruthy()
    await confirm()

    await waitFor(() => expect(api.sent('POST', '/api/sales/invoices/i-1/post')).toHaveLength(1))
    expect(api.sent('POST', '/api/sales/invoices/i-1/post')[0].body).toEqual({ version: 3, employeeId: 'e-2' })
    expect(remembered()?.name).toBe('Orxan Quliyev')
  })

  it('keeps the last chosen name for the next document', async () => {
    rememberChoice(owner, 'e-2', 'Orxan Quliyev')
    draftApi()
    openInvoice()

    expect(await line('Orxan Quliyev')).toBeTruthy()
  })

  it('remembers for one user: another one on the same device starts with their own name', async () => {
    rememberChoice(owner, 'e-2', 'Orxan Quliyev')
    Object.assign(session, { userId: 'u-2' })
    draftApi([aysel, orxan, person('e-4', 'Nigar Əliyeva', { userId: 'u-2' })])
    openInvoice()

    expect(await line('Nigar Əliyeva')).toBeTruthy()
    expect(remembered(owner)?.id).toBe('e-2')
  })

  it('forgets a name that is no longer active', async () => {
    rememberChoice(owner, 'e-2', 'Orxan Quliyev')
    draftApi([aysel, { ...orxan, isActive: false }])
    openInvoice()

    await waitFor(() => expect(remembered()).toBeNull())
    fireEvent.click(await line('Aysel Məmmədova'))
    expect(within(screen.getByRole('dialog')).queryByRole('button', { name: 'Orxan Quliyev' })).toBeNull()
  })

  it('without the right to read employees there is no picker and no id is sent, not even a remembered one', async () => {
    rememberChoice(owner, 'e-2', 'Orxan Quliyev')
    Object.assign(session, { permissions: ['sales.read', 'sales.write', 'sales.post'] })
    const api = draftApi()
    openInvoice()

    await screen.findByRole('button', { name: az['form.action.postClose'] })
    const question = await askToPost()
    expect(question.queryByText(az['employee.label'])).toBeNull()
    await confirm()

    await waitFor(() => expect(api.sent('POST', '/api/sales/invoices/i-1/post')).toHaveLength(1))
    expect(api.sent('POST', '/api/sales/invoices/i-1/post')[0].body).toEqual({ version: 3 })
    expect(api.sent('GET', '/api/identity/employees')).toHaveLength(0)
    expect(screen.queryByRole('group', { name: az['employee.label'] })).toBeNull()
    expect(anyLine()).toBeNull()
  })

  it.each(['phone', 'low'] as const)('is one button on a %s screen, which opens the full list', async (kind) => {
    screenIs(kind)
    draftApi()
    openInvoice()

    fireEvent.click(await screen.findByRole('button', { name: az['employee.folded'].replace('{name}', 'Aysel Məmmədova') }))
    const sheet = within(screen.getByRole('dialog', { name: az['employee.choose.sale'] }))
    expect(sheet.queryByRole('button', { name: 'Lalə Həsənova' })).toBeNull()
    fireEvent.click(sheet.getByRole('button', { name: az['employee.others'] }))
    fireEvent.click(sheet.getByRole('button', { name: 'Lalə Həsənova' }))

    expect(screen.queryByRole('dialog')).toBeNull()
    expect(button(az['employee.folded'].replace('{name}', 'Lalə Həsənova'))).toBeTruthy()
  })

  it('is an ordinary field on a wide screen', async () => {
    screenIs('wide')
    const api = draftApi()
    openInvoice()

    const select = await screen.findByRole<HTMLSelectElement>('combobox', { name: az['employee.label'] })
    expect(select.value).toBe('e-1')
    fireEvent.change(select, { target: { value: 'e-3' } })
    await askToPost()
    await confirm()

    await waitFor(() => expect(api.sent('POST', '/api/sales/invoices/i-1/post')).toHaveLength(1))
    expect(api.sent('POST', '/api/sales/invoices/i-1/post')[0].body).toEqual({ version: 3, employeeId: 'e-3' })
  })

  it('opens the list when the post is refused for the name, and the next name is a new request', async () => {
    rememberChoice(owner, 'e-2', 'Orxan Quliyev')
    let refused = true
    const api = draftApi([aysel, orxan], {
      'POST /api/sales/invoices/i-1/post': () => {
        if (!refused) return json(200, posted())
        refused = false
        return json(409, { title: 'Inactive', code: 'identity.employee_inactive' })
      },
    })
    openInvoice()
    // The remembered name stands before the list is read, and a refusal offers other names only once it is.
    fireEvent.click(await line('Orxan Quliyev'))
    const names = await screen.findByRole('dialog', { name: az['employee.choose.sale'] })
    await within(names).findByRole('button', { name: 'Aysel Məmmədova' })
    fireEvent.keyDown(names, { key: 'Escape' })
    await waitFor(() => expect(screen.queryByRole('dialog')).toBeNull())
    await askToPost()
    await confirm()

    const sheet = within(await screen.findByRole('dialog', { name: az['employee.choose.sale'] }))
    expect(sheet.getByRole('alert').textContent).toBe(az['employee.refused.inactive'].replace('{name}', 'Orxan Quliyev'))
    expect(remembered()).toBeNull()
    fireEvent.click(sheet.getByRole('button', { name: 'Aysel Məmmədova' }))
    await askToPost()
    await confirm()

    await waitFor(() => expect(api.sent('POST', '/api/sales/invoices/i-1/post')).toHaveLength(2))
    const [first, second] = api.sent('POST', '/api/sales/invoices/i-1/post')
    expect(second.body).toEqual({ version: 3, employeeId: 'e-1' })
    expect(second.key).not.toBe(first.key)
  })

  it('shows the name of a posted invoice and offers no choice', async () => {
    stubApi({
      'GET /api/sales/invoices/i-1': () => json(200, posted({ employeeId: 'e-2', employeeName: 'Orxan Quliyev' })),
      'GET /api/identity/employees': employees(aysel, orxan),
    })
    openInvoice()

    const field = await screen.findByRole<HTMLInputElement>('textbox', { name: az['employee.label'] })
    expect(field.value).toBe('Orxan Quliyev')
    expect(field.readOnly).toBe(true)
    expect(screen.queryByRole('group', { name: az['employee.label'] })).toBeNull()
    expect(anyLine()).toBeNull()
  })
})

describe('a user with no employee record (ERPCO-548)', () => {
  const others = [orxan]

  it('is asked once; after "Later" the e-mail part before @ stands and no id is sent', async () => {
    const api = draftApi(others)
    openInvoice()

    const question = within(await screen.findByRole('dialog', { name: az['employee.name.title'] }))
    fireEvent.click(question.getByRole('button', { name: az['employee.name.later'] }))

    expect(await line('kassa.nizami')).toBeTruthy()
    expect((await askToPost()).getByText('kassa.nizami')).toBeTruthy()
    await confirm()
    await waitFor(() => expect(api.sent('POST', '/api/sales/invoices/i-1/post')).toHaveLength(1))
    expect(api.sent('POST', '/api/sales/invoices/i-1/post')[0].body).toEqual({ version: 3 })

    cleanup()
    draftApi(others)
    openInvoice()
    expect(await line('kassa.nizami')).toBeTruthy()
    expect(screen.queryByRole('dialog')).toBeNull()
  })

  it('saves the typed name and chooses it', async () => {
    const api = draftApi(others, {
      'POST /api/identity/employees/own': () => json(201, person('e-7', 'Kassa, Nizami', { userId: 'u-1' })),
    })
    openInvoice()

    const question = within(await screen.findByRole('dialog', { name: az['employee.name.title'] }))
    fireEvent.change(question.getByRole('textbox', { name: az['employee.name.field'] }), { target: { value: ' Kassa, Nizami ' } })
    fireEvent.click(question.getByRole('button', { name: az['form.action.save'] }))

    await waitFor(() => expect(screen.queryByRole('dialog')).toBeNull())
    expect(api.sent('POST', '/api/identity/employees/own')[0].body).toEqual({ name: 'Kassa, Nizami' })
    await askToPost()
    await confirm()
    await waitFor(() => expect(api.sent('POST', '/api/sales/invoices/i-1/post')).toHaveLength(1))
    expect(api.sent('POST', '/api/sales/invoices/i-1/post')[0].body).toEqual({ version: 3, employeeId: 'e-7' })
  })
})

describe('the other forms (ERPCO-548)', () => {
  it('a return names who takes it and says who sold', async () => {
    screenIs('wide')
    draftApi()
    wrap(
      <CreditNoteForm
        invoice={posted({ employeeName: 'Orxan Quliyev' })}
        keys={new ActionKeys()}
        onBack={() => undefined}
        onCreated={() => undefined}
      />,
    )

    expect((await screen.findByRole<HTMLSelectElement>('combobox', { name: az['employee.label'] })).value).toBe('e-1')
    expect(
      screen.getByText(az['employee.soldByLine'].replace('{name}', 'Orxan Quliyev').replace('{number}', 'INV/2026/000001')),
    ).toBeTruthy()
  })

  it('a stock document carries the chosen name', async () => {
    rememberChoice(owner, 'e-2', 'Orxan Quliyev')
    const api = draftApi([aysel, orxan, lale], {
      'POST /api/inventory/issues': () => json(201, { documentId: 'd-1', movements: [], employeeName: 'Orxan Quliyev' }),
    })
    wrap(<StockPostingForm kind="issue" onClose={() => undefined} />)

    fireEvent.change(screen.getByRole('combobox', { name: az['form.field.warehouse'] }), { target: { value: 'w-1' } })
    // A phone has no empty line: the button under the table adds it (ERPCO-946).
    fireEvent.click(screen.getByLabelText(az['count.find.add']))
    fireEvent.change(screen.getByLabelText(`${az['posting.quantity']} (sətir 1)`), { target: { value: '2' } })
    // Inside the bar of the post button: how many lines there are (an issue has no cost before it is posted), then the name.
    const chosen = await line('Orxan Quliyev')
    const foot = chosen.closest('.document-primary') as HTMLElement
    expect(foot.firstElementChild!.textContent).toBe(az['form.bar.lines'].replace('{n}', '1'))
    // The list has this warehouse's names first; the rest are behind a button.
    fireEvent.click(chosen)
    const sheet = within(screen.getByRole('dialog', { name: az['employee.choose'] }))
    expect(sheet.queryByRole('button', { name: 'Lalə Həsənova' })).toBeNull()
    fireEvent.click(await sheet.findByRole('button', { name: 'Aysel Məmmədova' }))
    fireEvent.click(await line('Aysel Məmmədova'))
    fireEvent.click(within(screen.getByRole('dialog')).getByRole('button', { name: 'Orxan Quliyev' }))
    expect((await askToPost()).getByText('Orxan Quliyev')).toBeTruthy()
    await confirm()

    await waitFor(() => expect(api.sent('POST', '/api/inventory/issues')).toHaveLength(1))
    expect(api.sent('POST', '/api/inventory/issues')[0].body).toMatchObject({ employeeId: 'e-2' })
    const field = await screen.findByRole<HTMLInputElement>('textbox', { name: az['employee.label'] })
    expect(field.value).toBe('Orxan Quliyev')
  })

  it('a post from the list asks about the chosen name and sends it', async () => {
    screenIs('wide')
    rememberChoice(owner, 'e-2', 'Orxan Quliyev')
    const api = draftApi([aysel, orxan], { 'GET /api/sales/invoices': () => json(200, [stored()]) })
    wrap(<DocumentJournal kind="invoice" />)

    fireEvent.click((await screen.findByText('Demo Müştəri MMC')).closest('tr') as HTMLElement)
    fireEvent.click(within(screen.getByRole('toolbar')).getByRole('button', { name: az['journal.action.post'] }))
    expect(await within(screen.getByRole('alertdialog')).findByText('Orxan Quliyev')).toBeTruthy()
    await confirm()

    await waitFor(() => expect(api.sent('POST', '/api/sales/invoices/i-1/post')).toHaveLength(1))
    expect(api.sent('POST', '/api/sales/invoices/i-1/post')[0].body).toEqual({ version: 3, employeeId: 'e-2' })
  })

  it('a post from the list that is refused for the name opens the list, and posts under the one chosen there', async () => {
    screenIs('wide')
    let posts = 0
    const api = draftApi([aysel, orxan], {
      'GET /api/sales/invoices': () => json(200, [stored()]),
      // Switched off after the list was read: the server knows first.
      'GET /api/identity/employees': () => json(200, [{ ...aysel, isActive: posts === 0 }, orxan]),
      'POST /api/sales/invoices/i-1/post': () =>
        ++posts === 1 ? json(409, { title: 'Switched off', code: 'identity.employee_inactive' }) : json(200, posted()),
    })
    wrap(<DocumentJournal kind="invoice" />)
    const toolbarPost = () => within(screen.getByRole('toolbar')).getByRole('button', { name: az['journal.action.post'] })

    fireEvent.click((await screen.findByText('Demo Müştəri MMC')).closest('tr') as HTMLElement)
    fireEvent.click(toolbarPost())
    expect(await within(screen.getByRole('alertdialog')).findByText('Aysel Məmmədova')).toBeTruthy()
    await confirm()

    const list = within(await screen.findByRole('dialog'))
    expect(list.getByRole('alert').textContent).toContain('Aysel Məmmədova')
    await waitFor(() => expect(list.queryByRole('button', { name: 'Aysel Məmmədova' })).toBeNull())
    fireEvent.click(list.getByRole('button', { name: 'Orxan Quliyev' }))
    fireEvent.click(toolbarPost())
    expect(await within(screen.getByRole('alertdialog')).findByText('Orxan Quliyev')).toBeTruthy()
    await confirm()

    await waitFor(() => expect(api.sent('POST', '/api/sales/invoices/i-1/post')).toHaveLength(2))
    expect(api.sent('POST', '/api/sales/invoices/i-1/post')[1].body).toEqual({ version: 3, employeeId: 'e-2' })
  })

  it('a stock count carries the chosen name', async () => {
    rememberChoice(owner, 'e-2', 'Orxan Quliyev')
    const count = { id: 'c-1', warehouseId: 'w-1', status: 'draft', lines: [{ productId: 'p-1', countedQuantity: '3.0000' }] }
    const api = draftApi([aysel, orxan], {
      // The warehouse read of the question (ERPCO-805): nothing there.
      'GET /api/metadata/records/product': () => json(200, { items: [], nextCursor: null }),
      'GET /api/inventory/counts/c-1': () => json(200, count),
      'PUT /api/inventory/counts/c-1/lines': () => json(200, count),
      'POST /api/inventory/counts/c-1/post': () => json(200, { ...count, status: 'posted', employeeName: 'Orxan Quliyev' }),
    })
    wrap(<CountForm id="c-1" onClose={() => undefined} />)

    expect(await line('Orxan Quliyev')).toBeTruthy()
    // "Post" keeps the count on screen, so what it shows afterwards can be read.
    fireEvent.click(within(screen.getByRole('toolbar')).getByRole('button', { name: az['journal.action.post'] }))
    await confirm()

    await waitFor(() => expect(api.sent('POST', '/api/inventory/counts/c-1/post')).toHaveLength(1))
    expect(api.sent('POST', '/api/inventory/counts/c-1/post')[0].body).toEqual({ employeeId: 'e-2' })
    const field = await screen.findByRole<HTMLInputElement>('textbox', { name: az['employee.label'] })
    expect(field.value).toBe('Orxan Quliyev')
  })
})

describe('what the device remembers goes with the session (ERPCO-548)', () => {
  const inAz = (node: React.ReactNode) =>
    render(
      <IntlProvider locale="az" messages={az} defaultLocale="en">
        {node}
      </IntlProvider>,
    )

  it('a full storage still takes another name', () => {
    rememberChoice(owner, 'e-2', 'Orxan Quliyev')
    vi.spyOn(Storage.prototype, 'setItem').mockImplementation(() => {
      throw new DOMException('full', 'QuotaExceededError')
    })
    rememberChoice(owner, 'e-3', 'Lalə Həsənova')
    expect(remembered()?.name).toBe('Lalə Həsənova')
    forgetEmployeeChoices()
    expect(remembered()).toBeNull()
  })

  it('sign-out forgets it', () => {
    rememberChoice(owner, 'e-2', 'Orxan Quliyev')
    const submit = vi.spyOn(HTMLFormElement.prototype, 'requestSubmit').mockImplementation(() => undefined)
    const user = { userId: 'u-1', email: 'ana@example.az', tenantId: 't-a', permissions: [] }
    inAz(<SessionBar user={user} themeChoice="auto" onChooseTheme={() => undefined} />)

    fireEvent.click(button(az['user.menu'].replace('{email}', user.email)))
    fireEvent.click(screen.getByRole('menuitem', { name: az['user.signOut'] }))

    expect(submit).toHaveBeenCalledTimes(1)
    expect(remembered()).toBeNull()
  })

  it('a company switch forgets it', async () => {
    rememberChoice(owner, 'e-2', 'Orxan Quliyev')
    vi.stubGlobal('location', { ...window.location, reload: vi.fn(), assign: vi.fn() })
    vi.stubGlobal(
      'fetch',
      vi.fn(async (input: RequestInfo | URL) =>
        String(input) === '/bff/tenant'
          ? new Response(null, { status: 204 })
          : json(200, [
              { tenantId: 't-a', name: 'Xəzər' },
              { tenantId: 't-b', name: 'Abşeron' },
            ]),
      ),
    )
    inAz(<TenantSwitcher user={{ userId: 'u-1', email: 'ana@example.az', tenantId: 't-a', permissions: [] }} />)

    fireEvent.click(await screen.findByRole('button', { name: /Xəzər/ }))
    fireEvent.click(await screen.findByRole('menuitemradio', { name: 'Abşeron' }))

    await waitFor(() => expect(remembered()).toBeNull())
  })
})
