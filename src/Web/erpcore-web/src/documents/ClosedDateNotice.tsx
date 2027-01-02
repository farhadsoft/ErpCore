import { useIntl } from 'react-intl'
import { useDisplayFormat } from '../i18n/displayFormat'
import { formatDate } from '../i18n/format'
import { message } from '../i18n/locale'
import { useRead } from '../ledger/useRead'
import { getCalendar } from '../settings/api'

/**
 * Said in the question before a post when the document is dated in the closed period, so the refusal does not come only after "Yes"
 * (ERPCO-1072). A warning: the server decides. A calendar that cannot be read says nothing.
 */
export function ClosedDateNotice({ date, creditNote = false }: { date: string; creditNote?: boolean }) {
  const intl = useIntl()
  const format = useDisplayFormat()
  const closed = useRead('calendar', getCalendar).data?.closedUntil
  if (!closed || !date || date > closed) return null
  return (
    <p className="state-banner confirm-debt" role="alert">
      {intl.formatMessage(message(creditNote ? 'confirm.post.closed.creditNote' : 'confirm.post.closed'), {
        closed: formatDate(closed, format),
        date: formatDate(date, format),
      })}
    </p>
  )
}
