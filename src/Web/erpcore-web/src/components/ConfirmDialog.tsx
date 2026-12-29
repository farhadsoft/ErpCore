import { useId, type ReactNode, type Ref } from 'react'
import { Button, Dialog, Heading, Modal, ModalOverlay } from 'react-aria-components'
import { DialogMark } from './icons'
import { useWindowState } from './windowContext'

/** One labelled fact about the record the question is about; a row without a value is not shown. */
export type ConfirmDetail = readonly [label: string, value: ReactNode]

const withValue = (rows: ConfirmDetail[] | undefined) =>
  rows?.filter(([, value]) => value !== null && value !== undefined && value !== '') ?? []

function Facts({ id, className, rows }: { id: string; className: string; rows: ConfirmDetail[] }) {
  return (
    <dl id={id} className={className}>
      {rows.map(([label, value]) => (
        <div key={label}>
          <dt>{label}</dt>
          <dd>{value}</dd>
        </div>
      ))}
    </dl>
  )
}

/**
 * The one modal question or warning: the question, the record it is about, what follows, and the answers. It
 * holds the focus until it is answered, Escape cancels, and the focus returns to where it was. The safe answer takes the focus, so
 * Enter never confirms by accident; only a question whose yes can be undone passes `enterConfirms`. Without `confirmLabel` it is a
 * warning with its single button.
 */
export function ConfirmDialog({
  className,
  title,
  details,
  list,
  totals,
  message,
  confirmLabel,
  otherLabel,
  cancelLabel,
  enterConfirms = false,
  evenAnswers = false,
  confirmDisabled = false,
  otherDisabled = false,
  cancelRef,
  onConfirm,
  onOther,
  onCancel,
}: {
  /** For a question that needs its own width. */
  className?: string
  title: string
  details?: ConfirmDetail[]
  /** What the record holds, between its facts and its totals. It is not read as part of the question's description. */
  list?: ReactNode
  totals?: ConfirmDetail[]
  message?: ReactNode
  confirmLabel?: string
  /** A second way on, where the question has one. */
  otherLabel?: string
  cancelLabel: string
  /** Never for posting or anything else that cannot be undone. */
  enterConfirms?: boolean
  /** The two ways on are equal choices: neither is drawn as the usual one. */
  evenAnswers?: boolean
  /** Yes waits, for example for what is being confirmed to arrive. */
  confirmDisabled?: boolean
  /** The second way on waits the same way. */
  otherDisabled?: boolean
  cancelRef?: Ref<HTMLButtonElement>
  onConfirm?: () => void
  onOther?: () => void
  onCancel: () => void
}) {
  const { shown: onScreen } = useWindowState()
  const facts = useId()
  const sums = useId()
  const text = useId()
  const shown = withValue(details)
  const added = withValue(totals)
  const described = [shown.length > 0 && facts, added.length > 0 && sums, Boolean(message) && text].filter(Boolean).join(' ')

  // In a window that is not on screen the dialog waits (GH #477).
  if (!onScreen) return null

  return (
    <ModalOverlay className="modal-overlay" isOpen onOpenChange={(open) => !open && onCancel()}>
      <Modal className={className ? `modal confirm ${className}` : 'modal confirm'}>
        <Dialog role="alertdialog" className="modal-dialog confirm-dialog" aria-describedby={described || undefined}>
          <div className="confirm-body">
            <DialogMark warning={!confirmLabel} />
            <div className="confirm-text">
              <Heading slot="title">{title}</Heading>
              {shown.length > 0 && <Facts id={facts} className="confirm-details" rows={shown} />}
              {list}
              {added.length > 0 && <Facts id={sums} className="confirm-details confirm-totals" rows={added} />}
              {message && <p id={text}>{message}</p>}
            </div>
          </div>
          <div className="modal-actions">
            {confirmLabel && (
              <Button className={evenAnswers ? 'journal-button' : 'journal-button primary'} autoFocus={enterConfirms} isDisabled={confirmDisabled} onPress={onConfirm}>
                {confirmLabel}
                {enterConfirms && <kbd aria-hidden="true">Enter</kbd>}
              </Button>
            )}
            {otherLabel && (
              <Button className="journal-button" isDisabled={otherDisabled} onPress={onOther}>
                {otherLabel}
              </Button>
            )}
            <Button ref={cancelRef} className="journal-button" autoFocus={!confirmLabel || !enterConfirms} onPress={onCancel}>
              {cancelLabel}
              <kbd aria-hidden="true">Esc</kbd>
            </Button>
          </div>
        </Dialog>
      </Modal>
    </ModalOverlay>
  )
}
