import { useEffect, useState, useSyncExternalStore } from 'react'
import { useIntl } from 'react-intl'
import { ConfirmDialog } from '../components/ConfirmDialog'
import { message, type MessageKey } from '../i18n/locale'
import { apiFetch } from './apiFetch'
import { loginUrl, redirectToLogin } from './session'
import {
  announceSession,
  checkSession,
  dismissSessionNotice,
  sessionNotice,
  sessionOwner,
  subscribeSessionNotice,
  watchSession,
} from './sessionHold'

/**
 * Tells the user the page's session is gone: ended over unsaved work, or moved to another company or user by another tab
 * Nothing leaves the page until they say so.
 */
export function SessionNotice() {
  const intl = useIntl()
  const loss = useSyncExternalStore(subscribeSessionNotice, sessionNotice)
  const [stuck, setStuck] = useState(false)
  useEffect(watchSession, [])
  if (!loss) return null

  const owner = sessionOwner()
  const moved = loss === 'switched' || loss === 'user'
  const t = (key: MessageKey) => intl.formatMessage(message(key), { email: owner?.email })

  async function switchBack() {
    setStuck(false)
    try {
      const response = await apiFetch('/bff/tenant', {
        method: 'POST',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify({ tenantId: owner?.tenantId }),
      })
      if (response.status !== 204) throw new Error(`/bff/tenant answered ${response.status}`)
      announceSession()
      await checkSession()
    } catch {
      setStuck(true)
    }
  }

  return (
    <ConfirmDialog
      title={t(`session.${loss}.title`)}
      message={
        <>
          {t(`session.${loss}.text`)}
          {loss === 'ended' && (
            <>
              {' '}
              <a href={loginUrl('/')} target="_blank" rel="noopener">
                {t('session.newTab')}
              </a>
            </>
          )}
          {stuck && (
            <span role="alert" className="error">
              <br />
              {t('shell.company.switchBackFailed')}
            </span>
          )}
        </>
      }
      confirmLabel={t(moved ? 'session.reload' : 'session.discard')}
      otherLabel={loss === 'switched' && owner?.tenantId ? t('session.switchBack') : undefined}
      cancelLabel={t('form.leave.no')}
      onConfirm={() => (moved ? location.reload() : redirectToLogin())}
      onOther={() => void switchBack()}
      onCancel={() => {
        setStuck(false)
        dismissSessionNotice()
      }}
    />
  )
}
