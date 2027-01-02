import { useEffect, useLayoutEffect, useState, useSyncExternalStore } from 'react'
import { useAuth } from '../auth/AuthProvider'
import { useWindowState } from '../components/windowContext'
import { KeptForm, type Holding, type Make, type NotKept } from './keptForm'
import { ownerOf } from './store'

/** `id` is the entry the form goes on with; null for a form that was not offered one. */
export function useKeptForm(id: string | null) {
  const { user } = useAuth()
  const { key } = useWindowState()
  const [form] = useState(() => new KeptForm(ownerOf(user), id))
  const failed = useSyncExternalStore(form.subscribe, form.failed)
  useLayoutEffect(() => form.mount(key), [form, key])
  return { form, failed }
}

/**
 * Says what the form holds after each change, and answers what the form says about it. `active` is false for a form that is not
 * kept at all (read only, a credit note); `done` once it is recorded.
 */
export function useKeeping(
  { form, failed }: ReturnType<typeof useKeptForm>,
  { active, done, make, ...holding }: Holding & { active: boolean; done: boolean; make: Make },
): 'kept' | NotKept | null {
  useLayoutEffect(() => {
    if (done) form.set(null, holding)
    else if (active) form.set(make, holding)
  })
  const status = !active || done || !holding.dirty ? null : (failed ?? 'kept')
  const warns = status !== null && status !== 'kept'
  // The only case a reload would still lose something, so the browser is asked to say so. iPhones do not.
  useEffect(() => {
    if (!warns) return
    const warn = (event: BeforeUnloadEvent) => event.preventDefault()
    window.addEventListener('beforeunload', warn)
    return () => window.removeEventListener('beforeunload', warn)
  }, [warns])
  return status
}
