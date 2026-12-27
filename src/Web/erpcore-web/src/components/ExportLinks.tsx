import { useRef, useState, type MouseEvent } from 'react'
import { useIntl } from 'react-intl'
import { ForbiddenError, apiFetch } from '../auth/apiFetch'
import { readProblemBody } from '../auth/problem'
import { saveBlob, serverFileName } from '../download'
import { message, type MessageKey } from '../i18n/locale'
import { heavyReadKey } from '../reporting/heavyRead'
import { ConfirmDialog } from './ConfirmDialog'

const FORMATS = ['csv', 'xlsx'] as const

type Failure = { key: MessageKey; values?: Record<string, number> }

/**
 * The refusals the user can act on: too many invoices for one download (with both numbers), 413 `reporting.export_too_large`,
 * and a 503 whose code says busy or too much data.
 */
async function refusalOf(response: Response): Promise<Failure> {
  const { code, body } = await readProblemBody(response)
  const { count, limit } = (body ?? {}) as { count?: unknown; limit?: unknown }
  if (code === 'sales.invoice_export_too_large' && typeof count === 'number' && typeof limit === 'number') {
    return { key: 'refusal.sales.invoice_export_too_large', values: { count, limit } }
  }

  return { key: response.status === 413 ? 'export.tooLarge' : (heavyReadKey(code) ?? 'export.failed') }
}

/**
 * The CSV and XLSX links of a screen. A click fetches the file instead of navigating to it: a refusal is JSON, which the
 * browser would put in place of the app. The `href` stays, so a modified click still opens it in a new tab or window.
 */
export function ExportLinks({ href }: { href: (format: (typeof FORMATS)[number]) => string }) {
  const intl = useIntl()
  const [failure, setFailure] = useState<Failure | null>(null)
  const pending = useRef(new Set<string>())

  async function download(url: string, format: string) {
    if (pending.current.has(url)) return
    pending.current.add(url)
    try {
      const response = await apiFetch(url)
      if (!response.ok) {
        setFailure(await refusalOf(response))
        return
      }
      saveBlob(await response.blob(), serverFileName(response.headers.get('Content-Disposition')) ?? `export.${format}`)
    } catch (cause) {
      setFailure({ key: cause instanceof ForbiddenError ? 'export.forbidden' : 'export.failed' })
    } finally {
      pending.current.delete(url)
    }
  }

  function onClick(event: MouseEvent<HTMLAnchorElement>, format: string) {
    if (event.ctrlKey || event.metaKey || event.shiftKey || event.altKey) return
    event.preventDefault()
    void download(event.currentTarget.getAttribute('href')!, format)
  }

  return (
    <>
      {FORMATS.map((format) => (
        <a key={format} href={href(format)} onClick={(event) => onClick(event, format)}>
          {format.toUpperCase()}
        </a>
      ))}
      {failure && (
        <ConfirmDialog
          title={intl.formatMessage(message(failure.key === 'refusal.app.report_busy' ? 'dialog.wait' : 'dialog.error'))}
          message={intl.formatMessage(message(failure.key), failure.values)}
          cancelLabel={intl.formatMessage(message('dialog.ok'))}
          onCancel={() => setFailure(null)}
        />
      )}
    </>
  )
}
