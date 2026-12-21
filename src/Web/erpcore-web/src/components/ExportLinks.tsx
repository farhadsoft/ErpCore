import { useRef, useState, type MouseEvent } from 'react'
import { useIntl } from 'react-intl'
import { ForbiddenError, apiFetch } from '../auth/apiFetch'
import { saveBlob, serverFileName } from '../download'
import { message, type MessageKey } from '../i18n/locale'
import { ConfirmDialog } from './ConfirmDialog'

const FORMATS = ['csv', 'xlsx'] as const

/**
 * The CSV and XLSX links of a screen. A click fetches the file instead of navigating to it: a refusal is JSON, which the
 * browser would put in place of the app. The `href` stays, so a modified click still opens it in a new tab or window.
 */
export function ExportLinks({ href }: { href: (format: (typeof FORMATS)[number]) => string }) {
  const intl = useIntl()
  const [failure, setFailure] = useState<MessageKey | null>(null)
  const pending = useRef(new Set<string>())

  async function download(url: string, format: string) {
    if (pending.current.has(url)) return
    pending.current.add(url)
    try {
      const response = await apiFetch(url)
      if (!response.ok) {
        // 413 `reporting.export_too_large`: the one refusal the user can act on.
        setFailure(response.status === 413 ? 'export.tooLarge' : 'export.failed')
        return
      }
      saveBlob(await response.blob(), serverFileName(response.headers.get('Content-Disposition')) ?? `export.${format}`)
    } catch (cause) {
      setFailure(cause instanceof ForbiddenError ? 'export.forbidden' : 'export.failed')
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
          title={intl.formatMessage(message('dialog.error'))}
          message={intl.formatMessage(message(failure))}
          cancelLabel={intl.formatMessage(message('dialog.ok'))}
          onCancel={() => setFailure(null)}
        />
      )}
    </>
  )
}
