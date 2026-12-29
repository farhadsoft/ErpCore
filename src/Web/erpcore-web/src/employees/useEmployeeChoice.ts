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
  /** What the posting request carries. */
  employeeId: string | undefined
  /** What the question before posting says. */
  name: string | undefined
  choose: (id: string) => void
  /** A draft was saved with this name: from now on it is the document's own. */
  keep: (saved: { id: string; name: string }) => void
  /** The user has no record and was not asked yet. */
  needsName: boolean
  later: () => void
  saveName: (name: string) => Promise<void>
  /** The full list is open. */
  list: { refusal: EmployeeRefusal | null } | null
  /** Set while there is no list: it is being read, or the read failed with `cause`. */
  unread: 'reading' | { cause: unknown } | null
  readAgain: () => void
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
 * own. `enabled` is false where nothing can be posted, and then nothing is read. A saved draft that names somebody starts with
 * `stored`, unless that name was switched off; it is not remembered on this device.
 */
export function useEmployeeChoice(enabled = true, stored: { id: string; name: string } | null = null): EmployeeChoice {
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
  const kept = useSyncExternalStore(subscribeChoice, () => storedChoice(owner))
  const remembered = useMemo(() => parseChoice(kept), [kept])
  // The draft's own name; another one picked here takes its place, one picked in another window does not.
  const [ofDraft, setOfDraft] = useState(stored)

  // Which read failed: a newer one has not, until it says so.
  const reading = `${owner}.${visit}.${attempt}`
  const [failed, setFailed] = useState<{ reading: string; cause: unknown } | null>(null)

  useEffect(() => {
    if (!shown) return
    const abort = new AbortController()
    listEmployees(abort.signal).then(
      (rows) => !abort.signal.aborted && Array.isArray(rows) && setLoaded({ owner, rows }),
      // Without the list the remembered name is still shown and sent; with none, the server takes the user's own.
      (cause) => !abort.signal.aborted && setFailed({ reading, cause }),
    )
    return () => abort.abort()
  }, [shown, owner, reading])

  const rows = loaded?.owner === owner ? loaded.rows : null
  const people = useMemo(() => (rows ?? []).filter((employee) => employee.isActive), [rows])

  // A name that was switched off is not offered again. One the list does not hold may be newer than the list.
  useEffect(() => {
    if (rows && remembered && rows.some((employee) => employee.id === remembered.id && !employee.isActive)) forgetChoice(owner)
  }, [rows, remembered, owner])

  const own = rows?.find((employee) => employee.userId === userId)
  const active = (one: { id: string; name: string } | null) =>
    one ? (rows ? people.find((employee) => employee.id === one.id) : one) : undefined
  const last = active(ofDraft) ?? active(remembered)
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
    employeeId: chosen?.id ?? undefined,
    name: chosen?.name,
    choose(id) {
      const employee = people.find((person) => person.id === id)
      if (employee) {
        rememberChoice(owner, employee.id, employee.name)
        setOfDraft((current) => current && { id: employee.id, name: employee.name })
      }
      setList(null)
    },
    keep: setOfDraft,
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
    unread: rows !== null ? null : failed?.reading === reading ? { cause: failed.cause } : 'reading',
    readAgain: () => setAttempt((previous) => previous + 1),
    open: () => setList({ refusal: null }),
    close: () => setList(null),
    refused(cause) {
      const code = cause instanceof ProblemError && cause.code ? REFUSALS[cause.code] : undefined
      // A list that was read and holds no active name has nothing to offer. One not read yet opens and is read (GH #1583).
      if (!code || !shown || (rows !== null && people.length === 0)) return false
      const name = chosen?.name ?? own?.name ?? null
      setOfDraft(null)
      // The name of a draft was refused: the one this device remembers is another, and stays.
      if (!ofDraft || remembered?.id === chosen?.id) forgetChoice(owner)
      setAttempt((previous) => previous + 1)
      setList({ refusal: { code, name } })
      return true
    },
  }
}
