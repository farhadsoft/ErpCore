import { vi } from 'vitest'
import { json } from '../documents/testing'
import type { Member } from './api'

/* A stub of the member endpoints for the tests of this screen: it keeps the list a command changes. */

type Answers = Partial<
  Record<
    | 'list'
    | 'roles'
    | 'invite'
    | 'resend'
    | 'revoke'
    | 'setRoles'
    | 'disable'
    | 'scope'
    | 'warehouses'
    | 'limit'
    | 'setLimit'
    | 'liftLimit'
    | 'priceLists'
    | 'code'
    | 'createWorker'
    | 'firstPassword',
    () => Response
  >
>

export const PRICE_LISTS = [
  { id: 'pl-retail', name: 'Satış', isDefault: true, currency: 'AZN', standardKind: 'sales' },
  { id: 'pl-wholesale', name: 'Topdan', isDefault: false, currency: 'AZN', standardKind: null },
  { id: 'pl-cost', name: 'Maya', isDefault: false, currency: 'AZN', standardKind: 'cost' },
]

type StoredLimit = { priceListId: string | null; maxDiscountPercent: string }

const ROLES = [
  { id: 'r-1', name: 'Admin', permissions: ['*'] },
  { id: 'r-2', name: 'Sales', permissions: ['sales.read', 'sales.write'] },
  { id: 'r-4', name: 'Shop manager', permissions: ['sales.read', 'sales.write', 'payments.shop_expense'] },
  { id: 'r-3', name: 'Warehouse', permissions: ['inventory.write'] },
  { id: 'r-5', name: 'Price editor', permissions: ['sales.price.edit'] },
]

const member = (id: string, email: string, status: Member['status'], expiresAt: string | null, roles: string[] = []): Member => ({
  membershipId: id,
  userId: `u-${id}`,
  email,
  status,
  roles,
  expiresAt,
  restrictLocations: false,
  warehouseIds: [],
  sellingLimit: null,
})

export const GIVEN = {
  membershipId: 'm-new',
  personName: 'Aysel Quliyeva',
  signInName: 'kassir3@482915',
  firstPassword: 'fake-fake-fake',
  validUntil: '2027-01-03',
}

export const SHOPS = [
  { id: 'w-1', code: 'WH-1', name: 'Əsas anbar', isActive: true },
  { id: 'w-2', code: 'WH-2', name: 'Mağaza', isActive: true },
  { id: 'w-3', code: 'WH-3', name: 'Sədərək', isActive: true },
]

