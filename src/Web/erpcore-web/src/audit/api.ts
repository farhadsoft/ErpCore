import { apiFetch } from '../auth/apiFetch'
import { getJson, withQuery } from '../journal/api'
import type { JournalPage } from '../journal/useJournal'
import { readProblem } from '../metadata/api'

/** `GET /api/audit/entries` as it answers (permission `audit.entries.read`). */
export type AuditChange = { field: string; old: string | null; new: string | null }

export type AuditEntry = {
  id: string
  entityType: string
  entityId: string
  action: string
  changes: AuditChange[]
  userId: string | null
  occurredAt: string
  correlationId: string | null
}

/** What the server filters by. `from` is included, `to` is not; both are instants. An empty value does not filter. */
export type AuditFilter = {
  entityType: string
  entityId: string
  userId: string
  action: string
  from: string | null
  to: string | null
}

export const PAGE_SIZE = 50

export async function listAuditEntries(
  filter: AuditFilter,
  cursor: string | null,
  signal: AbortSignal,
): Promise<JournalPage<AuditEntry>> {
  const page = await getJson<{ items: AuditEntry[]; nextCursor: string | null }>(
    withQuery('/api/audit/entries', { ...filter, take: PAGE_SIZE, cursor }),
    signal,
  )
  return { rows: page.items, next: page.nextCursor }
}

/** The whole filtered list as a file. Fetched, not navigated to, so a refusal stays on the screen. */
export async function exportAuditEntries(filter: AuditFilter, format: 'csv' | 'xlsx'): Promise<Blob> {
  const response = await apiFetch(withQuery('/api/audit/entries/export', { ...filter, format }))
  if (!response.ok) {
    throw await readProblem(response)
  }

  return response.blob()
}

export type Member = { userId: string; email: string }

/** The company's active and disabled members, to name and pick a user. Needs `audit.entries.read`, like the log itself. */
export function listMembers(signal: AbortSignal): Promise<Member[]> {
  return getJson<Member[]>('/api/identity/members/names', signal)
}
