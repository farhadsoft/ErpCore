import { cleanup, fireEvent, render, screen, within } from '@testing-library/react'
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
    expect(api.requests().filter((request) => request === 'GET /api/catalog/price-lists')).toHaveLength(2)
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
    expect(api.lists()).toBeGreaterThan(before)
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

  it('shows a user who may not manage members the limit, read only', async () => {
    permissions.current = ['identity.members.read']
    membersApi({}, {}, { 'm-sales': { priceListId: null, maxDiscountPercent: '5' } })
    renderMembers()
    const dialog = await open()

    expect(radio(dialog, /^Limit this member/).checked).toBe(true)
    expect(radio(dialog, /^No limit/).disabled).toBe(true)
    expect(list(dialog).disabled).toBe(true)
    expect(discount(dialog).disabled).toBe(true)
    expect(within(dialog).getByText('Only someone who may manage users can change the limit.')).toBeTruthy()
    expect(within(dialog).queryByRole('button', { name: 'Save' })).toBeNull()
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
