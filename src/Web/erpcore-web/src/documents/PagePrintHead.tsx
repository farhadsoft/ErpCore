import { useEffect, useState } from 'react'
import { flushSync } from 'react-dom'
import { useIntl } from 'react-intl'
import { message } from '../i18n/locale'
import { useCompanyHead } from '../settings/useCompanyHead'
import { PrintedAt } from './PrintSheet'

/**
 * On paper only: whose figures a page holds, for which month, and when it was printed, so one filed sheet can be told from
 * another (ERPCO-1048). The page prints its own title and filters.
 */
export function PagePrintHead({ period, enabled = true }: { period?: string; enabled?: boolean }) {
  const intl = useIntl()
  const company = useCompanyHead(enabled)
  const [printedAt, setPrintedAt] = useState(() => new Date())

  useEffect(() => {
    // The browser's own Print comes here too, and the time must be on the page before it is laid out.
    const stamp = () => flushSync(() => setPrintedAt(new Date()))
    window.addEventListener('beforeprint', stamp)
    return () => window.removeEventListener('beforeprint', stamp)
  }, [])

  return (
    <div className="page-print-head">
      {company?.name && (
        <p>
          <strong>{company.name}</strong>
          {company.taxId && ` · ${intl.formatMessage(message('settings.company.taxId'))}: ${company.taxId}`}
        </p>
      )}
      {period && (
        <p>
          <strong>{period}</strong>
        </p>
      )}
      <PrintedAt at={printedAt} />
    </div>
  )
}
