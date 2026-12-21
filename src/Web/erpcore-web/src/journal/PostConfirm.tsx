import { useIntl } from 'react-intl'
import { ConfirmDialog, type ConfirmDetail } from '../components/ConfirmDialog'
import { message, type MessageKey } from '../i18n/locale'

/**
 * The question before anything is posted. Posting cannot be undone, so Enter does not confirm: "Xeyr" holds the focus
 * (ERPCO-270).
 */
export function PostConfirm({
  title = 'journal.post.title',
  details,
  consequence,
  onConfirm,
  onCancel,
}: {
  title?: MessageKey
  details: ConfirmDetail[]
  consequence: MessageKey
  onConfirm: () => void
  onCancel: () => void
}) {
  const intl = useIntl()
  return (
    <ConfirmDialog
      title={intl.formatMessage(message(title))}
      details={details}
      message={intl.formatMessage(message(consequence))}
      confirmLabel={intl.formatMessage(message('journal.confirm.yes'))}
      cancelLabel={intl.formatMessage(message('journal.confirm.no'))}
      onConfirm={onConfirm}
      onCancel={onCancel}
    />
  )
}
