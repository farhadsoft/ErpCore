import { useId, type ReactNode } from 'react'
import { Button, Dialog, Heading, Modal, ModalOverlay } from 'react-aria-components'
import { DialogMark } from './icons'
import { useWindowState } from './windowContext'

/** One labelled fact about the record the question is about; a row without a value is not shown. */
export type ConfirmDetail = readonly [label: string, value: ReactNode]

/**
 * The one modal question or warning: the question, the record it is about, what follows, and the answers. It
 * holds the focus until it is answered, Escape cancels, and the focus returns to where it was. The safe answer takes the focus, so
 * Enter never confirms by accident; only a question whose yes can be undone passes `enterConfirms`. Without `confirmLabel` it is a
 * warning with its single button.
 */
export function ConfirmDialog({
  title,
  details,
  message,
  confirmLabel,
  otherLabel,
  cancelLabel,
  enterConfirms = false,
  onConfirm,
  onOther,
  onCancel,
}: {
  title: string
  details?: ConfirmDetail[]
  message?: ReactNode
  confirmLabel?: string
  /** A second way on, where the question has one. */
  otherLabel?: string
  cancelLabel: string
  /** Never for posting or anything else that cannot be undone. */
  enterConfirms?: boolean
  onConfirm?: () => void
  onOther?: () => void
  onCancel: () => void
}) {
  const { shown: onScreen } = useWindowState()
  const facts = useId()
  const text = useId()
  const shown = details?.filter(([, value]) => value !== null && value !== undefined && value !== '') ?? []
  const described = [shown.length > 0 && facts, Boolean(message) && text].filter(Boolean).join(' ')

  // In a window that is not on screen the dialog waits (GH #477).
  if (!onScreen) return null

  return (
    <ModalOverlay className="modal-overlay" isOpen onOpenChange={(open) => !open && onCancel()}>
      <Modal className="modal confirm">
        <Dialog role="alertdialog" className="modal-dialog confirm-dialog" aria-describedby={described || undefined}>
          <div className="confirm-body">
            <DialogMark warning={!confirmLabel} />
            <div className="confirm-text">
              <Heading slot="title">{title}</Heading>
              {shown.length > 0 && (
                <dl id={facts} className="confirm-details">
                  {shown.map(([label, value]) => (
                    <div key={label}>
                      <dt>{label}</dt>
                      <dd>{value}</dd>
                    </div>
                  ))}
                </dl>
              )}
              {message && <p id={text}>{message}</p>}
            </div>
          </div>
          <div className="modal-actions">
            {confirmLabel && (
              <Button className="journal-button primary" autoFocus={enterConfirms} onPress={onConfirm}>
                {confirmLabel}
                {enterConfirms && <kbd aria-hidden="true">Enter</kbd>}
              </Button>
            )}
            {otherLabel && (
              <Button className="journal-button" onPress={onOther}>
                {otherLabel}
              </Button>
            )}
            <Button className="journal-button" autoFocus={!confirmLabel || !enterConfirms} onPress={onCancel}>
              {cancelLabel}
              <kbd aria-hidden="true">Esc</kbd>
            </Button>
          </div>
        </Dialog>
      </Modal>
    </ModalOverlay>
  )
}
