/*
 * The one thing a form does to be kept: it says on each change what it holds, and this writes it. The same forms are known here
 * while they are open, so a strip can go to the window of one, and leaving through "Çıx" or sign-out drops what was typed.
 */
import { ActionKeys } from '../sales/actionKeys'
import { dropEntry, dropPerson, isSignedOut, keepEntry, keptEntry, markSignedOut, type Kept, type KeptEntry } from './store'

/** What the form holds; `pending` is true while a request it sent has no answer. */
export type Make = (pending: boolean) => Kept

export type Holding = {
  /** Something here is not saved on the server. */
  dirty: boolean
  /** The server keeps a draft of it. */
  stored: boolean
}

/** The forms open in this run, with the window each sits in. */
const open = new Map<KeptForm, string | null>()

const lockName = (id: string) => `erpcore.kept.${id}`

/** Why a form is not kept: the device would not take it, or its person signed out in another tab. */
export type NotKept = 'failed' | 'signedOut'

export class KeptForm {
  readonly id: string
  readonly keys: ActionKeys
  private readonly owner: string | null
  /** An entry of this form is on the device. */
  private exists: boolean
  /** The content last written or dropped: the same content is not written again, so `at` says when it changed. */
  private seen = ''
  private make: Make | null = null
  private holding: Holding = { dirty: false, stored: false }
  private mounted = false
  private refused: NotKept | null = null
  private readonly listeners = new Set<() => void>()

  constructor(owner: string | null, id: string | null) {
    this.owner = owner
    const entry = owner && id ? keptEntry(owner, id) : null
    this.id = id ?? crypto.randomUUID()
    this.exists = entry !== null
    this.keys = new ActionKeys(entry?.keys, () => this.write())
  }

  /** Why the last change was not written. */
  readonly failed = () => this.refused

  readonly subscribe = (listener: () => void) => {
    this.listeners.add(listener)
    return () => void this.listeners.delete(listener)
  }

  /** What the form holds now; null when there is nothing to keep any more. */
  set(make: Make | null, holding: Holding): void {
    this.holding = holding
    this.make = make
    // Nothing typed and no draft on the server: there is nothing to go on with.
    if (!make || (!holding.dirty && !holding.stored)) return this.drop()
    // A stored document that was only looked at is in its list already.
    if (!holding.dirty && !this.exists) return
    this.write()
  }

  /** Removes the entry. The same content is not written again; the next change is. */
  drop(): void {
    if (this.make) this.seen = this.signature(this.make(this.keys.entries().length > 0))
    else this.seen = ''
    if (this.owner && this.exists) dropEntry(this.owner, this.id)
    this.exists = false
    this.fail(null)
  }

  /** Held while the form is on screen or in a window. */
  mount(window: string | null): () => void {
    this.mounted = true
    open.set(this, window)
    // Another tab does not offer what is being typed here.
    let release = () => {}
    const held = new Promise<void>((resolve) => (release = resolve))
    void navigator.locks?.request(lockName(this.id), () => held).catch(() => {})
    return () => {
      release()
      this.mounted = false
      // A development build mounts twice; only a form that stays gone is closed.
      queueMicrotask(() => {
        if (this.mounted) return
        open.delete(this)
        // Closed with everything saved: the draft is in its list, so no copy is offered.
        if (!this.holding.dirty) this.drop()
      })
    }
  }

  private signature(kept: Kept): string {
    return JSON.stringify([kept, this.keys.entries()])
  }

  private write(): void {
    if (!this.owner || !this.make) return
    const keys = this.keys.entries()
    const kept = this.make(keys.length > 0)
    const signature = this.signature(kept)
    if (signature === this.seen) return
    // Signed out in another tab: nothing goes back on the device, and the form says it is not kept (ERPCO-1063).
    if (isSignedOut(this.owner)) return this.fail('signedOut')
    const entry: KeptEntry = { ...kept, v: 1, id: this.id, at: new Date().toISOString(), keys }
    const written = keepEntry(this.owner, entry)
    if (written) {
      this.seen = signature
      this.exists = true
    }
    this.fail(written ? null : 'failed')
  }

  private fail(refused: NotKept | null): void {
    if (this.refused === refused) return
    this.refused = refused
    this.listeners.forEach((listener) => listener())
  }
}

/** The window of the form that holds this entry, null for one outside a window; undefined when none is open. */
export function keptWindow(id: string): string | null | undefined {
  for (const [form, window] of open) if (form.id === id) return window
  return undefined
}

export const openKeptIds = (): string[] => [...open.keys()].map((form) => form.id)

/** The person chose to lose what is typed ("Çıx"): in one window, or in all of them. */
export function discardKept(window?: string): void {
  for (const [form, own] of open) if (window === undefined || own === window) form.drop()
}

/**
 * Sign-out, asked about or not (decision 222): nothing this person kept stays on the device. A session that ran out keeps it.
 * The open forms go first, so that they do not write their content again.
 */
export function forgetKept(userId: string): void {
  discardKept()
  dropPerson(userId)
  markSignedOut(userId)
}

/** The strip's "Delete". */
export function deleteKept(owner: string, id: string): void {
  for (const form of open.keys()) if (form.id === id) form.drop()
  dropEntry(owner, id)
}
