import { useState, type ReactNode } from 'react'
import { useIntl } from 'react-intl'
import { useShellKey } from '../components/shellKeys'
import { PagePrintHead } from '../documents/PagePrintHead'
import { useDisplayFormat } from '../i18n/displayFormat'
import { formatDateTime } from '../i18n/format'
import { message } from '../i18n/locale'

/** When each answer was first shown: a report says what moment its figures are from. */
const shownAt = new WeakMap<object, Date>()

function stampOf(answer: object): Date {
  const known = shownAt.get(answer)
  if (known) return known
  const now = new Date()
  shownAt.set(answer, now)
  return now
}

/**
 * The one shape of every report (UI redesign v1, Report.dc.html): the title, the parameters with "Yarat" (Ctrl+Enter), "Çap" and
 * the downloads where a report has them, then the paper: a summary line and the report itself.
 */
export function ReportFrame({
  title,
  currency,
  tabs,
  parameters,
  onGenerate,
  exports,
  printable = true,
  busy,
  summary,
  answer,
  rows,
  children,
}: {
  title: string
  /** Shown beside the title, once the server has said which. */
  currency?: string | null
  tabs?: ReactNode
  parameters?: ReactNode
  onGenerate: () => void
  exports?: ReactNode
  /** False where the member may not read the report: there is nothing to print. */
  printable?: boolean
  busy?: boolean
  /** What the figures are of: the period, the grouping, the filters. */
  summary?: ReactNode[]
  /** The server's answer on screen; null while there is none. */
  answer?: object | null
  /** How many lines the answer holds. */
  rows?: number
  children: ReactNode
}) {
  const intl = useIntl()
  const format = useDisplayFormat()
  // The head reads the company once, after the first answer; reading the report again must not ask for it again.
  const [answered, setAnswered] = useState(false)
  if (answer && !answered) setAnswered(true)

  useShellKey((event) => {
    if (event.key !== 'Enter' || !event.ctrlKey || event.metaKey || event.altKey || event.shiftKey) return false
    if (!event.repeat) onGenerate()
    return true
  })

  let facts: ReactNode[] = []
  if (answer) {
    const at = stampOf(answer).toISOString()
    facts = [
      ...(summary ?? []).filter(Boolean),
      intl.formatMessage(message('reports.generatedAt'), { at: formatDateTime(at, format) }),
      rows === undefined ? null : intl.formatMessage(message('reports.rows'), { count: rows }),
    ].filter(Boolean)
  }

  return (
    <section className="records journal report-page" aria-busy={busy}>
      <PagePrintHead enabled={answered} />
      <div className="journal-heading">
        <h2>{title}</h2>
        <span className="muted">{intl.formatMessage(message('reports.kind'))}</span>
        {currency && <span className="muted">{intl.formatMessage(message('trialBalance.currency'), { currency })}</span>}
      </div>
      {tabs}
      <form
        className="report-parameters"
        onSubmit={(event) => {
          event.preventDefault()
          onGenerate()
        }}
      >
        {parameters}
        <span className="report-actions">
          <button type="button" className="journal-button primary" aria-keyshortcuts="Control+Enter" onClick={onGenerate}>
            {intl.formatMessage(message('reports.generate'))}
            <kbd aria-hidden="true">Ctrl+Enter</kbd>
          </button>
          {printable && (
            <button type="button" className="journal-button" onClick={() => window.print()}>
              {intl.formatMessage(message('reports.print'))}
            </button>
          )}
          {exports}
        </span>
      </form>
      <div className="report-paper">
        {facts.length > 0 && (
          <ul className="report-summary">
            {facts.map((fact, index) => (
              <li key={index}>{fact}</li>
            ))}
          </ul>
        )}
        {children}
      </div>
    </section>
  )
}
