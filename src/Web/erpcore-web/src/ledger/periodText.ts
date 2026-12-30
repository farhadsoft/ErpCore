import { formatDate, type DisplayFormat } from '../i18n/format'
import type { MessageKey } from '../i18n/locale'
import type { PeriodRange } from '../journal/period'

/** The period as the summary line says it. The line is also on the printed paper, so the whole journal is said too. */
export function periodText(
  { from, to }: PeriodRange,
  format: DisplayFormat,
  label: (key: MessageKey, values: Record<string, string>) => string,
): string {
  const values = { from: formatDate(from ?? '', format), to: formatDate(to ?? '', format) }
  if (from && to) return label('reports.period', values)
  if (from) return label('reports.periodFrom', values)
  if (to) return label('reports.periodTo', values)
  return label('journal.period', { value: label('journal.period.all', {}) })
}
