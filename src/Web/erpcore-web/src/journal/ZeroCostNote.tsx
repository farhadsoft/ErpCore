import { useIntl } from 'react-intl'
import { message } from '../i18n/locale'

export function WarnIcon() {
  return (
    <svg className="warn-icon" viewBox="0 0 14 14" aria-hidden="true" focusable="false">
      <path d="M7 1.2 13.4 12.6H.6z" />
      <path d="M7 5.4v3.4M7 10.6v.1" />
    </svg>
  )
}

/** "Cost 0" under a number or a cost: told by shape and words, not by colour alone (GH #772). */
export function ZeroCostNote() {
  const intl = useIntl()
  return (
    <span className="cell-note">
      <WarnIcon />
      {intl.formatMessage(message('stockDoc.zeroCost'))}
    </span>
  )
}
