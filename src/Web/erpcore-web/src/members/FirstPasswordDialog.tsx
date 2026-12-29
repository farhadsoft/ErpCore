import { useState, type ReactNode } from 'react'
import { Button, Dialog, Heading, Modal, ModalOverlay } from 'react-aria-components'
import { useIntl } from 'react-intl'
import { Close } from '../components/icons'
import { useWindowState } from '../components/windowContext'
import { usePrintSheet } from '../documents/usePrintSheet'
import { useDisplayFormat } from '../i18n/displayFormat'
import { formatDate } from '../i18n/format'
import { message, type MessageKey } from '../i18n/locale'
import { useUnsavedChanges } from '../unsaved'
import { useCompanyHead } from '../settings/useCompanyHead'
import type { GivenPassword } from './api'
import { SignInSlip } from './SignInSlip'

/**
 * A first password, shown this once. Neither Esc nor a click beside closes the window, only its two buttons: nothing can show
 * the password again. It is kept in memory alone, never in the address, the storage, a log or a message on the page.
 */
export function FirstPasswordDialog({
  given,
  again,
  onClose,
}: {
  given: GivenPassword
  /** A new password for a worker who had one, not a new worker. */
  again: boolean
  onClose: () => void
}) {
  const intl = useIntl()
  const format = useDisplayFormat()
  const { shown } = useWindowState()
  const company = useCompanyHead()
  const job = usePrintSheet({ state: company ? 'ready' : 'loading' })
  const [copied, setCopied] = useState<boolean | null>(null)
  // Counts as unsaved work: an app update or an ended session must not take the only sight of the password unasked.
  useUnsavedChanges(true)
  const text = (id: MessageKey, values?: Record<string, string>) => intl.formatMessage(message(id), values)

  async function copy() {
    try {
      await navigator.clipboard.writeText(given.firstPassword)
      setCopied(true)
    } catch {
      setCopied(false)
    }
  }

  const fact = (label: MessageKey, value: ReactNode) => (
    <div>
      <dt>{text(label)}</dt>
      <dd>{value}</dd>
    </div>
  )

  // In a window that is not on screen the dialog waits (GH #477).
  if (!shown) return null

  return (
    <>
      <ModalOverlay className="modal-overlay" isOpen isKeyboardDismissDisabled>
        <Modal className="modal modal-frame">
          <Dialog className="modal-dialog dialog-frame">
            <div className="dialog-title">
              <Heading slot="title">{text(again ? 'members.password.title.again' : 'members.password.title.new')}</Heading>
              <Button className="dialog-close" aria-label={text('dialog.close')} onPress={onClose}>
                <Close />
              </Button>
            </div>
            <div className="dialog-body">
              <p className="worker-once">{text('members.password.once')}</p>
              <dl className="worker-facts">
                {fact('members.password.worker', given.personName)}
                {fact('members.worker.userName', given.signInName)}
                {fact(
                  'members.password.first',
                  <>
                    <span className="worker-password">{given.firstPassword}</span>
                    <button type="button" className="journal-button" onClick={() => void copy()}>
                      {text('members.password.copy')}
                    </button>
                    <span role="status">
                      {copied !== null && text(copied ? 'members.password.copied' : 'members.password.copyFailed')}
                    </span>
                  </>,
                )}
                {fact('members.password.address', window.location.origin)}
                {fact('members.password.valid', text('members.password.until', { date: formatDate(given.validUntil, format) }))}
              </dl>
              <div className="modal-actions">
                <button type="button" className="journal-button primary" onClick={job.print}>
                  {text('members.password.print')}
                </button>
                <button type="button" className="journal-button" onClick={onClose}>
                  {text('members.password.close')}
                </button>
              </div>
            </div>
          </Dialog>
        </Modal>
      </ModalOverlay>
      {job.printedAt && company && <SignInSlip given={given} company={company.name} />}
    </>
  )
}
