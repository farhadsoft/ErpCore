import { useIntl } from 'react-intl'
import { useAuth } from '../auth/AuthProvider'
import { can } from '../auth/session'
import { message } from '../i18n/locale'
import { listExportLink, type ListExport } from '../reporting/api'
import { ExportLinks } from './ExportLinks'

/** The CSV and XLSX buttons of a list, as the Reports page has them; nothing for a member who may not export. */
export function ListExportLinks({
  list,
  filters,
}: {
  list: ListExport
  filters?: Record<string, string | null | undefined>
}) {
  const intl = useIntl()
  const { user } = useAuth()

  if (!can(user, list.read) || !can(user, 'reporting.export')) return null

  return (
    <span className="exports" role="group" aria-label={intl.formatMessage(message('export.group'))}>
      <ExportLinks href={(format) => listExportLink(list, format, filters)} />
    </span>
  )
}
