import { apiFetch } from '../auth/apiFetch'
import { getJson } from '../journal/api'
import { readProblem } from '../metadata/api'

/* The member endpoints. Every one of them takes the company from the session, never from the request. */

export type Member = {
  membershipId: string
  userId: string
  email: string
  status: 'Invited' | 'Active' | 'Disabled' | 'Revoked'
  roles: string[]
  /** When a pending invitation stops being acceptable; null for every other status. */
  expiresAt: string | null
  /** True when the member sees only the warehouses in `warehouseIds` (GH #620); never for a role that sees everything. */
  restrictLocations: boolean
  warehouseIds: string[]
  /** Null without a limit, and for a role that sees everything. */
  sellingLimit: ListedSellingLimit | null
}

/** A null `priceListId` is the company's default list, which `priceListName` then names; the name is null when the list is gone. */
export type ListedSellingLimit = { priceListId: string | null; priceListName: string | null; maxDiscountPercent: string }

export type Scope = Pick<Member, 'restrictLocations' | 'warehouseIds'>

export type Role = { id: string; name: string; permissions: string[] }

export const listMembers = (signal: AbortSignal) => getJson<Member[]>('/api/identity/members', signal)

export const listRoles = (signal: AbortSignal) => getJson<Role[]>('/api/identity/roles', signal)

async function send(url: string, init: RequestInit): Promise<void> {
  const response = await apiFetch(url, init)
  if (!response.ok) {
    throw await readProblem(response)
  }
}

const post = (url: string, init: RequestInit) => send(url, { ...init, method: 'POST' })

/** Without a `scope` the member is not limited; the body is then the one the host took before warehouses were chosen here. */
export const inviteMember = (email: string, roles: string[], scope?: Scope) =>
  post('/api/identity/members/invitations', {
    headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify({ email, roles, ...scope }),
  })

export const setMemberScope = (membershipId: string, scope: Scope) =>
  send(`/api/identity/members/${membershipId}/scope`, {
    method: 'PUT',
    headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify(scope),
  })

const invitation = (membershipId: string, action: 'resend' | 'revoke', idempotencyKey: string) =>
  post(`/api/identity/members/${membershipId}/invitation/${action}`, {
    headers: { 'Idempotency-Key': idempotencyKey },
  })

export const resendInvitation = (membershipId: string, idempotencyKey: string) =>
  invitation(membershipId, 'resend', idempotencyKey)

export const revokeInvitation = (membershipId: string, idempotencyKey: string) =>
  invitation(membershipId, 'revoke', idempotencyKey)

export const setMemberRoles = (membershipId: string, roles: string[]) =>
  send(`/api/identity/members/${membershipId}/roles`, {
    method: 'PUT',
    headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify({ roles }),
  })

/** The answer of the host for one member; a null `priceListId` is the company's default list, the percent a decimal string. */
export type SellingLimit =
  | { limited: true; priceListId: string | null; maxDiscountPercent: string }
  | { limited: false; priceListId: null; maxDiscountPercent: null }

export type LimitInput = { priceListId: string | null; maxDiscountPercent: string }

const sellingLimit = (membershipId: string) => `/api/identity/members/${membershipId}/selling-limit`

export const getSellingLimit = (membershipId: string, signal: AbortSignal) =>
  getJson<SellingLimit>(sellingLimit(membershipId), signal)

export const setSellingLimit = (membershipId: string, limit: LimitInput) =>
  send(sellingLimit(membershipId), {
    method: 'PUT',
    headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify(limit),
  })

export const liftSellingLimit = (membershipId: string) => send(sellingLimit(membershipId), { method: 'DELETE' })

export const disableMember = (membershipId: string) => post(`/api/identity/members/${membershipId}/disable`, {})
