import { useRef, type ReactNode } from 'react'
import { useIntl } from 'react-intl'
import { ConfirmDialog, type ConfirmDetail } from '../components/ConfirmDialog'
import { useDisplayFormat } from '../i18n/displayFormat'
import { formatMoney } from '../i18n/format'
import { message, type MessageKey } from '../i18n/locale'
import { amountRow, PendingLines, PostLines, usePostTotals, type PostedLines } from './PostLines'

/** A shop's invoice that will leave a named customer owing (decision 182). `onTake` posts it and takes the money. */
export type ShopDebt = { customer: string; left: string; currency: string; onTake?: () => void }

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
  debt,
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
  /** A sale on credit is said as one, and offers to take the money (without `onTake`, the member may not record it). */
  debt?: ShopDebt
  onConfirm: () => void
  onCancel: () => void
}) {
  const intl = useIntl()
  const totals = usePostTotals(lines)
  const format = useDisplayFormat()
  const say = (key: MessageKey, values?: Record<string, string>) => intl.formatMessage(message(key), values)
  const no = useRef<HTMLButtonElement>(null)
  // The button that was pressed goes away with the failure; the safe answer takes the focus back.
  const retry = () => {
    no.current?.focus()
    pending?.onRetry()
  }
  const answer = !debt ? 'journal.confirm.yes' : debt.onTake ? 'shopDebt.takeNow' : 'shopDebt.onDebt'
  return (
    <ConfirmDialog
      // Three answers need their own places on a phone.
      className={lines || pending ? (debt?.onTake ? 'posting debt' : 'posting') : undefined}
      title={say(debt ? 'shopDebt.title' : title)}
      details={details}
      list={
        <>
          {pending ? <PendingLines failed={pending.failed} onRetry={retry} /> : lines && <PostLines {...lines} />}
          {notice}
        </>
      }
      totals={pending?.amount === undefined ? totals : [amountRow(say('form.totals.gross'), pending.amount)]}
      message={
        <>
          {debt && (
            <span className="state-banner confirm-debt">
              {say('shopDebt.banner', { customer: debt.customer, amount: formatMoney(debt.left, debt.currency, format) })}
              {!debt.onTake && ` ${say('shopDebt.noRight')}`}
            </span>
          )}
          {say(consequence)}
        </>
      }
      confirmLabel={say(answer)}
      otherLabel={debt?.onTake ? say('shopDebt.onDebt') : undefined}
      cancelLabel={say('journal.confirm.no')}
      confirmDisabled={pending !== undefined || waiting}
      cancelRef={no}
      onConfirm={debt?.onTake ?? onConfirm}
      onOther={onConfirm}
      onCancel={onCancel}
    />
  )
}
