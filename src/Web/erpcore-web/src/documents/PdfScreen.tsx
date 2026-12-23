import { useEffect, useState, type ReactNode } from 'react'
import { Dialog, Heading, Modal, ModalOverlay } from 'react-aria-components'
import { useIntl } from 'react-intl'
import { useBackCloses } from '../components/useBackCloses'
import { useWindowState } from '../components/windowContext'
import { saveBlob } from '../download'
import { message, type MessageKey } from '../i18n/locale'
import type { InvoicePdf } from '../sales/api'
import { useZoom } from './useZoom'

type Props = {
  title: string
  /** Read once when the screen opens, and again only on "reload". */
  load: (signal: AbortSignal) => Promise<InvoicePdf>
  failureText: (cause: unknown) => ReactNode
  /** False for a draft's preview: it is looked at, not sent or printed. */
  sendable: boolean
  onClose: () => void
}

/** Whether this browser hands a PDF file to another app. It does not on a plain http address. */
function canShareFiles(): boolean {
  if (typeof navigator.share !== 'function' || typeof navigator.canShare !== 'function') return false
  return navigator.canShare({ files: [new File(['%PDF'], 'a.pdf', { type: 'application/pdf' })] })
}

/**
 * A document's PDF over the whole app, for a phone (GH #895): the pages, and share, print and download under them. The file is
 * fetched when the screen opens and held, so sharing it is one tap with nothing to wait for, which the browser insists on. pdf.js
 * is loaded only here; if it cannot draw, the file can still be shared and downloaded.
 */
export function PdfScreen(props: Props) {
  const intl = useIntl()
  const text = (key: MessageKey) => intl.formatMessage(message(key))
  const { shown: onScreen } = useWindowState()
  const close = useBackCloses(props.onClose)
  const [load] = useState(() => props.load)
  const [attempt, setAttempt] = useState(0)
  const [file, setFile] = useState<InvoicePdf | null>(null)
  const [failure, setFailure] = useState<{ cause: unknown } | null>(null)
  const [drawing, setDrawing] = useState<'waiting' | 'done' | 'failed'>('waiting')
  const [shareFailed, setShareFailed] = useState(false)
  const [sharing] = useState(canShareFiles)
  // State, not refs: the modal puts these on the page after the first render of this component.
  const [box, setBox] = useState<HTMLDivElement | null>(null)
  const [pages, setPages] = useState<HTMLDivElement | null>(null)

  useEffect(() => {
    const stop = new AbortController()
    load(stop.signal).then(
      (loaded) => !stop.signal.aborted && setFile(loaded),
      (cause) => !stop.signal.aborted && setFailure({ cause }),
    )
    return () => stop.abort()
  }, [load, attempt])

  useEffect(() => {
    if (!file || !pages) return
    const stop = new AbortController()
    import('./pdfEngine')
      .then(({ drawPdf }) => drawPdf(file.blob, pages, stop.signal))
      .then(
        () => !stop.signal.aborted && setDrawing('done'),
        () => !stop.signal.aborted && setDrawing('failed'),
      )
    return () => {
      stop.abort()
      pages.replaceChildren()
    }
  }, [file, pages])

  useZoom(box)

  async function share() {
    if (!file) return
    setShareFailed(false)
    try {
      await navigator.share({ files: [new File([file.blob], file.fileName, { type: 'application/pdf' })] })
    } catch (cause) {
      // Closing the phone's share sheet is an answer, not a failure.
      if (!(cause instanceof DOMException && cause.name === 'AbortError')) setShareFailed(true)
    }
  }

  // In a window that is not on screen the screen waits, as every dialog does (GH #477).
  if (!onScreen) return null

  const waiting = !failure && (!file || drawing === 'waiting')
  const line = failure ? props.failureText(failure.cause) : drawing === 'failed' ? text('pdf.drawFailed') : null

  return (
    <ModalOverlay className="pdf-overlay" isOpen onOpenChange={(open) => !open && close()}>
      <Modal className="pdf-screen">
        <Dialog className="pdf-dialog">
          <header>
            <Heading slot="title">{props.title}</Heading>
            <button type="button" className="journal-button" onClick={close}>
              {text('form.close')}
            </button>
          </header>
          <div className="pdf-body" ref={setBox}>
            {waiting && (
              <p className="pdf-wait" role="status">
                {text('sales.pdf.downloading')}
              </p>
            )}
            {(line || shareFailed) && (
              <div className="pdf-notice">
                <p role="alert">{line ?? text('pdf.shareFailed')}</p>
                {failure && (
                  <button
                    type="button"
                    className="journal-button"
                    onClick={() => {
                      setFailure(null)
                      setAttempt((current) => current + 1)
                    }}
                  >
                    {text('record.reload')}
                  </button>
                )}
              </div>
            )}
            <div className="pdf-pages" ref={setPages} role="img" aria-label={props.title} />
          </div>
          <footer>
            {props.sendable && sharing && (
              <button type="button" className="journal-button primary" disabled={!file} onClick={() => void share()}>
                {text('pdf.share')}
              </button>
            )}
            {props.sendable && (
              <button type="button" className="journal-button" disabled={drawing !== 'done' || !file} onClick={() => window.print()}>
                {text('journal.action.print')}
              </button>
            )}
            <button type="button" className="journal-button" disabled={!file} onClick={() => file && saveBlob(file.blob, file.fileName)}>
              {text('pdf.download')}
            </button>
          </footer>
        </Dialog>
      </Modal>
    </ModalOverlay>
  )
}
