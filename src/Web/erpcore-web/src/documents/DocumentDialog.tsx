import type { KeyboardEvent, ReactNode } from 'react'
import { Button, Dialog, Heading, Modal, ModalOverlay } from 'react-aria-components'
import { useIntl } from 'react-intl'
import { Close } from '../components/icons'
import { useWindowState } from '../components/windowContext'
import { message } from '../i18n/locale'

/**
 * A held Enter must not answer a dialog twice; a list or a tick box does not submit its form by itself, so Enter there presses the
 * form's main button (a disabled one stays unpressed).
 */
function onEnter(event: KeyboardEvent<HTMLElement>) {
  if (event.key !== 'Enter' || event.defaultPrevented) return
  if (event.repeat) {
    event.preventDefault()
    return
  }
  const target = event.target as HTMLInputElement
  if (!target.matches('select, input[type="checkbox"]')) return
  const main = target.form?.querySelector<HTMLButtonElement>('button[type="submit"]')
  if (!main) return
  event.preventDefault()
  main.click()
}

/**
 * The one frame of a small dialog (ERPCO-336): title bar with close, the content, and its `.modal-actions` as the footer. Focus
 * stays inside and returns, Esc closes, and a click beside it does not throw typed values away.
 */
export function DocumentDialog({
  title,
  onClose,
  className,
  children,
}: {
  title: string
  onClose: () => void
  className?: string
  children: ReactNode
}) {
  const intl = useIntl()
  const { shown: onScreen } = useWindowState()
  // In a window that is not on screen the dialog waits (GH #477).
  if (!onScreen) return null

  return (
    <ModalOverlay className="modal-overlay" isOpen onOpenChange={(open) => !open && onClose()}>
      <Modal className={className ? `modal modal-frame ${className}` : 'modal modal-frame'}>
        <Dialog className="modal-dialog dialog-frame">
          <div className="dialog-title">
            <Heading slot="title">{title}</Heading>
            <Button className="dialog-close" aria-label={intl.formatMessage(message('dialog.close'))} onPress={onClose}>
              <Close />
            </Button>
          </div>
          <div className="dialog-body" onKeyDown={onEnter}>
            {children}
          </div>
        </Dialog>
      </Modal>
    </ModalOverlay>
  )
}
