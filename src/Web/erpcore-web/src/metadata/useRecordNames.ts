import { useEffect, useMemo, useState } from 'react'
import { useAuth } from '../auth/AuthProvider'
import { loadRecords, type RecordSummary } from './references'

const UNKNOWN: RecordSummary = { name: '', code: null, unit: null }

/**
 * The records `ids` point at, loaded as ids appear: the name and, for a product, the code and unit. An unknown or unreadable
 * record has an empty name. A read that fails leaves its ids out and calls `onFailed` (keep it stable) with the `attempt` it
 * was; a new `attempt` reads them again.
 */
export function useRecordSummaries(
  entity: string,
  ids: readonly string[],
  attempt = 0,
  onFailed?: (attempt: number) => void,
): Readonly<Record<string, RecordSummary>> {
  const { user } = useAuth()
  const tenantId = user?.tenantId ?? ''
  const [records, setRecords] = useState<Readonly<Record<string, RecordSummary>>>({})
  const wanted = [...new Set(ids.filter((id) => id !== '' && !(id in records)))].sort().join(',')

  useEffect(() => {
    if (!wanted) return
    let cancelled = false
    const asked = wanted.split(',')
    loadRecords(tenantId, entity, asked).then(
      (found) => {
        if (cancelled) return
        const answered = Object.fromEntries(asked.map((id) => [id, found[id] ?? UNKNOWN]))
        setRecords((current) => ({ ...current, ...answered }))
      },
      () => {
        if (!cancelled) onFailed?.(attempt)
      },
    )
    return () => {
      cancelled = true
    }
  }, [entity, tenantId, wanted, attempt, onFailed])

  return records
}

/**
 * The names alone. A sales document stores its buyer's name only when it is posted, so a draft's customer is read from the
 * catalog.
 */
export function useRecordNames(entity: string, ids: readonly string[]): Readonly<Record<string, string>> {
  const records = useRecordSummaries(entity, ids)
  return useMemo(() => Object.fromEntries(Object.entries(records).map(([id, record]) => [id, record.name])), [records])
}
