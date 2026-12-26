import { createContext, useCallback, useContext, useEffect, useState, type ReactNode } from 'react'
import { getCalendar, getCompanyFormat } from '../settings/api'
import { CompanyZoneContext, DisplayFormatProvider } from './displayFormat'
import type { DisplayFormat } from './format'

type Loaded = { tenantId: string; format: DisplayFormat | null }

const PublishContext = createContext<(format: DisplayFormat | null) => void>(() => {})

/** Tells every screen the format the company has just saved, so it follows with no reload. */
export function usePublishCompanyFormat(): (format: DisplayFormat | null) => void {
  return useContext(PublishContext)
}

const PublishZoneContext = createContext<(timeZone: string) => void>(() => {})

/** Tells every screen the time zone the company has just saved. */
export function usePublishCompanyZone(): (timeZone: string) => void {
  return useContext(PublishZoneContext)
}

/**
 * Loads the saved display format and the time zone of the session's company and gives them to every screen below. Each answer
 * is kept with the company it was asked for, so after a switch the other company's is never applied. Until it arrives, and when
 * it cannot be read, screens use the preset of the user's language and the browser's clock: the app never waits for it.
 */
export function CompanyFormatProvider({ tenantId, children }: { tenantId: string | undefined; children: ReactNode }) {
  const [loaded, setLoaded] = useState<Loaded | null>(null)
  const [zone, setZone] = useState<{ tenantId: string; timeZone: string } | null>(null)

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
    getCalendar(abort.signal).then(
      ({ timeZone }) => {
        if (!abort.signal.aborted && typeof timeZone === 'string') {
          setZone((now) => (now?.tenantId === tenantId ? now : { tenantId, timeZone }))
        }
      },
      () => {},
    )
    return () => abort.abort()
  }, [tenantId])

  const publishZone = useCallback(
    (timeZone: string) => {
      if (tenantId !== undefined) setZone({ tenantId, timeZone })
    },
    [tenantId],
  )

  const publish = useCallback(
    (format: DisplayFormat | null) => {
      if (tenantId !== undefined) setLoaded({ tenantId, format })
    },
    [tenantId],
  )

  return (
    <PublishContext.Provider value={publish}>
      <PublishZoneContext.Provider value={publishZone}>
        <CompanyZoneContext.Provider value={zone !== null && zone.tenantId === tenantId ? zone.timeZone : undefined}>
          <DisplayFormatProvider companyFormat={loaded !== null && loaded.tenantId === tenantId ? loaded.format : null}>
            {children}
          </DisplayFormatProvider>
        </CompanyZoneContext.Provider>
      </PublishZoneContext.Provider>
    </PublishContext.Provider>
  )
}
