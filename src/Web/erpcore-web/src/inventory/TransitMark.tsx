import { useIntl } from 'react-intl'
import { message, type MessageKey } from '../i18n/locale'
import type { TransitMarkKind } from './transit'

export const MARK_LABELS: Record<TransitMarkKind, MessageKey> = {
  way: 'transit.mark.way',
  difference: 'transit.mark.difference',
  back: 'transit.mark.back',
  received: 'transit.mark.received',
  closed: 'transit.mark.closed',
}

/** A shape for each mark, so it is never told by colour alone. */
function Icon({ kind }: { kind: TransitMarkKind }) {
  return (
    <svg className="state-icon" viewBox="0 0 14 14" aria-hidden="true" focusable="false">
      {kind === 'difference' ? <path d="M7 .8L13.6 13H.4z" /> : null}
      {kind === 'closed' ? <rect x="0.5" y="0.5" width="13" height="13" rx="3" /> : null}
      {kind === 'way' || kind === 'back' || kind === 'received' ? <circle cx="7" cy="7" r="6.5" /> : null}
      {kind === 'way' && <path className="state-sign" d="M3.5 7h6.5M7.2 4.2L10 7l-2.8 2.8" />}
      {kind === 'back' && <path className="state-sign" d="M6 3.8L3.8 6 6 8.2M4 6h4a2.2 2.2 0 010 4.4H7" />}
      {kind === 'received' && <path className="state-sign" d="M4 7.2l2.1 2.1L10 5.2" />}
      {kind === 'difference' && <path className="state-sign" d="M7 5v3.6M7 10.6v.4" />}
      {kind === 'closed' && <path className="state-sign" d="M4 7h6" />}
    </svg>
  )
}

/** Where a transfer stands, icon and words; a transfer can have two. */
export function TransitMarks({ marks }: { marks: readonly TransitMarkKind[] }) {
  const intl = useIntl()
  return (
    <span className="transit-marks">
      {marks.map((kind) => (
        <span className="state" data-state={`transit-${kind}`} key={kind}>
          <Icon kind={kind} />
          <span>{intl.formatMessage(message(MARK_LABELS[kind]))}</span>
        </span>
      ))}
    </span>
  )
}
