/*
 * Who was chosen last on this device, kept for each signed-in user and company (ERPCO-548). Sign-out and a company switch
 * forget it. Whether the own name was asked already is kept apart, so that question stays asked once.
 */

const CHOICE = 'erpcore.employee.'
const ASKED = 'erpcore.employeeAsked.'
/** How many recently chosen ids are kept, for the row of names on a phone. */
const RECENT = 3

export type Remembered = { id: string; name: string; recent: string[] }

const listeners = new Set<() => void>()
/** What storage would not take (blocked, or full): it lasts as long as the page and stands before the stored text. */
const unsaved = new Map<string, string>()

const changed = () => listeners.forEach((listener) => listener())

function read(key: string): string | null {
  const held = unsaved.get(key)
  if (held !== undefined) return held
  try {
    return localStorage.getItem(key)
  } catch {
    return null
  }
}

function write(key: string, value: string | null): void {
  try {
    if (value === null) localStorage.removeItem(key)
    else localStorage.setItem(key, value)
    unsaved.delete(key)
  } catch {
    if (value === null) unsaved.delete(key)
    else unsaved.set(key, value)
  }
  changed()
}

export function subscribeChoice(listener: () => void): () => void {
  listeners.add(listener)
  window.addEventListener('storage', listener)
  return () => {
    listeners.delete(listener)
    window.removeEventListener('storage', listener)
  }
}

/** The stored text, stable between changes, so React can compare it. */
export const storedChoice = (owner: string): string | null => read(CHOICE + owner)

export function parseChoice(stored: string | null): Remembered | null {
  try {
    const value = JSON.parse(stored ?? 'null') as Partial<Remembered> | null
    if (typeof value?.id !== 'string' || typeof value.name !== 'string') return null
    const recent = Array.isArray(value.recent) ? value.recent.filter((id) => typeof id === 'string') : []
    return { id: value.id, name: value.name, recent }
  } catch {
    return null
  }
}

export function rememberChoice(owner: string, id: string, name: string): void {
  const before = parseChoice(storedChoice(owner))?.recent ?? []
  const recent = [id, ...before.filter((other) => other !== id)].slice(0, RECENT)
  write(CHOICE + owner, JSON.stringify({ id, name, recent }))
}

export const forgetChoice = (owner: string): void => write(CHOICE + owner, null)

/** Sign-out and a company switch: nobody's choice stays on the device. */
export function forgetEmployeeChoices(): void {
  for (const key of [...unsaved.keys()]) if (key.startsWith(CHOICE)) unsaved.delete(key)
  try {
    for (let index = localStorage.length - 1; index >= 0; index--) {
      const key = localStorage.key(index)
      if (key?.startsWith(CHOICE)) localStorage.removeItem(key)
    }
  } catch {
    // Nothing was stored there either.
  }
  changed()
}

export const wasAsked = (owner: string): boolean => read(ASKED + owner) !== null

export const markAsked = (owner: string): void => write(ASKED + owner, '1')
