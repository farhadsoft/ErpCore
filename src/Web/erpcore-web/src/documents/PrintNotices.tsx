import { createPortal } from 'react-dom'
import { useIntl } from 'react-intl'
import { Banner } from '../components/states'
import { message, type MessageKey } from '../i18n/locale'
import type { PrintJob } from './usePrintSheet'

/** The three things there are to say while there is no paper. */
export type PrintTexts = { waiting: MessageKey; notReady: MessageKey; failed: MessageKey }

const NAMES: PrintTexts = { waiting: 'print.waiting', notReady: 'print.notReady', failed: 'print.namesFailed' }

/**
 * What a person who asked for paper is told while there is none. The browser's own menu cannot be stopped: it gets a page that
 * says why, never a sheet with dashes.
 */
export function PrintNotices({ job, texts = NAMES }: { job: PrintJob; texts?: PrintTexts }) {
  const intl = useIntl()
  const text = (key: MessageKey) => intl.formatMessage(message(key))
  return (
    <>
      {job.waiting && <p role="status">{text(texts.waiting)}</p>}
      {job.refused && <Banner role="alert">{text(texts.failed)}</Banner>}
      {job.printedAt &&
        job.state !== 'ready' &&
        createPortal(
          <div className="print-sheet">
            <p>{text(job.state === 'failed' ? texts.failed : texts.notReady)}</p>
          </div>,
          window.document.body,
        )}
    </>
  )
}
