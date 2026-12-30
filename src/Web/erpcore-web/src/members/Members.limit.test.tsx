import { cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react'
import axe from 'axe-core'
import { IntlProvider } from 'react-intl'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { json } from '../documents/testing'
import az from '../locales/az.json'
import en from '../locales/en.json'
import { hasUnsavedChanges, resetUnsavedChanges } from '../unsaved'
import { Members } from './Members'
import { membersApi } from './testing'

const permissions = vi.hoisted(() => ({ current: ['identity.members.manage'] as string[] }))
vi.mock('../auth/AuthProvider', () => ({
  useAuth: () => ({ user: { userId: 'u-m-admin', email: 'admin@example.az', tenantId: 't-m', permissions: permissions.current } }),
}))

function renderMembers(locale: 'az' | 'en' = 'en') {
  return render(
    <IntlProvider locale={locale} messages={locale === 'az' ? { ...en, ...az } : en} defaultLocale="en">
      <Members userId="u-m-admin" />
    </IntlProvider>,
  )
}

/** Opens the dialog of one member and waits until the stored limit is there. */
async function open(email = 'sales@example.az') {
  fireEvent.click(await screen.findByRole('button', { name: `Selling limit of ${email}` }))
  const dialog = screen.getByRole('dialog')
  await within(dialog).findByRole('radio', { name: /^No limit/ })
  return dialog
}

const radio = (dialog: HTMLElement, name: RegExp) => within(dialog).getByRole('radio', { name }) as HTMLInputElement
const list = (dialog: HTMLElement) => within(dialog).getByRole('combobox', { name: 'Price list' }) as HTMLSelectElement
const discount = (dialog: HTMLElement) =>
  within(dialog).getByRole('textbox', { name: 'Largest discount, %' }) as HTMLInputElement
const save = (dialog: HTMLElement) => within(dialog).getByRole('button', { name: 'Save' }) as HTMLButtonElement
const sent = (requests: string[]) => requests.filter((request) => /^(PUT|DELETE|POST) /.test(request))

const refusal = (status: number, code: string) => () => json(status, { title: `server says ${code}`, code })

describe('What a seller is left open to do (decision 194)', () => {
  beforeEach(() => {
    permissions.current = ['identity.members.manage']
  })
  afterEach(() => {
    cleanup()
    vi.unstubAllGlobals()
  })

  const PRICE = 'No lowest price: can sell at any price.'
  const DATES = 'All warehouses: can write documents with an earlier date.'
  const marks = async (email: string) => {
    const row = (await screen.findByText(email)).closest('tr')!
    return [...row.querySelectorAll('.member-open')].map((mark) => mark.textContent)
  }

  it('marks a price editor with no lowest price and a seller who works in all warehouses, and nobody else', async () => {
    membersApi(
      {},
      {
        'm-sales': { roles: ['Sales', 'Price editor'] },
        'm-pending': { roles: ['Sales', 'Price editor'], restrictLocations: true, warehouseIds: ['w-1'] },
        'm-expired': { status: 'Disabled', roles: ['Sales', 'Price editor'] },
      },
    )
    renderMembers()

    expect(await marks('sales@example.az')).toEqual([PRICE, DATES])
    expect(await marks('pending@example.az')).toEqual([PRICE])
    expect(await marks('admin@example.az')).toEqual([])
    expect(await marks('expired@example.az')).toEqual([])
  })

  it('leaves the price mark off a seller held to the list prices, limit or not', async () => {
    membersApi({}, {}, { 'm-pending': { priceListId: null, maxDiscountPercent: '0' } })
    renderMembers()

    expect(await marks('sales@example.az')).toEqual([DATES])
    expect(await marks('pending@example.az')).toEqual([DATES])
  })

  it('takes the price mark off a price editor once a lowest price is set, and marks no member who cannot sell', async () => {
    membersApi(
      {},
      { 'm-sales': { roles: ['Sales', 'Price editor'] }, 'm-pending': { roles: ['Warehouse', 'Price editor'] } },
      { 'm-sales': { priceListId: null, maxDiscountPercent: '0' } },
    )
    renderMembers()

    expect(await marks('sales@example.az')).toEqual([DATES])
    expect(await marks('pending@example.az')).toEqual([])
  })

  it('keeps the price mark on a member with the override right, whose limit is never applied', async () => {
    membersApi(
      {
        roles: () =>
          json(200, [{ id: 'r-9', name: 'Head of sales', permissions: ['sales.write', 'sales.price.override'] }]),
      },
      { 'm-sales': { roles: ['Head of sales'] }, 'm-pending': { roles: ['Head of sales'] } },
      { 'm-sales': { priceListId: null, maxDiscountPercent: '0' } },
    )
    renderMembers()

    expect(await marks('sales@example.az')).toEqual([PRICE, DATES])
    expect(await marks('pending@example.az')).toEqual([PRICE, DATES])
  })
})

describe('Selling limit of a member (ERPCO-687)', () => {
  beforeEach(() => {
    resetUnsavedChanges()
    permissions.current = ['identity.members.manage']
  })
  afterEach(() => {
    cleanup()
    vi.unstubAllGlobals()
  })

  it('offers the limit to the members whose warehouses can be chosen: not yourself and not an administrator', async () => {
    membersApi({}, { 'm-pending': { roles: ['Admin'] }, 'm-expired': { status: 'Disabled' } })
    renderMembers()

    expect(await screen.findByRole('button', { name: 'Selling limit of sales@example.az' })).toBeTruthy()
    expect(screen.getAllByRole('button', { name: /^Selling limit of/ })).toHaveLength(1)
  })

  it('sets a limit on the company default price list, with the typed comma sent as a point', async () => {
    const api = membersApi()
    renderMembers()
    const dialog = await open()

    expect(radio(dialog, /^No limit/).checked).toBe(true)
    expect(save(dialog).disabled).toBe(true)
    fireEvent.click(radio(dialog, /^Limit this member/))
    expect(list(dialog).selectedOptions[0].textContent).toBe('Company default price list (now: Satış)')
    // The cost list is never a selling list.
    expect([...list(dialog).options].map((option) => option.textContent)).toEqual([
      'Company default price list (now: Satış)',
      'Satış',
      'Topdan',
    ])
    fireEvent.change(discount(dialog), { target: { value: '5,5' } })
    expect(within(dialog).getByText(/a product priced AZN.100\.00 cannot be sold below AZN.94\.50/)).toBeTruthy()
    expect(hasUnsavedChanges()).toBe(true)
    fireEvent.click(save(dialog))

    expect(
      await screen.findByText('The selling limit of sales@example.az was saved. It applies from the next action.'),
    ).toBeTruthy()
    expect(api.puts()).toEqual([
      { path: '/api/identity/members/m-sales/selling-limit', body: { priceListId: null, maxDiscountPercent: '5.5' } },
    ])
    expect(screen.queryByRole('dialog')).toBeNull()
  })

  it('sends an empty discount as 0 and tells that an invited member is limited once they accept', async () => {
    const api = membersApi()
    renderMembers()
    const dialog = await open('pending@example.az')

    fireEvent.click(radio(dialog, /^Limit this member/))
    fireEvent.change(list(dialog), { target: { value: 'pl-wholesale' } })
    fireEvent.click(save(dialog))

    expect(
      await screen.findByText(
        'The selling limit of pending@example.az was saved. It applies as soon as the invitation is accepted.',
      ),
    ).toBeTruthy()
    expect(api.puts()[0].body).toEqual({ priceListId: 'pl-wholesale', maxDiscountPercent: '0' })
  })

  it('shows the stored limit, and removes it with DELETE after saying what follows', async () => {
    const api = membersApi({}, {}, { 'm-sales': { priceListId: 'pl-wholesale', maxDiscountPercent: '10.00' } })
    renderMembers()
    const dialog = await open()

    expect(radio(dialog, /^Limit this member/).checked).toBe(true)
    expect(list(dialog).value).toBe('pl-wholesale')
    expect(discount(dialog).value).toBe('10')
    expect(save(dialog).disabled).toBe(true)
    fireEvent.click(radio(dialog, /^No limit/))
    expect(within(dialog).getByText(/^Saving removes the limit/)).toBeTruthy()
    fireEvent.click(save(dialog))

    expect(
      await screen.findByText('The selling limit of sales@example.az was removed. This applies from the next action.'),
    ).toBeTruthy()
    expect(sent(api.requests())).toEqual(['DELETE /api/identity/members/m-sales/selling-limit'])
  })

  it('refuses a discount outside 0 to 100 under the field, without asking the server', async () => {
    const api = membersApi()
    renderMembers()
    const dialog = await open()

    fireEvent.click(radio(dialog, /^Limit this member/))
    for (const value of ['120', '1.005', 'five', '-1']) {
      fireEvent.change(discount(dialog), { target: { value } })
      fireEvent.click(save(dialog))
      expect(within(dialog).getByText('Enter a number from 0 to 100 with at most two decimals.')).toBeTruthy()
      expect(discount(dialog).getAttribute('aria-invalid')).toBe('true')
    }
    expect(sent(api.requests())).toEqual([])
  })

  it('keeps the dialog and says the server\'s refusal of the discount under the field', async () => {
    membersApi({ setLimit: refusal(400, 'identity.max_discount_invalid') })
    renderMembers()
    const dialog = await open()

    fireEvent.click(radio(dialog, /^Limit this member/))
    fireEvent.click(save(dialog))

    expect(await within(dialog).findByText('Enter a number from 0 to 100 with at most two decimals.')).toBeTruthy()
    expect(screen.getByRole('dialog')).toBeTruthy()
  })

  it('keeps the dialog and reads the lists again when the chosen price list is refused', async () => {
    const api = membersApi({ setLimit: refusal(400, 'identity.price_list_not_found') })
    renderMembers()
    const dialog = await open()

    fireEvent.click(radio(dialog, /^Limit this member/))
    fireEvent.change(list(dialog), { target: { value: 'pl-wholesale' } })
    fireEvent.click(save(dialog))

    expect(
      await within(dialog).findByText('This price list no longer exists or cannot be chosen. Choose another.'),
    ).toBeTruthy()
    // The message is drawn first; the second read starts after it.
    await waitFor(() =>
      expect(api.requests().filter((request) => request === 'GET /api/catalog/price-lists')).toHaveLength(2),
    )
  })

  it.each([
    [403, 'identity.cannot_manage_higher_member', 'This member has access you do not have yourself, so you cannot change it.'],
    [409, 'identity.member_has_full_access', 'An Admin cannot be given a selling limit. The list has been reloaded.'],
    [403, 'identity.cannot_change_own_selling_limit', 'You cannot change your own selling limit.'],
    [409, 'identity.invitation_revoked', en['members.error.invitationRevoked']],
    [404, 'identity.member_not_found', en['members.error.memberGone']],
  ])('says the refusal %s %s on the page, in words', async (status, code, words) => {
    const api = membersApi({ setLimit: refusal(status, code) })
    renderMembers()
    const dialog = await open()
    const before = api.lists()

    fireEvent.click(radio(dialog, /^Limit this member/))
    fireEvent.click(save(dialog))

    expect((await screen.findByRole('alert')).textContent).toBe(words)
    expect(screen.queryByRole('dialog')).toBeNull()
    // The alert is drawn first; the list is read again after it.
    await waitFor(() => expect(api.lists()).toBeGreaterThan(before))
  })

  it('waits for the choice of a list when the stored one is gone', async () => {
    membersApi({}, {}, { 'm-sales': { priceListId: 'pl-deleted', maxDiscountPercent: '10' } })
    renderMembers()
    const dialog = await open()

    expect(list(dialog).selectedOptions[0].textContent).toBe('Price list not found')
    expect(within(dialog).getByText(/^The chosen price list no longer exists/)).toBeTruthy()
    fireEvent.change(discount(dialog), { target: { value: '5' } })
    expect(save(dialog).disabled).toBe(true)
    fireEvent.change(list(dialog), { target: { value: '' } })
    expect(save(dialog).disabled).toBe(false)
  })

  it('warns that the limit is saved and not applied for a role that may sell below it', async () => {
    membersApi({
      roles: () =>
        json(200, [
          { id: 'r-2', name: 'Sales', permissions: ['sales.read'] },
          { id: 'r-5', name: 'Senior', permissions: ['sales.read', 'sales.price.override'] },
        ]),
    }, { 'm-sales': { roles: ['Senior'] } })
    renderMembers()

    const senior = await open()
    fireEvent.click(radio(senior, /^Limit this member/))
    expect(within(senior).getByText(/The limit is saved but not applied/)).toBeTruthy()
    fireEvent.click(within(senior).getByRole('button', { name: 'Cancel' }))
    fireEvent.click(await screen.findByRole('button', { name: 'Leave' }))

    const plain = await open('pending@example.az')
    fireEvent.click(radio(plain, /^Limit this member/))
    expect(within(plain).queryByText(/saved but not applied/)).toBeNull()
  })

  it('keeps Save off while the limit loads, and offers another try when it could not be read', async () => {
    let fail = true
    membersApi({ limit: () => (fail ? json(500, { title: 'boom' }) : json(200, { limited: false })) })
    renderMembers()
    fireEvent.click(await screen.findByRole('button', { name: 'Selling limit of sales@example.az' }))
    const dialog = screen.getByRole('dialog')

    expect(save(dialog).disabled).toBe(true)
    expect(await within(dialog).findByText('The limit could not be loaded.')).toBeTruthy()
    expect(save(dialog).disabled).toBe(true)
    fail = false
    fireEvent.click(within(dialog).getByRole('button', { name: 'Try again' }))

    expect(await within(dialog).findByRole('radio', { name: /^No limit/ })).toBeTruthy()
  })

  /** The cell under the "Selling limit" heading in the row of one member. */
  async function cellOf(email: string, heading = 'Selling limit') {
    const row = (await screen.findByText(email)).closest('tr')!
    const headings = screen.getAllByRole('columnheader').map((header) => header.textContent)
    return row.cells[headings.indexOf(heading)].textContent
  }

  it('names each member\'s limit in a column after Warehouses', async () => {
    membersApi(
      {},
      { 'm-expired': { status: 'Disabled' } },
      {
        'm-admin': { priceListId: null, maxDiscountPercent: '3.00' },
        'm-sales': { priceListId: null, maxDiscountPercent: '5.50' },
        'm-pending': { priceListId: 'pl-wholesale', maxDiscountPercent: '0.00' },
        'm-expired': { priceListId: 'pl-deleted', maxDiscountPercent: '10.00' },
      },
    )
    renderMembers()

    expect(await cellOf('sales@example.az')).toBe('Satış · discount up to 5.5%')
    expect(await cellOf('pending@example.az')).toBe('Topdan · no discount')
    // A disabled member keeps the stored limit; the list it named is gone.
    expect(await cellOf('expired@example.az')).toBe('Price list not found · discount up to 10%')
    // A role with every permission is under no limit, whatever is stored.
    expect(await cellOf('admin@example.az')).toBe('No limit applies')
    const headings = screen.getAllByRole('columnheader').map((header) => header.textContent)
    expect(headings.indexOf('Selling limit')).toBe(headings.indexOf('Warehouses') + 1)
  })

  it('shows the saved limit in the column, and "No limit" once it is removed', async () => {
    membersApi()
    renderMembers()
    expect(await cellOf('sales@example.az')).toBe('No limit')

    const dialog = await open()
    fireEvent.click(radio(dialog, /^Limit this member/))
    fireEvent.change(discount(dialog), { target: { value: '7' } })
    fireEvent.click(save(dialog))
    await waitFor(async () => expect(await cellOf('sales@example.az')).toBe('Satış · discount up to 7%'))

    const again = await open()
    fireEvent.click(radio(again, /^No limit/))
    fireEvent.click(save(again))
    await waitFor(async () => expect(await cellOf('sales@example.az')).toBe('No limit'))
  })

  it('shows a user who may only read members the limits, with no button to open one', async () => {
    permissions.current = ['identity.members.read']
    const api = membersApi({}, {}, { 'm-sales': { priceListId: null, maxDiscountPercent: '5' } })
    renderMembers()

    expect(await cellOf('sales@example.az')).toBe('Satış · discount up to 5%')
    expect(screen.queryByRole('button', { name: /^Selling limit of/ })).toBeNull()
    expect(sent(api.requests())).toEqual([])
  })

  it('names the limit in Azerbaijani in the column', async () => {
    membersApi({}, {}, { 'm-sales': { priceListId: null, maxDiscountPercent: '5' } })
    renderMembers('az')

    expect(await cellOf('sales@example.az', 'Satış limiti')).toBe('Satış · ən çox 5% endirim')
    expect(await cellOf('pending@example.az', 'Satış limiti')).toBe('Limit yoxdur')
    expect(await cellOf('admin@example.az', 'Satış limiti')).toBe('Limit qoyulmur')
  })

  it('has no accessibility violation in the dialog, and speaks Azerbaijani', async () => {
    membersApi()
    renderMembers('az')

    fireEvent.click(await screen.findByRole('button', { name: 'sales@example.az üçün satış limiti' }))
    const dialog = screen.getByRole('dialog')
    fireEvent.click(await within(dialog).findByRole('radio', { name: /^Qiymətə limit qoy/ }))
    expect(within(dialog).getByRole('textbox', { name: 'Ən böyük endirim, %' })).toBeTruthy()

    const results = await axe.run(dialog, { rules: { 'color-contrast': { enabled: false } } })
    expect(results.violations).toEqual([])
  })
})
