import { useIntl } from 'react-intl'
import { message, type MessageKey } from '../i18n/locale'

/** What a row of a journal with states is. `invoiced` is an order an invoice was made from. */
export type RowState = 'posted' | 'invoiced' | 'draft' | 'marked' | 'cancelled'

const LABELS: Record<RowState, MessageKey> = {
  posted: 'sales.status.posted',
  invoiced: 'journal.status.invoiced',
  draft: 'sales.status.draft',
  marked: 'journal.state.marked',
  cancelled: 'journal.status.cancelled',
}

/** A shape for each state, so a state is never told by colour alone. */
export function StateIcon({ state }: { state: RowState }) {
  return (
    <svg className="state-icon" viewBox="0 0 14 14" aria-hidden="true" focusable="false">
      {state === 'draft' && <circle className="state-draft" cx="7" cy="7" r="5.75" />}
      {(state === 'posted' || state === 'invoiced') && (
        <>
          <circle cx="7" cy="7" r="6.5" />
          <path className="state-sign" d="M4 7.2l2.1 2.1L10 5.2" />
        </>
      )}
      {state === 'cancelled' && (
        <>
          <circle className="state-ring" cx="7" cy="7" r="5.75" />
          <path className="state-bar" d="M4.2 7h5.6" />
        </>
      )}
      {state === 'marked' && (
        <>
          <rect x="0.5" y="0.5" width="13" height="13" rx="3" />
          <path className="state-sign" d="M4.2 4.2l5.6 5.6M9.8 4.2l-5.6 5.6" />
        </>
      )}
    </svg>
  )
}

/** Icon plus text. With `iconOnly` (the user hid the column's text) the name is still there for a screen reader and a tooltip. */
export function StatusMark({ state, iconOnly = false }: { state: RowState; iconOnly?: boolean }) {
  const intl = useIntl()
  const text = intl.formatMessage(message(LABELS[state]))
  return (
    <span className="state" data-state={state} title={iconOnly ? text : undefined}>
      <StateIcon state={state} />
      <span className={iconOnly ? 'visually-hidden' : undefined}>{text}</span>
    </span>
  )
}

/** What the marks under a journal mean. */
export function StatusLegend({ states }: { states: readonly RowState[] }) {
  const intl = useIntl()
  return (
    <ul className="journal-legend">
      {states.map((state) => (
        <li key={state}>
          <StatusMark state={state} />
          {state === 'marked' && <span>— {intl.formatMessage(message('journal.legend.marked'))}</span>}
        </li>
      ))}
    </ul>
  )
}
