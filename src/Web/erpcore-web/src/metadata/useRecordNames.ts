import { useEffect, useState } from 'react'
import { useAuth } from '../auth/AuthProvider'
import { loadRecordNames } from './references'

/**
 * The names of the records `ids` point at, loaded as ids appear. A sales document stores its buyer's name only when it is posted,
 * so a draft's customer is read from the catalog. An unknown or unreadable record has an empty name.
 */
export function useRecordNames(entity: string, ids: readonly string[]): Readonly<Record<string, string>> {
  const { user } = useAuth()
  const tenantId = user?.tenantId ?? ''
  const [names, setNames] = useState<Readonly<Record<string, string>>>({})
  const wanted = [...new Set(ids.filter((id) => id !== '' && !(id in names)))].sort().join(',')

  useEffect(() => {
    if (!wanted) return
    let cancelled = false
    const asked = wanted.split(',')
    loadRecordNames(tenantId, entity, asked).then(
      (found) => {
        if (cancelled) return
        const answered = Object.fromEntries(asked.map((id) => [id, found[id] ?? '']))
        setNames((current) => ({ ...current, ...answered }))
      },
      () => undefined,
    )
    return () => {
      cancelled = true
    }
  }, [entity, tenantId, wanted])

  return names
}
