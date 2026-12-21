import { useCallback, useEffect, useState } from 'react'
import { useAuth } from '../auth/AuthProvider'
import { can } from '../auth/session'
import { groupWritePermission, listGroups, type Group } from './api'

/** The tree at `path`, empty without one. `reload` reads it again after a write or a refusal. */
export function useGroups(path: string | undefined) {
  const [groups, setGroups] = useState<Group[]>([])
  const [error, setError] = useState<{ cause: unknown } | null>(null)
  const [version, setVersion] = useState(0)

  useEffect(() => {
    if (!path) return
    const controller = new AbortController()
    listGroups(path, controller.signal).then(
      (loaded) => {
        if (controller.signal.aborted) return
        setGroups(loaded)
        setError(null)
      },
      (cause: unknown) => !controller.signal.aborted && setError({ cause }),
    )
    return () => controller.abort()
  }, [path, version])

  const reload = useCallback(() => setVersion((value) => value + 1), [])

  return { groups, error, reload }
}

/**
 * Whether the write buttons of the tree at `path` are offered: when the session's permissions hold the module's write permission.
 * The list comes with the session, so a role change shows after the next sign-in or company switch; a write the host refuses
 * still says so.
 */
export function useGroupWriteAccess(path: string): boolean {
  const { user } = useAuth()
  const permission = groupWritePermission(path)
  return permission !== undefined && can(user, permission)
}
