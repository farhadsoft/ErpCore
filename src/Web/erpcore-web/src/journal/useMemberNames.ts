import { useEffect, useState } from 'react'
import { listMembers as listMemberNames } from '../audit/api'
import { listMembers } from '../members/api'

/**
 * Each member's email by user id, for the Responsible column. Who may not read the members gets the names alone, as the audit
 * log does (`audit.entries.read`: the accountant chasing a draft); with neither right the map stays empty and rows show the dash.
 */
export function useMemberNames(wanted: boolean): ReadonlyMap<string, string> {
  const [names, setNames] = useState<ReadonlyMap<string, string>>(() => new Map())

  useEffect(() => {
    if (!wanted) return
    const abort = new AbortController()
    listMembers(abort.signal)
      .catch(() => listMemberNames(abort.signal))
      .then((members) => {
        if (!abort.signal.aborted) setNames(new Map(members.map((member) => [member.userId, member.email])))
      })
      .catch(() => undefined)
    return () => abort.abort()
  }, [wanted])

  return names
}
