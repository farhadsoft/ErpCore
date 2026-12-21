import { createContext, useCallback, useContext, useEffect, useState, type ReactNode } from 'react'
import { getCompanyFormat } from '../settings/api'
import { DisplayFormatProvider } from './displayFormat'
import type { DisplayFormat } from './format'

type Loaded = { tenantId: string; format: DisplayFormat | null }

const PublishContext = createContext<(format: DisplayFormat | null) => void>(() => {})

/** Tells every screen the format the company has just saved, so it follows with no reload. */
export function usePublishCompanyFormat(): (format: DisplayFormat | null) => void {
  return useContext(PublishContext)
}

/**
 * Loads the saved display format of the session's company and gives it to every screen below. The answer is kept with
 * the company it was asked for, so after a switch the other company's format is never applied. Until it arrives, and when it cannot
 * be read, screens use the preset of the user's language: the app never waits for it.
 */
export function CompanyFormatProvider({ tenantId, children }: { tenantId: string | undefined; children: ReactNode }) {
  const [loaded, setLoaded] = useState<Loaded | null>(null)

  useEffect(() => {
    if (tenantId === undefined) return
    const abort = new AbortController()
    getCompanyFormat(abort.signal).then(
      (format) => {
        // A format saved while this answer was on its way is newer than the answer.
        if (!abort.signal.aborted) setLoaded((now) => (now?.tenantId === tenantId ? now : { tenantId, format }))
      },
      () => {},
    )
    return () => abort.abort()
  }, [tenantId])

  const publish = useCallback(
    (format: DisplayFormat | null) => {
      if (tenantId !== undefined) setLoaded({ tenantId, format })
    },
    [tenantId],
  )

  return (
    <PublishContext.Provider value={publish}>
      <DisplayFormatProvider companyFormat={loaded !== null && loaded.tenantId === tenantId ? loaded.format : null}>
        {children}
      </DisplayFormatProvider>
    </PublishContext.Provider>
  )
}
