import { useEffect, useState } from 'react'
import { useWindowState } from '../components/windowContext'

type Loaded<T> = { key: string; data: T | null; failure: unknown }

/**
 * One read for the request `key` names; `null` asks nothing. An answer counts only for the request on screen: until it arrives the
 * screen is loading, and a late answer to an earlier one is dropped.
 */
export function useRead<T>(key: string | null, read: (signal: AbortSignal) => Promise<T>) {
  const [attempt, setAttempt] = useState(0)
  const { visit } = useWindowState()
  const [loaded, setLoaded] = useState<Loaded<T> | null>(null)
  const request = key === null ? null : JSON.stringify([key, attempt])
  const current = request !== null && loaded?.key === request ? loaded : null

  useEffect(() => {
    if (request === null) return
    const abort = new AbortController()
    read(abort.signal).then(
      (data) => !abort.signal.aborted && setLoaded({ key: request, data, failure: null }),
      (failure: unknown) => !abort.signal.aborted && setLoaded({ key: request, data: null, failure }),
    )
    return () => abort.abort()
    // `request` is the request: `read` is new on every render.
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [request, visit])

  return {
    data: current?.data ?? null,
    failure: current?.failure ?? null,
    loading: request !== null && !current,
    retry: () => setAttempt((previous) => previous + 1),
  }
}
