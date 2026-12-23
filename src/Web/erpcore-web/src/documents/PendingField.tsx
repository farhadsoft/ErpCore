import { useIntl } from 'react-intl'
import { message } from '../i18n/locale'

/**
 * A document's number or date before the server gives it (GH #881): quiet text in the field's place, since a box would ask to be
 * typed in. The date keeps its own place for when it can be chosen (GH #786).
 */
export function PendingField({ label, className }: { label: string; className?: string }) {
  const intl = useIntl()
  return (
    <div className={className}>
      <span>{label}</span>
      <span className="field-pending">{intl.formatMessage(message('form.assignedOnPost'))}</span>
    </div>
  )
}
