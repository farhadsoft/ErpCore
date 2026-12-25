import { useRef, type ReactNode } from 'react'
import { useIntl } from 'react-intl'
import { ConfirmDialog, type ConfirmDetail } from '../components/ConfirmDialog'
import { message, type MessageKey } from '../i18n/locale'
import { amountRow, PendingLines, PostLines, usePostTotals, type PostedLines } from './PostLines'

/**
 * The question before anything is posted. Posting cannot be undone, so Enter does not confirm: "Xeyr" holds the focus
 * (ERPCO-270).
 */
export function PostConfirm({
  title = 'journal.post.title',
  details,
  lines,
  pending,
  notice,
  waiting = false,
  consequence,
  onConfirm,
  onCancel,
}: {
  title?: MessageKey
  details: ConfirmDetail[]
  /** What is being posted: the lines and their totals (GH #968). */
  lines?: PostedLines
  /**
   * The lines are not here yet: Yes waits for them. `amount` is what the list row already says, and stands in for the totals;
   * without it the totals of `lines` stay.
   */
  pending?: { failed: boolean; amount?: ReactNode; onRetry: () => void }
  /** A warning about the posting, under the lines. It refuses nothing; `waiting` keeps Yes off until it is known. */
  notice?: ReactNode
  waiting?: boolean
  consequence: MessageKey
  onConfirm: () => void
  onCancel: () => void
}) {
  const intl = useIntl()
  const totals = usePostTotals(lines)
  const no = useRef<HTMLButtonElement>(null)
  // The button that was pressed goes away with the failure; the safe answer takes the focus back.
  const retry = () => {
    no.current?.focus()
    pending?.onRetry()
  }
  return (
    <ConfirmDialog
      className={lines || pending ? 'posting' : undefined}
      title={intl.formatMessage(message(title))}
      details={details}
      list={
        <>
          {pending ? <PendingLines failed={pending.failed} onRetry={retry} /> : lines && <PostLines {...lines} />}
          {notice}
        </>
      }
      totals={pending?.amount === undefined ? totals : [amountRow(intl.formatMessage(message('form.totals.gross')), pending.amount)]}
      message={intl.formatMessage(message(consequence))}
      confirmLabel={intl.formatMessage(message('journal.confirm.yes'))}
      cancelLabel={intl.formatMessage(message('journal.confirm.no'))}
      confirmDisabled={pending !== undefined || waiting}
      cancelRef={no}
      onConfirm={onConfirm}
      onCancel={onCancel}
    />
  )
}
