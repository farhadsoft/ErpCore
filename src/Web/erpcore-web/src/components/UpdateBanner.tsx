import { useSyncExternalStore } from 'react'
import { useIntl } from 'react-intl'
import { message } from '../i18n/locale'
import { currentNotice, subscribeNotice } from '../pwa'

/**
 * The page is running an older bundle than the server. Non-blocking on purpose: it is a `status`, not a dialog, so it never
 * takes the focus of whatever the user is typing into, and the reload is their click. `role="status"` also announces it. The strings
 * come from the active catalog (`locales/en.json`, `locales/az.json`), never from JSX; `message()` keeps the ids typed.
 */
export function UpdateBanner() {
  const intl = useIntl()
  const notice = useSyncExternalStore(subscribeNotice, currentNotice)

  if (!notice) return null

  return (
    <div className="update-banner" role="status">
      <span>
        {notice === 'incompatible'
          ? intl.formatMessage(message('update.incompatible'))
          : intl.formatMessage(message('update.available'))}
      </span>
      <button type="button" onClick={() => window.location.reload()}>
        {intl.formatMessage(message('update.reload'))}
      </button>
    </div>
  )
}
