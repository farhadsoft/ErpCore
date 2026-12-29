import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react'
import { IntlProvider } from 'react-intl'
import { afterEach, describe, expect, it, vi } from 'vitest'
import az from '../locales/az.json'
import { ALL_ITEMS } from '../navigation'
import { hasUnsavedChanges, resetUnsavedChanges } from '../unsaved'
import { ChartOfAccounts } from './ChartOfAccounts'

const session = vi.hoisted(() => ({ permissions: ['ledger.read', 'ledger.manage'] }))
vi.mock('../auth/AuthProvider', () => ({
  useAuth: () => ({ user: { userId: 'u-1', email: 'a@example.com', tenantId: 't-a', permissions: session.permissions } }),
}))

const json = (body: unknown, status = 200) =>
  new Response(JSON.stringify(body), { status, headers: { 'Content-Type': 'application/json' } })

type Call = { method: string; path: string; body: unknown }

/** Answers every request through `answer`, and keeps what was asked. */
function stubApi(answer: (call: Call) => Response) {
  const calls: Call[] = []
  vi.stubGlobal(
    'fetch',
    vi.fn(async (input: RequestInfo | URL, init?: RequestInit) => {
      const call = {
        method: init?.method ?? 'GET',
        path: new URL(String(input), 'http://localhost').pathname,
        body: init?.body ? (JSON.parse(String(init.body)) as unknown) : undefined,
      }
      calls.push(call)
      return answer(call)
    }),
  )
  return {
    writes: () => calls.filter((call) => call.method !== 'GET'),
    reads: () => calls.filter((call) => call.method === 'GET'),
  }
}

const account = (code: string, extra: object = {}) => ({
  id: `id-${code}`,
  code,
  name: `Hesab adı ${code}`,
  type: 'asset',
  parentCode: null,
  isActive: true,
  ...extra,
})

const chart = [account('22'), account('221', { parentCode: '22', isActive: false }), account('601', { type: 'revenue' })]

function show() {
  render(
    <IntlProvider locale="az" messages={az} defaultLocale="en">
      <ChartOfAccounts />
    </IntlProvider>,
  )
}

const button = (name: string | RegExp) => screen.getByRole('button', { name })
const rows = () => Array.from(document.querySelectorAll<HTMLTableRowElement>('tbody tr'))
const cells = (row: HTMLElement) =>
  within(row)
    .getAllByRole('cell')
    .map((cell) => cell.textContent)
const dialog = () => screen.getByRole('dialog')
const field = (label: string) => within(dialog()).getByLabelText<HTMLInputElement>(label)
const type = (label: string, value: string) => fireEvent.change(field(label), { target: { value } })
const loaded = () => waitFor(() => expect(rows()).toHaveLength(3))

