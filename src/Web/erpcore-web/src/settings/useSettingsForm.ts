import { useEffect, useState } from 'react'
import { ForbiddenError } from '../auth/apiFetch'
import { useUnsavedChanges } from '../unsaved'

/** Equal by content: the server does not promise the order of an object's keys. */
function same(a: unknown, b: unknown): boolean {
  if (Object.is(a, b)) return true
  if (typeof a !== 'object' || typeof b !== 'object' || a === null || b === null) return false
  const left = a as Record<string, unknown>
  const right = b as Record<string, unknown>
  const keys = Object.keys(left)
  return keys.length === Object.keys(right).length && keys.every((key) => same(left[key], right[key]))
}

type Options<T> = {
  /** The saved values. */
  load: (signal: AbortSignal) => Promise<T>
  /** Saves the draft and answers what is saved now. */
  persist: (draft: T, saved: T) => Promise<T>
  /** A save made of several requests may stop part way, so what the server holds is read again. */
  reloadAfterFailure?: boolean
}

/**
 * The life of one settings tab: load, edit a draft, save or discard. An unsaved draft is registered as unsaved work, so leaving
 * asks first. A 403 on a save locks the form and puts the saved values back (the session carries no permission list, so the
 * server's answer is the first thing that can say it).
 */
export function useSettingsForm<T>({ load, persist, reloadAfterFailure = false }: Options<T>) {
  const [values, setValues] = useState<{ saved: T; draft: T } | null>(null)
  const [loadFailure, setLoadFailure] = useState<{ cause: unknown } | null>(null)
  const [saveFailure, setSaveFailure] = useState<{ cause: unknown; sent: T } | null>(null)
  const [denied, setDenied] = useState(false)
  const [saving, setSaving] = useState(false)
  const [justSaved, setJustSaved] = useState(false)
  // Reading again after a failed save replaces the draft, so the form stays locked for it as it does for the save.
  const [reloading, setReloading] = useState(false)
  const [tick, setTick] = useState(0)
  const [discards, setDiscards] = useState(0)
  const dirty = values !== null && !same(values.draft, values.saved)
  useUnsavedChanges(dirty)

  useEffect(() => {
    const abort = new AbortController()
    load(abort.signal).then(
      (loaded) => {
        if (abort.signal.aborted) return
        setReloading(false)
        setLoadFailure(null)
        setValues({ saved: loaded, draft: loaded })
      },
      (cause: unknown) => {
        if (abort.signal.aborted) return
        setReloading(false)
        setLoadFailure({ cause })
      },
    )
    return () => abort.abort()
    // `load` is rebuilt on every render; `tick` is what asks for the values again.
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [tick])

  function edit(change: (draft: T) => T) {
    setJustSaved(false)
    setValues((now) => now && { saved: now.saved, draft: change(now.draft) })
  }

  function discard() {
    setSaveFailure(null)
    setValues((now) => now && { saved: now.saved, draft: now.saved })
    setDiscards((now) => now + 1)
  }

  async function save() {
    if (values === null || !dirty || saving || reloading || denied) return
    const { saved, draft } = values
    setSaving(true)
    setSaveFailure(null)
    try {
      const next = await persist(draft, saved)
      setValues({ saved: next, draft: next })
      setJustSaved(true)
    } catch (cause) {
      if (cause instanceof ForbiddenError) {
        setDenied(true)
        setValues({ saved, draft: saved })
      } else {
        setSaveFailure({ cause, sent: draft })
        if (reloadAfterFailure) {
          setReloading(true)
          setTick((now) => now + 1)
        }
      }
    } finally {
      setSaving(false)
    }
  }

  return {
    draft: values?.draft,
    dirty,
    saving: saving || reloading,
    denied,
    justSaved,
    /** Grows with each Discard: a tab keys on it whatever it remembers beside the draft. */
    discards,
    loadFailure,
    /** Why the last save was refused, and the draft it sent, which the user may have changed since. */
    saveFailure,
    edit,
    discard,
    save: () => void save(),
    retry: () => {
      setLoadFailure(null)
      setTick((now) => now + 1)
    },
  }
}

export type SettingsFormState<T> = ReturnType<typeof useSettingsForm<T>>
