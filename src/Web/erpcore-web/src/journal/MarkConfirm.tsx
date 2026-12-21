import { useIntl } from 'react-intl'
import { ConfirmDialog, type ConfirmDetail } from '../components/ConfirmDialog'
import { message } from '../i18n/locale'

/**
 * The question before something is marked for deletion, from the toolbar button or the Del key. The mark can be taken off later,
 * so Enter answers yes (ERPCO-270). `record` is for a catalogue record; everything else is a document in a journal.
 */
export function MarkConfirm({
  details,
  record,
  onConfirm,
  onCancel,
}: {
  details: ConfirmDetail[]
  record?: boolean
  onConfirm: () => void
  onCancel: () => void
}) {
  const intl = useIntl()
  return (
    <ConfirmDialog
      title={intl.formatMessage(message(record ? 'journal.mark.confirm' : 'journal.mark.title'))}
      details={details}
      message={intl.formatMessage(message(record ? 'journal.mark.consequence.record' : 'journal.mark.consequence.document'))}
      confirmLabel={intl.formatMessage(message('journal.confirm.yes'))}
      cancelLabel={intl.formatMessage(message('journal.confirm.no'))}
      enterConfirms
      onConfirm={onConfirm}
      onCancel={onCancel}
    />
  )
}
