import { useEffect, useMemo, useState, useSyncExternalStore } from 'react'
import { useAuth } from '../auth/AuthProvider'
import { can } from '../auth/session'
import { useWindowState } from '../components/windowContext'
import { ProblemError } from '../metadata/api'
import { createOwnEmployee, listEmployees, type Employee } from './api'
import { forgetChoice, markAsked, parseChoice, rememberChoice, storedChoice, subscribeChoice, wasAsked } from './memory'

/** Who the document will name. No `id`: the server takes the signed-in user's own record, and makes one if there is none. */
export type ChosenEmployee = { id: string | null; name: string }

/** Why the full list opened by itself: the post was refused for the name it carried. */
export type EmployeeRefusal = { code: 'inactive' | 'unknown'; name: string | null }

export type EmployeeChoice = {
  /** The member may read the list. Without that there is no picker and nothing is sent, not even a remembered name. */
  shown: boolean
  /** The active employees. */
  people: Employee[]
  chosen: ChosenEmployee | null
  /** The ids chosen lately on this device, the last one first. */
  recent: string[]
  /** What the posting request carries. */
  employeeId: string | undefined
  /** What the question before posting says. */
  name: string | undefined
  choose: (id: string) => void
  /** The user has no record and was not asked yet. */
  needsName: boolean
  later: () => void
  saveName: (name: string) => Promise<void>
  /** The full list is open. */
  list: { refusal: EmployeeRefusal | null } | null
  open: () => void
  close: () => void
  /** True when the refusal is about the name, and the list now asks for another one. */
  refused: (cause: unknown) => boolean
}

const REFUSALS: Record<string, EmployeeRefusal['code']> = {
  'identity.employee_inactive': 'inactive',
  'identity.employee_unknown': 'unknown',
}

/** Before the own name is given: the part of the e-mail before "@", which is what the server would write. */
const fromEmail = (email: string | undefined) => email?.split('@')[0] || null

/**
 * The employee of the document being made (ERPCO-548): the one last chosen on this device, otherwise the signed-in user's
 * own. `enabled` is false where nothing can be posted, and then nothing is read.
 */
export function useEmployeeChoice(enabled = true): EmployeeChoice {
  const { user } = useAuth()
  const { visit } = useWindowState()
  const [list, setList] = useState<EmployeeChoice['list']>(null)
  // A list opened by a refusal is still in use after the question it came from has closed.
  const shown = (enabled || list !== null) && Boolean(user?.tenantId) && can(user, 'identity.employees.read')
  const userId = user?.userId ?? ''
  const owner = `${userId}.${user?.tenantId ?? ''}`
  const [loaded, setLoaded] = useState<{ owner: string; rows: Employee[] } | null>(null)
  const [attempt, setAttempt] = useState(0)
  // Read from what is kept, so "Later" in one window stops the others asking too.
  const asked = useSyncExternalStore(subscribeChoice, () => wasAsked(owner))
  const stored = useSyncExternalStore(subscribeChoice, () => storedChoice(owner))
  const remembered = useMemo(() => parseChoice(stored), [stored])

  useEffect(() => {
    if (!shown) return
    const abort = new AbortController()
    listEmployees(abort.signal).then(
      (rows) => !abort.signal.aborted && Array.isArray(rows) && setLoaded({ owner, rows }),
      // Without the list the remembered name is still shown and sent; with none, the server takes the user's own.
      () => undefined,
    )
    return () => abort.abort()
  }, [shown, owner, visit, attempt])

  const rows = loaded?.owner === owner ? loaded.rows : null
  const people = useMemo(() => (rows ?? []).filter((employee) => employee.isActive), [rows])

  // A name that was switched off is not offered again. One the list does not hold may be newer than the list.
  useEffect(() => {
    if (rows && remembered && rows.some((employee) => employee.id === remembered.id && !employee.isActive)) forgetChoice(owner)
  }, [rows, remembered, owner])

  const own = rows?.find((employee) => employee.userId === userId)
  const last = remembered ? (rows ? people.find((employee) => employee.id === remembered.id) : remembered) : undefined
  const email = fromEmail(user?.email)
  const chosen: ChosenEmployee | null = !shown
    ? null
    : last
      ? { id: last.id, name: last.name }
      : own?.isActive
        ? { id: own.id, name: own.name }
        : rows && !own && asked && email
          ? { id: null, name: email }
          : null

  return {
    shown,
    people,
    chosen,
    recent: remembered?.recent ?? [],
    employeeId: chosen?.id ?? undefined,
    name: chosen?.name,
    choose(id) {
      const employee = people.find((person) => person.id === id)
      if (employee) rememberChoice(owner, employee.id, employee.name)
      setList(null)
    },
    needsName: shown && rows !== null && !own && !last && !asked,
    later: () => markAsked(owner),
    async saveName(name) {
      try {
        const created = await createOwnEmployee(name)
        setLoaded((current) => current && { ...current, rows: [...current.rows, created] })
      } catch (cause) {
        // Made meanwhile, on another device: read it.
        if (!(cause instanceof ProblemError && cause.status === 409)) throw cause
        setAttempt((previous) => previous + 1)
      }
      markAsked(owner)
    },
    list,
    open: () => setList({ refusal: null }),
    close: () => setList(null),
    refused(cause) {
      const code = cause instanceof ProblemError && cause.code ? REFUSALS[cause.code] : undefined
      if (!code || !shown || people.length === 0) return false
      const name = chosen?.name ?? own?.name ?? null
      forgetChoice(owner)
      setAttempt((previous) => previous + 1)
      setList({ refusal: { code, name } })
      return true
    },
  }
}
