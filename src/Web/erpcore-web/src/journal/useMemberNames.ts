import { useEffect, useState } from 'react'
import { listMembers } from '../members/api'

/**
 * Each member's email by user id, for the Responsible column. Empty until read, and for a user without
 * `identity.members.read`, whose rows then show the dash.
 */
export function useMemberNames(wanted: boolean): ReadonlyMap<string, string> {
  const [names, setNames] = useState<ReadonlyMap<string, string>>(() => new Map())

  useEffect(() => {
    if (!wanted) return
    const abort = new AbortController()
    listMembers(abort.signal)
      .then((members) => {
        if (!abort.signal.aborted) setNames(new Map(members.map((member) => [member.userId, member.email])))
      })
      .catch(() => undefined)
    return () => abort.abort()
  }, [wanted])

  return names
}
