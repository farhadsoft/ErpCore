import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react'
import { IntlProvider } from 'react-intl'
import { afterEach, beforeEach, describe, expect, it, onTestFinished, vi } from 'vitest'
import { json } from '../documents/testing'
import en from '../locales/en.json'
import { resetUnsavedChanges } from '../unsaved'
import { watchScrolling } from '../testingScroll'
import type { Member } from './api'
import { Members } from './Members'
import { GIVEN, membersApi } from './testing'

/* Workers without email (ERPCO-782). */

const permissions = vi.hoisted(() => ({ current: ['identity.members.manage'] as string[] }))
vi.mock('../auth/AuthProvider', () => ({
  useAuth: () => ({ user: { userId: 'u-m-admin', email: 'admin@example.az', tenantId: 't-m', permissions: permissions.current } }),
}))

const ROLES = [
  { id: 'r-1', name: 'Admin', permissions: ['*'] },
  { id: 'r-5', name: 'Cashier', permissions: ['sales.read', 'sales.write', 'payments.write'] },
  { id: 'r-7', name: 'Shop expenses', permissions: ['payments.shop_expense'] },
  { id: 'r-8', name: 'Accountant', permissions: ['payments.write', 'payments.out'] },
  { id: 'r-6', name: 'Manager of people', permissions: ['identity.members.manage'] },
  { id: 'r-2', name: 'Sales', permissions: ['sales.read'] },
]

const worker = (over: Partial<NonNullable<Member['worker']>> = {}): Partial<Member> => ({
  email: 'kassir1@482915',
  roles: ['Cashier'],
  worker: {
    personName: 'Nigar Əliyeva',
    passwordGivenBy: 'admin@example.az',
    passwordGivenAt: '2026-12-27T12:00:00Z',
    firstPasswordUnused: true,
    validUntil: '2027-01-03',
    mayGiveNewPassword: true,
    ...over,
  },
})

/** The admin holds everything, so that no role is out of their reach. */
const setup = (answers: Parameters<typeof membersApi>[0] = {}, row: Partial<Member> = worker()) =>
  membersApi(
    { roles: () => json(200, ROLES), code: () => json(200, { code: '482915' }), ...answers },
    { 'm-sales': row },
  )

const renderMembers = () =>
  render(
    <IntlProvider locale="en" messages={en} defaultLocale="en">
      <Members userId="u-m-admin" />
    </IntlProvider>,
  )

const workerRow = async () => (await screen.findByText('kassir1@482915')).closest('tr') as HTMLTableRowElement

async function newWorker() {
  await workerRow()
  fireEvent.click(screen.getByRole('button', { name: en['members.worker.new'] }))
  return screen.findByRole('dialog')
}

const type = (dialog: HTMLElement, label: string, value: string) =>
  fireEvent.change(within(dialog).getByLabelText(label), { target: { value } })

const noLimit = (dialog: HTMLElement) =>
  fireEvent.click(within(dialog).getByRole('radio', { name: new RegExp(`^${en['members.worker.limit.none']}`) }))

const create = (dialog: HTMLElement) =>
  fireEvent.click(within(dialog).getByRole('button', { name: en['members.worker.create'] }))