describe('chart of accounts (ERPCO-252)', () => {
  it('offers neither a new account nor an edit to a member who may only read the chart', async () => {
    session.permissions = ['ledger.read']
    stubApi(() => json([{ code: '101', name: 'Kassa', type: 'asset', parentCode: null, isActive: true }]))
    render(
      <IntlProvider locale="az" messages={az} defaultLocale="en">
        <ChartOfAccounts />
      </IntlProvider>,
    )

    expect(await screen.findByRole('cell', { name: '101' })).toBeTruthy()
    expect(screen.queryByRole('button')).toBeNull()
    session.permissions = ['ledger.read', 'ledger.manage']
  })

  afterEach(() => {
    cleanup()
    vi.unstubAllGlobals()
    resetUnsavedChanges()
  })

  it('has its own place in the navigation', () => {
    expect(ALL_ITEMS.find((item) => item.id === 'settings.accounts')?.dest).toEqual({ view: 'accounts' })
  })

  it('lists code, name, type, parent and whether the account is in use', async () => {
    stubApi(() => json(chart))
    show()
    await loaded()

    expect(rows().map(cells)).toEqual([
      ['22', 'Hesab adı 22', az['accounts.type.asset'], '—', az['accounts.active']],
      ['221', 'Hesab adı 221', az['accounts.type.asset'], '22', az['accounts.inactive']],
      ['601', 'Hesab adı 601', az['accounts.type.revenue'], '—', az['accounts.active']],
    ])
  })

  it('adds an account with the typed code, name, type and parent, then reads the chart again', async () => {
    const api = stubApi((call) => (call.method === 'POST' ? json(account('222'), 201) : json(chart)))
    show()
    await loaded()

    fireEvent.click(button(`+ ${az['journal.action.create']}`))
    type(az['accounts.code'], ' 222 ')
    type(az['accounts.name'], 'Yeni hesab')
    type(az['accounts.type'], 'expense')
    type(az['accounts.parent'], '22')
    fireEvent.click(await screen.findByRole('option', { name: '22 Hesab adı 22' }))
    fireEvent.click(button(az['settings.save']))

    await waitFor(() => expect(screen.queryByRole('dialog')).toBeNull())
    expect(api.writes()).toEqual([
      {
        method: 'POST',
        path: '/api/ledger/accounts',
        body: { code: '222', name: 'Yeni hesab', type: 'expense', parentCode: '22' },
      },
    ])
    await waitFor(() => expect(api.reads()).toHaveLength(2))
  })

  it('refuses to save a parent that was typed but not chosen', async () => {
    const api = stubApi((call) => (call.method === 'POST' ? json(account('102'), 201) : json(chart)))
    show()
    await loaded()

    fireEvent.click(button(`+ ${az['journal.action.create']}`))
    type(az['accounts.code'], '102')
    type(az['accounts.name'], 'Yeni hesab')
    type(az['accounts.parent'], '22')
    fireEvent.click(button(az['settings.save']))

    expect((await within(dialog()).findByRole('alert')).textContent).toBe(az['accounts.parentNotChosen'])
    expect(field(az['accounts.parent']).getAttribute('aria-invalid')).toBe('true')
    expect(field(az['accounts.parent']).value).toBe('22')
    expect(api.writes()).toEqual([])

    // An emptied box is a plain "no parent" again.
    type(az['accounts.parent'], '')
    fireEvent.click(button(az['settings.save']))
    await waitFor(() => expect(api.writes()).toHaveLength(1))
    expect(api.writes()[0].body).toMatchObject({ code: '102', parentCode: null })
  })

  it.each([
    ['/code', az['accounts.code'], az['accounts.refused.code']],
    ['/name', az['accounts.name'], az['accounts.refused.name']],
    ['/type', az['accounts.type'], az['accounts.refused.type']],
  ])('says in the app language what is wrong with %s, marks that field and keeps what was typed', async (pointer, marked, said) => {
    stubApi((call) =>
      call.method === 'POST'
        ? json({ title: 'Refused by the server.', code: 'ledger.account_invalid', errors: { [pointer]: ['Invalid value.'] } }, 400)
        : json(chart),
    )
    show()
    await loaded()

    fireEvent.click(button(`+ ${az['journal.action.create']}`))
    type(az['accounts.code'], '22')
    type(az['accounts.name'], 'Təkrar')
    fireEvent.click(button(az['settings.save']))

    expect((await within(dialog()).findByRole('alert')).textContent).toBe(said)
    for (const label of [az['accounts.code'], az['accounts.name'], az['accounts.type']]) {
      expect(field(label).getAttribute('aria-invalid')).toBe(label === marked ? 'true' : null)
    }
    expect(field(az['accounts.name']).value).toBe('Təkrar')
  })

  it.each([
    ['22', '22 kodu artıq «Hesab adı 22» hesabındadır. Başqa kod yazın.'],
    // Added by someone else after the chart was read, so its name is not known here.
    ['777', '777 kodlu hesab artıq var. Başqa kod yazın.'],
  ])('names the code that is taken and the account that has it: %s (GH #1655)', async (code, said) => {
    stubApi((call) => (call.method === 'POST' ? json({ title: 'Refused by the server.', code: 'ledger.code_taken' }, 409) : json(chart)))
    show()
    await loaded()

    fireEvent.click(button(`+ ${az['journal.action.create']}`))
    type(az['accounts.code'], code)
    type(az['accounts.name'], 'Yeni')
    fireEvent.click(button(az['settings.save']))

    expect((await within(dialog()).findByRole('alert')).textContent).toBe(said)
    expect(field(az['accounts.code']).getAttribute('aria-invalid')).toBe('true')
  })

  it('names the parent account that is not in the chart (GH #1655)', async () => {
    stubApi((call) =>
      call.method === 'POST'
        ? json({ title: 'Refused by the server.', code: 'ledger.account_invalid', errors: { '/parentCode': ['Invalid value.'] } }, 400)
        : json(chart),
    )
    show()
    await loaded()

    fireEvent.click(button(`+ ${az['journal.action.create']}`))
    type(az['accounts.code'], '222')
    type(az['accounts.name'], 'Yeni')
    type(az['accounts.parent'], '22')
    fireEvent.click(await screen.findByRole('option', { name: '22 Hesab adı 22' }))
    fireEvent.click(button(az['settings.save']))

    expect((await within(dialog()).findByRole('alert')).textContent).toContain('22 kodlu üst hesab hesablar planında yoxdur.')
    expect(field(az['accounts.parent']).getAttribute('aria-invalid')).toBe('true')
  })

  it('edits the name and whether the account is active; code, type and parent stay as they are', async () => {
    const api = stubApi((call) => (call.method === 'PUT' ? json(account('221')) : json(chart)))
    show()
    await loaded()

    fireEvent.click(button('221'))
    expect(field(az['accounts.code']).readOnly).toBe(true)
    expect(field(az['accounts.type']).readOnly).toBe(true)
    expect(field(az['accounts.parent']).readOnly).toBe(true)
    type(az['accounts.name'], 'Dəyişdi')
    fireEvent.click(field(az['accounts.active']))
    fireEvent.click(button(az['settings.save']))

    await waitFor(() => expect(screen.queryByRole('dialog')).toBeNull())
    expect(api.writes()).toEqual([
      { method: 'PUT', path: '/api/ledger/accounts/221', body: { name: 'Dəyişdi', isActive: true } },
    ])
  })

  it('warns, only while an active account is being switched off, that automatic entries using it will be refused', async () => {
    stubApi(() => json(chart))
    show()
    await loaded()

    fireEvent.click(button('22'))
    expect(screen.queryByText(az['accounts.deactivateWarning'])).toBeNull()
    fireEvent.click(field(az['accounts.active']))
    expect(screen.getByText(az['accounts.deactivateWarning'])).toBeTruthy()
    fireEvent.click(field(az['accounts.active']))
    expect(screen.queryByText(az['accounts.deactivateWarning'])).toBeNull()

    fireEvent.click(button(az['journal.confirm.cancel']))
    fireEvent.click(button('221'))
    expect(screen.queryByText(az['accounts.deactivateWarning'])).toBeNull()
  })

  it('puts a code with a slash into the address safely', async () => {
    const api = stubApi((call) => (call.method === 'PUT' ? json(account('a/1')) : json([account('a/1')])))
    show()
    fireEvent.click(await screen.findByRole('button', { name: 'a/1' }))
    fireEvent.click(button(az['settings.save']))

    await waitFor(() => expect(api.writes()).toHaveLength(1))
    expect(api.writes()[0].path).toBe('/api/ledger/accounts/a%2F1')
  })

  it('holds a typed but unsaved account against a reload, and lets it go when cancelled', async () => {
    stubApi(() => json(chart))
    show()
    await loaded()

    fireEvent.click(button(`+ ${az['journal.action.create']}`))
    expect(hasUnsavedChanges()).toBe(false)
    type(az['accounts.name'], 'Yarımçıq')
    await waitFor(() => expect(hasUnsavedChanges()).toBe(true))

    fireEvent.click(button(az['journal.confirm.cancel']))

    await waitFor(() => expect(hasUnsavedChanges()).toBe(false))
    expect(screen.queryByRole('dialog')).toBeNull()
  })

  it('says a user may not change accounts when saving is refused', async () => {
    stubApi((call) => (call.method === 'GET' ? json(chart) : json({ title: 'Access denied' }, 403)))
    show()
    await loaded()

    fireEvent.click(button('22'))
    fireEvent.click(button(az['settings.save']))

    expect((await within(dialog()).findByRole('alert')).textContent).toBe(az['accounts.forbiddenChange'])
  })

  it('refuses a user without the permission to read the ledger', async () => {
    stubApi(() => json({ title: 'Access denied' }, 403))
    show()

    expect((await screen.findByRole('alert')).textContent).toBe(az['trialBalance.forbidden'])
    expect(screen.queryByRole('button', { name: `+ ${az['journal.action.create']}` })).toBeNull()
  })

  it('offers to try again after a failure', async () => {
    let fail = true
    stubApi(() => (fail ? json({ title: 'Server is busy.', code: 'server.busy' }, 503) : json(chart)))
    show()
    expect((await screen.findByRole('alert')).textContent).toContain('Server is busy.')

    fail = false
    fireEvent.click(button(az['journal.retry']))

    await loaded()
  })
})
