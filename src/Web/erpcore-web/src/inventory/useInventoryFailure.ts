import { useIntl } from 'react-intl'
import { ForbiddenError } from '../auth/apiFetch'
import { useDisplayFormat } from '../i18n/displayFormat'
import { formatQuantity } from '../i18n/format'
import { message } from '../i18n/locale'
import { plainReason } from '../i18n/plainReason'
import { useProblemDetail, type Said } from '../i18n/useProblemTitle'
import { ProblemError } from '../metadata/api'

/** What a failed inventory request says: the app's sentence for a broken bound or a known code, else the server's title, field messages and code. */
export function useInventoryFailure(): (cause: unknown, unit?: string | null) => Said {
  const intl = useIntl()
  const detail = useProblemDetail()
  const format = useDisplayFormat()
  return (cause, unit) => {
    if (cause instanceof ForbiddenError) return { text: intl.formatMessage(message('inventory.forbidden')) }
    if (cause instanceof ProblemError) {
      if (cause.limit) {
        // The bound is the server's; the line is the first field it names.
        const max = formatQuantity(cause.limit.max, format)
        const line = Object.keys(cause.errors)
          .map((pointer) => /^\/lines\/(\d+)\//.exec(pointer))
          .find(Boolean)
        if (cause.limit.rule === 'source_key_length') return { text: intl.formatMessage(message('inventory.limit.sourceKey'), { max }) }
        if (cause.limit.rule === 'line_count') return { text: intl.formatMessage(message('inventory.limit.lines'), { max }) }
        if (cause.limit.rule === 'amount_range')
          return {
            text: line
              ? intl.formatMessage(message('inventory.limit.amount'), { line: Number(line[1]) + 1, max })
              : intl.formatMessage(message('inventory.limit.balance')),
          }
      }
      return detail(cause, unit)
    }
    return { text: plainReason(intl, cause) }
  }
}
