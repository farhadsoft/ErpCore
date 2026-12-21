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
}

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

export const inviteMember = (email: string, roles: string[]) =>
  post('/api/identity/members/invitations', {
    headers: { 'Content-Type': 'application/json' },
    body: JSON.stringify({ email, roles }),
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

export const disableMember = (membershipId: string) => post(`/api/identity/members/${membershipId}/disable`, {})