describe('Members: workers without email (ERPCO-782)', () => {
  beforeEach(() => {
    resetUnsavedChanges()
    permissions.current = ['identity.members.manage']
  })
  afterEach(() => {
    cleanup()
    vi.unstubAllGlobals()
    vi.restoreAllMocks()
  })

  it('shows who a worker is, the unused password and the company code, and finds them by name', async () => {
    setup()
    renderMembers()

    const row = await workerRow()
    expect(within(row).getByText('Nigar Əliyeva')).toBeTruthy()
    expect(within(row).getByText(/First password given by admin@example\.az/)).toBeTruthy()
    expect(await within(row).findByText(/Not signed in yet · password valid until/)).toBeTruthy()
    expect(within(row).getByRole('button', { name: 'New first password for kassir1@482915' })).toBeTruthy()
    expect(screen.getByText('482915')).toBeTruthy()

    fireEvent.change(screen.getByLabelText(en['members.filter.search']), { target: { value: 'nigar' } })
    expect(screen.queryByText('admin@example.az')).toBeNull()
    expect(screen.getByText('kassir1@482915')).toBeTruthy()
    // İ and i are one letter to a search.
    fireEvent.change(screen.getByLabelText(en['members.filter.search']), { target: { value: 'NİGAR' } })
    expect(screen.getByText('kassir1@482915')).toBeTruthy()
  })

  it('offers no new worker, no new password and no company code to a user who may not manage members', async () => {
    permissions.current = []
    setup()
    renderMembers()

    const row = await workerRow()
    expect(screen.queryByRole('button', { name: en['members.worker.new'] })).toBeNull()
    expect(within(row).queryByRole('button', { name: /New first password/ })).toBeNull()
    expect(screen.queryByText('482915')).toBeNull()
  })

  it('names the worker in a refused new password', async () => {
    setup({ firstPassword: () => json(403, { code: 'identity.worker_password_not_allowed', title: 'No.' }) })
    renderMembers()
    const row = await workerRow()

    fireEvent.click(within(row).getByRole('button', { name: 'New first password for kassir1@482915' }))
    fireEvent.click(screen.getByRole('button', { name: en['members.password.ask.confirm'] }))

    const refusal = en['members.password.error.notAllowed'].replace('{name}', 'kassir1@482915')
    expect(await screen.findByText(refusal)).toBeTruthy()
  })

  it('says the password has expired, and offers none the server would not give', async () => {
    setup({}, worker({ validUntil: '2026-12-26', mayGiveNewPassword: false }))
    renderMembers()

    const row = await workerRow()
    expect(await within(row).findByText(en['members.worker.expired'])).toBeTruthy()
    expect(within(row).queryByRole('button', { name: /New first password/ })).toBeNull()
  })

  it('lists everything it can see is wrong at once, sends nothing and keeps what was typed', async () => {
    const api = setup()
    renderMembers()
    const dialog = await newWorker()

    // Roles that administer are not offered; Cashier is ticked, so the warehouses start at the chosen ones.
    expect(within(dialog).queryByRole('checkbox', { name: en['members.role.admin'] })).toBeNull()
    expect(within(dialog).queryByRole('checkbox', { name: 'Manager of people' })).toBeNull()
    expect((within(dialog).getByRole('checkbox', { name: en['members.role.cashier'] }) as HTMLInputElement).checked).toBe(true)
    expect((within(dialog).getByRole('radio', { name: /Only chosen warehouses/ }) as HTMLInputElement).checked).toBe(true)

    type(dialog, en['members.worker.userName'], 'Kassir1')
    create(dialog)

    const alert = await within(dialog).findByRole('alert')
    expect(within(alert).getAllByRole('button').map((item) => item.textContent)).toEqual([
      'First and last name: empty. Type the worker’s name.',
      'User name: “kassir1” is already taken (Nigar Əliyeva). Type another, for example kassir2.',
      'Warehouses: none is chosen. Tick at least one, or choose all warehouses.',
      en['members.worker.fault.limitNone'],
    ])
    fireEvent.click(within(alert).getByRole('button', { name: /User name/ }))
    expect(document.activeElement).toBe(within(dialog).getByLabelText(en['members.worker.userName']))
    expect((within(dialog).getByLabelText(en['members.worker.userName']) as HTMLInputElement).value).toBe('Kassir1')
    expect(api.posts()).toEqual([])
  })

  it('brings the refusal into view when only the warehouse is missing, and leads to a warehouse, not to "all"', async () => {
    const scrolling = watchScrolling()
    onTestFinished(scrolling.restore)
    setup()
    renderMembers()
    const dialog = await newWorker()
    type(dialog, en['members.worker.personName'], 'Aysel Quliyeva')
    type(dialog, en['members.worker.userName'], 'kassir3')
    create(dialog)

    const alert = await within(dialog).findByRole('alert')
    expect(scrolling.scrolled).toHaveBeenCalledWith(alert)
    expect(document.activeElement).toBe(alert)

    fireEvent.click(within(alert).getByRole('button', { name: /Warehouses/ }))
    const ticks = within(dialog.querySelector<HTMLElement>('[data-field="warehouseIds"]')!).getAllByRole('checkbox')
    expect(document.activeElement).toBe(ticks[0])
  })

  it('asks for a warehouse where none would be refused, not what the person would fail to see', async () => {
    setup()
    renderMembers()
    const dialog = await newWorker()

    expect(within(dialog).getByRole('note').textContent).toBe(en['members.scope.chooseOne'])
  })

  it.each([
    ['ay sel', 'User name: a space cannot be used. Type a–z, digits, dot, underscore, hyphen.'],
    ['ay sel!', 'User name: a space and “!” cannot be used. Type a–z, digits, dot, underscore, hyphen.'],
  ])('names a space in the user name in words: %s', async (typed, said) => {
    setup()
    renderMembers()
    const dialog = await newWorker()
    type(dialog, en['members.worker.personName'], 'Aysel Quliyeva')
    type(dialog, en['members.worker.userName'], typed)
    fireEvent.click(within(dialog).getByRole('radio', { name: /All warehouses/ }))
    noLimit(dialog)
    create(dialog)

    const alert = await within(dialog).findByRole('alert')
    expect(within(alert).getByRole('button').textContent).toBe(said)
  })

  const oneShop = () => json(200, [{ id: 'w-1', code: 'WH-1', name: 'Mağaza', isActive: true }])

  it('starts a cashier at the only warehouse, ticked, and sends that limit (decision of 28 Dec)', async () => {
    const api = setup({ warehouses: oneShop })
    renderMembers()
    const dialog = await newWorker()

    expect((within(dialog).getByRole('radio', { name: /Only chosen warehouses/ }) as HTMLInputElement).checked).toBe(true)
    expect((within(dialog).getByRole('checkbox', { name: /Mağaza/ }) as HTMLInputElement).checked).toBe(true)

    type(dialog, en['members.worker.personName'], 'Aysel Quliyeva')
    type(dialog, en['members.worker.userName'], 'kassir3')
    noLimit(dialog)
    create(dialog)

    await screen.findByRole('dialog', { name: en['members.password.title.new'] })
    expect(api.posts()[0].body).toEqual({
      personName: 'Aysel Quliyeva',
      userName: 'kassir3',
      roles: ['Cashier'],
      restrictLocations: true,
      warehouseIds: ['w-1'],
    })
  })

  it.each([
    ['Cashier', { restrictLocations: true, warehouseIds: ['w-1'] }],
    ['Sales', {}],
  ])('invites a %s to a one-warehouse company with the matching limit', async (role, limit) => {
    const api = setup({ warehouses: oneShop })
    renderMembers()
    const invite = (await screen.findByLabelText(en['members.invite.email'])).closest('form') as HTMLFormElement
    fireEvent.change(within(invite).getByLabelText(en['members.invite.email']), { target: { value: 'new@example.az' } })
    fireEvent.click(await within(invite).findByRole('checkbox', { name: role === 'Cashier' ? en['members.role.cashier'] : en['members.role.sales'] }))
    await within(invite).findByRole('radio', { name: /Only chosen warehouses/ })

    fireEvent.click(within(invite).getByRole('button', { name: en['members.invite.send'] }))

    await waitFor(() => expect(api.posts()).toHaveLength(1))
    expect(api.posts()[0].body).toEqual({ email: 'new@example.az', roles: [role], ...limit })
  })

  it('shows the first password once: Esc leaves it open, Close takes it off the page', async () => {
    const api = setup()
    renderMembers()
    const dialog = await newWorker()
    type(dialog, en['members.worker.personName'], 'Aysel Quliyeva')
    type(dialog, en['members.worker.userName'], 'kassir3')
    fireEvent.click(within(dialog).getByRole('radio', { name: /All warehouses/ }))
    noLimit(dialog)
    create(dialog)

    const shown = await screen.findByRole('dialog', { name: en['members.password.title.new'] })
    expect(api.posts()).toEqual([
      expect.objectContaining({
        path: '/api/identity/members/workers',
        body: { personName: 'Aysel Quliyeva', userName: 'kassir3', roles: ['Cashier'] },
      }),
    ])
    expect(within(shown).getByText(GIVEN.firstPassword)).toBeTruthy()
    fireEvent.keyDown(shown, { key: 'Escape' })
    expect(screen.getByRole('dialog', { name: en['members.password.title.new'] })).toBeTruthy()

    fireEvent.click(within(shown).getByRole('button', { name: en['members.password.close'] }))
    await waitFor(() => expect(screen.queryByRole('dialog')).toBeNull())
    expect(document.body.textContent).not.toContain(GIVEN.firstPassword)
    expect(screen.getByText('kassir3@482915 was created.')).toBeTruthy()
  })

  it('names the roles that were sent when one of them cannot be given', async () => {
    setup({
      createWorker: () =>
        json(403, {
          code: 'identity.cannot_grant_unheld_permission',
          title: 'No.',
          faults: [{ field: 'roles', code: 'identity.cannot_grant_unheld_permission', message: 'No.' }],
        }),
    })
    renderMembers()
    const dialog = await newWorker()
    type(dialog, en['members.worker.personName'], 'Aysel Quliyeva')
    type(dialog, en['members.worker.userName'], 'kassir3')
    fireEvent.click(within(dialog).getByRole('radio', { name: /All warehouses/ }))
    noLimit(dialog)
    create(dialog)

    const alert = await within(dialog).findByRole('alert')
    expect(within(alert).getByRole('button').textContent).toBe(
      `Roles: a chosen role gives a permission you do not hold yourself (${en['members.role.cashier']}). Untick it, or ask an administrator who holds it.`,
    )
  })

  it.each([
    ['a refusal of the whole request', () => json(403, { code: 'identity.cannot_manage_higher_member', title: 'No.' }), en['members.error.higherMember']],
    ['a missing right', () => json(403, { title: 'Access denied' }), en['inventory.forbidden']],
    ['a lost connection', () => { throw new TypeError('Failed to fetch') }, en['members.error.failed']],
  ])('says %s in the app’s own words', async (_, createWorker, sentence) => {
    setup({ createWorker })
    renderMembers()
    const dialog = await newWorker()
    type(dialog, en['members.worker.personName'], 'Aysel Quliyeva')
    type(dialog, en['members.worker.userName'], 'kassir3')
    fireEvent.click(within(dialog).getByRole('radio', { name: /All warehouses/ }))
    noLimit(dialog)
    create(dialog)

    expect(await within(dialog).findByText(sentence)).toBeTruthy()
  })

  it('says the server’s refusal in the dialog, fault by fault', async () => {
    setup({
      createWorker: () =>
        json(409, {
          code: 'identity.role_needs_email',
          title: 'No.',
          faults: [
            { field: 'roles', code: 'identity.role_needs_email', message: 'Role Sales: no.', value: 'Sales' },
            { field: '', code: 'identity.worker_limit', message: 'Full.' },
          ],
        }),
    })
    renderMembers()
    const dialog = await newWorker()
    type(dialog, en['members.worker.personName'], 'Aysel Quliyeva')
    type(dialog, en['members.worker.userName'], 'kassir3')
    fireEvent.click(within(dialog).getByRole('radio', { name: /All warehouses/ }))
    noLimit(dialog)
    create(dialog)

    const alert = await within(dialog).findByRole('alert')
    expect(within(alert).getAllByRole('button').map((item) => item.textContent)).toEqual([
      'Role Sales: only a person who signs in with an email address may have it. Untick it, or invite the person by email.',
    ])
    // The limit has no field to go to: it is said, not linked.
    expect(within(alert).getByText('The company already has 200 workers. Disable one who no longer works to add another.')).toBeTruthy()
  })

  it('asks before a new first password, shows it, and prints the slip', async () => {
    const api = setup()
    const print = vi.fn()
    vi.stubGlobal('print', print)
    renderMembers()
    const row = await workerRow()

    fireEvent.click(within(row).getByRole('button', { name: 'New first password for kassir1@482915' }))
    expect(api.posts()).toEqual([])
    fireEvent.click(screen.getByRole('button', { name: en['members.password.ask.confirm'] }))

    const shown = await screen.findByRole('dialog', { name: en['members.password.title.again'] })
    expect(api.posts().map((post) => post.path)).toEqual(['/api/identity/members/m-sales/first-password'])
    fireEvent.click(within(shown).getByRole('button', { name: en['members.password.print'] }))
    await waitFor(() => expect(print).toHaveBeenCalled())
    const slip = document.querySelector('body > .signin-slip') as HTMLElement
    for (const part of ['Bərəkət MMC', GIVEN.personName, GIVEN.signInName, GIVEN.firstPassword, window.location.origin]) {
      expect(slip.textContent).toContain(part)
    }
  })

  it('starts a cashier at the chosen warehouses also with the expense role beside it, but not with the accountant’s', async () => {
    setup()
    renderMembers()
    await workerRow()
    const invite = screen.getByRole('button', { name: /Invite/ }).closest('form') as HTMLFormElement
    const only = () => (within(invite).getByRole('radio', { name: /Only chosen warehouses/ }) as HTMLInputElement).checked
    const tick = (name: string) => fireEvent.click(within(invite).getByRole('checkbox', { name }))

    expect(only()).toBe(false)
    tick(en['members.role.cashier'])
    expect(only()).toBe(true)
    tick(en['members.role.shopExpenses'])
    expect(only()).toBe(true)
    tick(en['members.role.accountant'])
    expect(only()).toBe(false)
    tick(en['members.role.accountant'])
    tick(en['members.role.cashier'])
    expect(only()).toBe(true)
  })

  it.each([
    ['made before decision 193', ['payments.write', 'payments.shop_expense'], 'members.role.cashier.tillExpensesHint'],
    ['made since', ['payments.write'], 'members.role.cashier.hint'],
  ] as const)('describes the cashier of a company %s by what the role holds', async (_, held, hint) => {
    setup({ roles: () => json(200, [{ id: 'r-5', name: 'Cashier', permissions: held }]) })
    renderMembers()
    const dialog = await newWorker()

    expect(within(dialog).getByText(en[hint])).toBeDefined()
  })

  it('asks a selling worker for the lowest price, preselects nothing and sends the chosen one', async () => {
    const api = setup()
    renderMembers()
    const dialog = await newWorker()
    const section = within(dialog.querySelector<HTMLElement>('[data-field="sellingLimit"]')!)
    expect((section.getAllByRole('radio') as HTMLInputElement[]).map((radio) => radio.checked)).toEqual([false, false])

    type(dialog, en['members.worker.personName'], 'Aysel Quliyeva')
    type(dialog, en['members.worker.userName'], 'kassir3')
    fireEvent.click(within(dialog).getByRole('radio', { name: /All warehouses/ }))
    fireEvent.click(section.getByRole('radio', { name: new RegExp(`^${en['members.worker.limit.on']}`) }))
    await section.findByRole('option', { name: 'Topdan' })
    expect(section.queryByRole('option', { name: 'Maya' })).toBeNull()
    create(dialog)

    const alert = await within(dialog).findByRole('alert')
    expect(within(alert).getByRole('button').textContent).toBe(en['members.worker.fault.priceListNone'])
    fireEvent.click(within(alert).getByRole('button'))
    const list = section.getByLabelText(en['members.limit.priceList'])
    expect(document.activeElement).toBe(list)
    expect(api.posts()).toEqual([])

    fireEvent.change(list, { target: { value: 'default' } })
    type(dialog, en['members.limit.discount'], '5,50')
    create(dialog)

    await screen.findByRole('dialog', { name: en['members.password.title.new'] })
    expect(api.posts()[0].body).toEqual({
      personName: 'Aysel Quliyeva',
      userName: 'kassir3',
      roles: ['Cashier'],
      sellingLimit: { priceListId: null, maxDiscountPercent: '5.5' },
    })
  })

  it('asks no lowest price for a worker who cannot sell', async () => {
    setup()
    renderMembers()
    const dialog = await newWorker()
    fireEvent.click(within(dialog).getByRole('checkbox', { name: en['members.role.cashier'] }))

    expect(dialog.querySelector('[data-field="sellingLimit"]')).toBeNull()
  })
})
