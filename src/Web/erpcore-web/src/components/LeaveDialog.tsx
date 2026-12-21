import { useIntl } from 'react-intl'
import { message } from '../i18n/locale'
import { ConfirmDialog } from './ConfirmDialog'

/** "Changes are not saved. Leave?", asked by a form's own back control and by the shell's clicks. Stay takes the focus. */
export function LeaveDialog({ problem, onLeave, onStay }: { problem?: string; onLeave: () => void; onStay: () => void }) {
  const intl = useIntl()

  return (
    <ConfirmDialog
      title={intl.formatMessage(message('form.leave.confirm'))}
      message={problem}
      confirmLabel={intl.formatMessage(message('form.leave.yes'))}
      cancelLabel={intl.formatMessage(message('form.leave.no'))}
      onConfirm={onLeave}
      onCancel={onStay}
    />
  )
}
