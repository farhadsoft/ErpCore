import { vi } from 'vitest'
import { json } from '../documents/testing'
import type { Member } from './api'

/* A stub of the member endpoints for the tests of this screen: it keeps the list a command changes. */

type Answers = Partial<Record<'list' | 'roles' | 'invite' | 'resend' | 'revoke' | 'setRoles' | 'disable', () => Response>>

const ROLES = [
  { id: 'r-1', name: 'Admin', permissions: ['*'] },
  { id: 'r-2', name: 'Sales', permissions: ['sales.read', 'sales.write'] },
  { id: 'r-3', name: 'Warehouse', permissions: ['inventory.write'] },
]

const member = (id: string, email: string, status: Member['status'], expiresAt: string | null, roles: string[] = []): Member => ({
  membershipId: id,
  userId: `u-${id}`,
  email,
  status,
  roles,
  expiresAt,
})

export function membersApi(answers: Answers = {}) {
  let members = [
    member('m-admin', 'admin@example.az', 'Active', null, ['Admin']),
    member('m-sales', 'sales@example.az', 'Active', null, ['Sales']),
    member('m-pending', 'pending@example.az', 'Invited', '2999-06-15T12:00:00Z', ['Sales']),
    member('m-expired', 'expired@example.az', 'Invited', '2000-06-15T12:00:00Z', ['Sales']),
  ]

  const fetchMock = vi.fn(async (input: RequestInfo | URL, init?: RequestInit) => {
    const path = new URL(String(input), window.location.origin).pathname
    if (path === '/api/identity/members') return answers.list?.() ?? json(200, members)
    if (path === '/api/identity/roles') {
      return answers.roles?.() ?? json(200, ROLES)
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
    /** Every role change sent: the screen sends none to ask what the user may do. */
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
