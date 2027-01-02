import { createContext, useContext, useEffect, useState, type ReactNode } from 'react'
import { useIntl } from 'react-intl'
import { LoadError } from '../components/states'
import { message } from '../i18n/locale'
import { plainReason } from '../i18n/plainReason'
import { markSignedIn } from '../kept/store'
import { getUser, redirectToLogin, type SessionUser } from './session'
import { announceSession, rememberSession } from './sessionHold'

interface AuthState {
  user: SessionUser | null
}

const AuthContext = createContext<AuthState>({ user: null })

export function useAuth(): AuthState {
  return useContext(AuthContext)
}

/** Loads the session before the app renders; an anonymous visitor is sent to the host's login. */
export function AuthProvider({ children }: { children: ReactNode }) {
  const [user, setUser] = useState<SessionUser | null>(null)
  const [loading, setLoading] = useState(true)
  const [error, setError] = useState<Error | null>(null)
  const intl = useIntl()

  useEffect(() => {
    let cancelled = false
    getUser()
      .then((current) => {
        if (cancelled) return
        if (current === null) {
          redirectToLogin()
          return
        }
        rememberSession(current)
        // Signed in again: forms may be kept on this device again, in every tab.
        markSignedIn(current.userId)
        // A sign-in lands here: the other tabs may now be working for somebody or something else.
        announceSession()
        setUser(current)
      })
      .catch((cause: unknown) => {
        if (!cancelled) setError(cause instanceof Error ? cause : new Error(String(cause)))
      })
      .finally(() => {
        if (!cancelled) setLoading(false)
      })

    return () => {
      cancelled = true
    }
  }, [])

  if (error !== null || loading || !user) {
    return (
      <div className="state-start">
        {error !== null ? (
          <LoadError
            text={intl.formatMessage(message('state.start.failed'), { reason: plainReason(intl, error) })}
            cause={error}
            onRetry={() => window.location.reload()}
          />
        ) : (
          <p role="status">{intl.formatMessage(message(loading ? 'sales.list.loading' : 'state.start.redirect'))}</p>
        )}
      </div>
    )
  }

  return <AuthContext.Provider value={{ user }}>{children}</AuthContext.Provider>
}
