import { useIntl } from 'react-intl'
import { ProblemText } from '../components/ProblemText'
import { message, type MessageKey } from '../i18n/locale'
import type { Said } from '../i18n/useProblemTitle'
import type { RetailBuyer } from '../sales/retail'

/** Why another shop's retail buyer cannot stay, with the one button that puts this shop's buyer (ERPCO-512). */
export function RetailFix({
  said,
  buyer,
  disabled,
  onUse,
}: {
  said: Said
  buyer: RetailBuyer
  disabled: boolean
  onUse: () => void
}) {
  const intl = useIntl()
  return (
    <div className="state-banner retail-fix" role="alert">
      <span>
        <ProblemText said={said} />
      </span>
      <button type="button" className="journal-button" disabled={disabled} onClick={onUse}>
        {intl.formatMessage(message('retail.use'), { name: buyer.name })}
      </button>
    </div>
  )
}

/** What the shop rule did to the customer box; it is always there, so a change of it is read out. */
export function RetailHint({ text }: { text: MessageKey | null }) {
  const intl = useIntl()
  return (
    <p className="muted retail-hint" role="status">
      {text && intl.formatMessage(message(text))}
    </p>
  )
}

/** A retail sale that owes money again, its payment undone: it is paid in full (ERPCO-512). Without the right there is no button. */
export function RetailUnpaid({ onTake }: { onTake?: () => void }) {
  const intl = useIntl()
  return (
    <div className="state-banner refund-band retail-unpaid">
      <span>{intl.formatMessage(message(onTake ? 'retail.unpaid.banner' : 'retail.unpaid.noRight'))}</span>
      {onTake && (
        <button type="button" className="journal-button primary" onClick={onTake}>
          {intl.formatMessage(message('retail.unpaid.take'))}
        </button>
      )}
    </div>
  )
}
