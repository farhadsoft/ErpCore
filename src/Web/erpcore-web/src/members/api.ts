import { apiFetch, ForbiddenError } from '../auth/apiFetch'
import { readProblemBody } from '../auth/problem'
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
  /** A worker without email, whose sign-in name stands in `email` (ERPCO-782); absent for anyone else. */
  worker?: Worker | null
}

export type Worker = {
  personName: string | null
  passwordGivenBy: string | null
  passwordGivenAt: string | null
  /** True until the worker has put their own password in place of the given one, which works up to the end of `validUntil`. */
  firstPasswordUnused: boolean
  validUntil: string | null
  /** The server's answer for this caller; it checks again when asked. */
  mayGiveNewPassword: boolean
}

/** A first password, answered once and stored nowhere: it is shown and printed from this object only. */
export type GivenPassword = {
  membershipId: string
  personName: string
  signInName: string
  firstPassword: string
  validUntil: string
}

/** One thing wrong with a new worker: the field (empty for the company's limits), the code and what it names. */
export type WorkerFault = { field: string; code: string; value?: string | null; message?: string }

export type NewWorker = {
  personName: string
  userName: string
  roles: string[]
  /** The lowest price they may sell at; left out for no limit. */
  sellingLimit?: LimitInput
} & Partial<Scope>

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

/** Null before the company's first worker. */
export const getSignInCode = (signal: AbortSignal) =>
  getJson<{ code: string | null }>('/api/identity/members/sign-in-code', signal)

/** The new worker's first password, or everything the server says is wrong. Any other failure is thrown. */
export async function createWorker(worker: NewWorker): Promise<{ given: GivenPassword } | { faults: WorkerFault[] }> {
  let response: Response
  try {
    response = await apiFetch('/api/identity/members/workers', {
      method: 'POST',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify(worker),
    })
  } catch (cause) {
    // A role beyond the user's own permissions is a 403, and it lists what is wrong like any other refusal.
    const faults = cause instanceof ForbiddenError ? faultsOf(cause.body) : null
    if (faults) return { faults }
    throw cause
  }
  if (response.ok) return { given: (await response.json()) as GivenPassword }
  const faults = faultsOf((await readProblemBody(response.clone())).body)
  if (faults) return { faults }
  throw await readProblem(response)
}

/** The faults a refusal lists, or null where it lists none. */
function faultsOf(body: Record<string, unknown> | null): WorkerFault[] | null {
  const faults = body?.faults
  return Array.isArray(faults) && faults.length > 0 ? (faults as WorkerFault[]) : null
}

export async function giveFirstPassword(membershipId: string): Promise<GivenPassword> {
  const response = await apiFetch(`/api/identity/members/${membershipId}/first-password`, { method: 'POST' })
  if (!response.ok) throw await readProblem(response)
  return (await response.json()) as GivenPassword
}