/** `patch` changes single members of the list, by membership id; `limits` are their stored selling limits. */
export function membersApi(
  answers: Answers = {},
  patch: Record<string, Partial<Member>> = {},
  limits: Record<string, StoredLimit> = {},
) {
  const stored = new Map(Object.entries(limits))
  let members = [
    member('m-admin', 'admin@example.az', 'Active', null, ['Admin']),
    member('m-sales', 'sales@example.az', 'Active', null, ['Sales']),
    member('m-pending', 'pending@example.az', 'Invited', '2999-06-15T12:00:00Z', ['Sales']),
    member('m-expired', 'expired@example.az', 'Invited', '2000-06-15T12:00:00Z', ['Sales']),
  ].map((m) => ({ ...m, ...patch[m.membershipId] }))

  /** A member as the list answers: with the stored limit and the name of its list, the default one for a null id. */
  const listed = (m: Member): Member => {
    const limit = stored.get(m.membershipId)
    const list = PRICE_LISTS.find((l) => (limit?.priceListId ? l.id === limit.priceListId : l.isDefault))
    return { ...m, sellingLimit: limit && !m.roles.includes('Admin') ? { ...limit, priceListName: list?.name ?? null } : null }
  }

  const fetchMock = vi.fn(async (input: RequestInfo | URL, init?: RequestInit) => {
    const path = new URL(String(input), window.location.origin).pathname
    if (path === '/api/identity/members') return answers.list?.() ?? json(200, members.map(listed))
    if (path === '/api/identity/roles') {
      return answers.roles?.() ?? json(200, ROLES)
    }
    if (path === '/api/inventory/warehouses') return answers.warehouses?.() ?? json(200, SHOPS)
    const scope = /^\/api\/identity\/members\/([\w-]+)\/scope$/.exec(path)
    if (scope && init?.method === 'PUT') {
      const refusal = answers.scope?.()
      if (refusal) return refusal
      const stored = JSON.parse(String(init.body)) as Pick<Member, 'restrictLocations' | 'warehouseIds'>
      members = members.map((m) => (m.membershipId === scope[1] ? { ...m, ...stored } : m))
      return new Response(null, { status: 204 })
    }
    if (path === '/api/catalog/price-lists') return answers.priceLists?.() ?? json(200, PRICE_LISTS)
    const limit = /^\/api\/identity\/members\/([\w-]+)\/selling-limit$/.exec(path)
    if (limit) {
      const [, id] = limit
      if (init?.method === 'PUT') {
        const refusal = answers.setLimit?.()
        if (refusal) return refusal
        stored.set(id, JSON.parse(String(init.body)) as StoredLimit)
        return new Response(null, { status: 204 })
      }
      if (init?.method === 'DELETE') {
        const refusal = answers.liftLimit?.()
        if (refusal) return refusal
        stored.delete(id)
        return new Response(null, { status: 204 })
      }
      const found = stored.get(id)
      return (
        answers.limit?.() ??
        json(200, { limited: found !== undefined, priceListId: found?.priceListId ?? null, maxDiscountPercent: found?.maxDiscountPercent ?? null })
      )
    }
    const change = /^\/api\/identity\/members\/([\w-]+)\/(roles|disable)$/.exec(path)
    if (change) {
      const [, id, action] = change
      const refusal = answers[action === 'roles' ? 'setRoles' : 'disable']?.()
      if (refusal) return refusal
      const roles = action === 'roles' ? (JSON.parse(String(init?.body)) as { roles: string[] }).roles : undefined
      members = members.map((m) => (m.membershipId !== id ? m : roles ? { ...m, roles } : { ...m, status: 'Disabled' }))
      return new Response(null, { status: 204 })
    }
    if (path === '/api/identity/members/sign-in-code') return answers.code?.() ?? json(200, { code: null })
    if (init?.method === 'POST' && path === '/api/identity/members/workers') return answers.createWorker?.() ?? json(201, GIVEN)
    if (init?.method === 'POST' && path.endsWith('/first-password')) return answers.firstPassword?.() ?? json(200, GIVEN)
    if (path === '/api/identity/company') return json(200, { name: 'Bərəkət MMC' })
    if (path === '/api/identity/company/calendar') return json(200, { today: '2026-12-27' })
    if (init?.method === 'POST' && path === '/api/identity/members/invitations') {
      return answers.invite?.() ?? json(201, { membershipId: 'm-new' })
    }
    const command = /^\/api\/identity\/members\/([\w-]+)\/invitation\/(resend|revoke)$/.exec(path)
    if (init?.method === 'POST' && command) {
      const [, id, action] = command
      const refusal = answers[action as 'resend' | 'revoke']?.()
      if (refusal) return refusal
      if (action === 'revoke') {
        members = members.map((m) => (m.membershipId === id ? { ...m, status: 'Revoked', expiresAt: null } : m))
      }
      return new Response(null, { status: 204 })
    }
    // The rest of the shell, for the test that renders the whole app.
    return json(200, [])
  })
  vi.stubGlobal('fetch', fetchMock)

  return {
    posts: () =>
      fetchMock.mock.calls
        .filter(([, init]) => init?.method === 'POST')
        .map(([input, init]) => ({
          path: new URL(String(input), window.location.origin).pathname,
          headers: new Headers(init?.headers),
          body: typeof init?.body === 'string' ? (JSON.parse(init.body) as unknown) : undefined,
        })),
    /** Every change of a member sent (roles, warehouses): the screen sends none to ask what the user may do. */
    puts: () =>
      fetchMock.mock.calls
        .filter(([, init]) => init?.method === 'PUT')
        .map(([input, init]) => ({
          path: new URL(String(input), window.location.origin).pathname,
          body: JSON.parse(String(init?.body)) as unknown,
        })),
    /** Every request the stub saw, as `METHOD path`. */
    requests: () =>
      fetchMock.mock.calls.map(([input, init]) => `${init?.method ?? 'GET'} ${new URL(String(input), window.location.origin).pathname}`),
    lists: () => fetchMock.mock.calls.filter(([input]) => String(input).endsWith('/api/identity/members')).length,
  }
}
