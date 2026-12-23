import { useIntl } from 'react-intl'
import { message } from '../i18n/locale'
import { ConfirmDialog } from './ConfirmDialog'

/**
 * The one question before several windows close and some hold unsaved work (GH #817): it names them, and nothing closes until it is
 * answered. "Close the rest" is offered when there is a window with nothing to lose; Cancel takes the focus.
 */
export function UnsavedWindowsDialog({
  names,
  onCloseRest,
  onCloseAll,
  onCancel,
}: {
  names: string[]
  onCloseRest?: () => void
  onCloseAll: () => void
  onCancel: () => void
}) {
  const intl = useIntl()
  const unsaved = intl.formatMessage(message('nav.window.unsaved'))

  return (
    <ConfirmDialog
      className="unsaved-dialog"
      title={intl.formatMessage(message('nav.window.bulk.title'), { count: names.length })}
      details={names.map((name) => [name, unsaved])}
      message={intl.formatMessage(message('nav.window.bulk.message'))}
      confirmLabel={onCloseRest && intl.formatMessage(message('nav.window.bulk.rest'))}
      otherLabel={intl.formatMessage(message('nav.window.bulk.drop'))}
      cancelLabel={intl.formatMessage(message('journal.confirm.cancel'))}
      onConfirm={onCloseRest}
      onOther={onCloseAll}
      onCancel={onCancel}
    />
  )
}
