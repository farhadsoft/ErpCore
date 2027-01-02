/*
 * A half-made sale or opening stock, kept on the device so that a reload, a killed tab or a session that ran out does not lose
 * it (decision 222 item 5). One entry per form, for each signed-in user and company: another person on the same phone never
 * sees it. An entry nobody changed for 30 days is dropped, by whoever next opens the app on the device.
 */

export type KeptKind = 'sale' | 'opening'

export type Kept = {
  kind: KeptKind
  /** The strip's line: the customer or the warehouse, how many lines, and a sale's sum. */
  who: string
  count: number
  sum?: { amount: string; currency: string }
  /** What the form needs to go on. */
  data: unknown
}

export type KeptEntry = Kept & {
  v: 1
  id: string
  /** When it last changed. */
  at: string
  /** `Idempotency-Key`s of requests that were not answered, each written before its request went. */
  keys: [string, string][]
}

const PREFIX = 'erpcore.kept.'
const SIGNED_OUT = 'erpcore.signedOut.'
const DAYS = 30
const listeners = new Set<() => void>()
const changed = () => listeners.forEach((listener) => listener())

export const ownerOf = (user: { userId: string; tenantId: string | null } | null | undefined): string | null =>
  user?.tenantId ? `${user.userId}.${user.tenantId}` : null

const keyOf = (owner: string, id: string) => `${PREFIX}${owner}.${id}`

function parse(stored: string | null): KeptEntry | null {
  try {
    const entry = JSON.parse(stored ?? 'null') as Partial<KeptEntry> | null
    const fits =
      entry?.v === 1 &&
      typeof entry.id === 'string' &&
      typeof entry.at === 'string' &&
      (entry.kind === 'sale' || entry.kind === 'opening') &&
      typeof entry.data === 'object' &&
      entry.data !== null &&
      Array.isArray(entry.keys)
    return fits ? (entry as KeptEntry) : null
  } catch {
    return null
  }
}

const expired = (entry: KeptEntry, now: number) => now - Date.parse(entry.at) > DAYS * 86_400_000

/** The stored texts of one person's entries, as one string that stays equal until one of them changes. */
export function keptText(owner: string): string {
  try {
    const found: string[] = []
    for (let index = 0; index < localStorage.length; index++) {
      const key = localStorage.key(index)
      if (key?.startsWith(`${PREFIX}${owner}.`)) found.push(localStorage.getItem(key) ?? '')
    }
    return JSON.stringify(found.sort())
  } catch {
    return '[]'
  }
}

/** Newest first, without the ones too old to offer. */
export function keptEntries(text: string, now = Date.now()): KeptEntry[] {
  return (JSON.parse(text) as string[])
    .flatMap((stored) => {
      const entry = parse(stored)
      return entry && !expired(entry, now) ? [entry] : []
    })
    .sort((one, other) => other.at.localeCompare(one.at))
}

export function keptEntry(owner: string, id: string): KeptEntry | null {
  try {
    const entry = parse(localStorage.getItem(keyOf(owner, id)))
    return entry && !expired(entry, Date.now()) ? entry : null
  } catch {
    return null
  }
}

/** False when the device refused it: blocked or full storage. */
export function keepEntry(owner: string, entry: KeptEntry): boolean {
  try {
    localStorage.setItem(keyOf(owner, entry.id), JSON.stringify(entry))
  } catch {
    return false
  }
  changed()
  return true
}

export function dropEntry(owner: string, id: string): void {
  try {
    localStorage.removeItem(keyOf(owner, id))
  } catch {
    return
  }
  changed()
}

/** Takes away everything one person kept on this device, in every company. */
export function dropPerson(userId: string): void {
  try {
    const keys = Array.from({ length: localStorage.length }, (_, index) => localStorage.key(index))
    keys.filter((key) => key?.startsWith(`${PREFIX}${userId}.`)).forEach((key) => localStorage.removeItem(key!))
  } catch {
    return
  }
  changed()
}

/**
 * Sign-out leaves this mark for the other tabs (ERPCO-1063): a form still open in one of them must not write what this person
 * typed back. The next load of the app with the same person signed in takes it away.
 */
export function markSignedOut(userId: string): void {
  try {
    localStorage.setItem(SIGNED_OUT + userId, '1')
  } catch {
    // A device that refuses this refuses the forms' writes too.
  }
}

export function markSignedIn(userId: string): void {
  try {
    localStorage.removeItem(SIGNED_OUT + userId)
  } catch {
    // Blocked storage holds no mark.
  }
}

export function isSignedOut(owner: string): boolean {
  try {
    return localStorage.getItem(SIGNED_OUT + owner.split('.')[0]) !== null
  } catch {
    return false
  }
}

/**
 * Takes away what is too old, whoever it belongs to: a person who left, or whose session ran out, may never open the app on this
 * device again (ERPCO-1055).
 */
export function sweepKept(): void {
  const now = Date.now()
  try {
    const old = Array.from({ length: localStorage.length }, (_, index) => localStorage.key(index)).filter((key) => {
      const entry = key?.startsWith(PREFIX) ? parse(localStorage.getItem(key)) : null
      return entry !== null && expired(entry, now)
    })
    if (old.length === 0) return
    old.forEach((key) => localStorage.removeItem(key!))
  } catch {
    return
  }
  changed()
}

export function subscribeKept(listener: () => void): () => void {
  listeners.add(listener)
  window.addEventListener('storage', listener)
  return () => {
    listeners.delete(listener)
    window.removeEventListener('storage', listener)
  }
}
