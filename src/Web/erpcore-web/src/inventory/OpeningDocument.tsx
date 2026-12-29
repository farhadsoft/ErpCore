import { useRef, useState, type ReactNode } from 'react'
import { useIntl } from 'react-intl'
import { ForbiddenError } from '../auth/apiFetch'
import { ProblemText } from '../components/ProblemText'
import { Banner } from '../components/states'
import { ConfirmDialog } from '../components/ConfirmDialog'
import { FormButton } from '../documents/DocumentChrome'
import { useEmployeeChoice } from '../employees/useEmployeeChoice'
import { DocumentDialog } from '../documents/DocumentDialog'
import { StockMovementsTable } from '../documents/MovementsDialog'
import { useDisplayFormat } from '../i18n/displayFormat'
import { formatDateTime } from '../i18n/format'
import { message, type MessageKey } from '../i18n/locale'
import { inSentence, type Said } from '../i18n/useProblemTitle'
import { useMemberNames } from '../journal/useMemberNames'
import { ProblemError, type MovedBy } from '../metadata/api'
import type { useRecordSummaries } from '../metadata/useRecordNames'
import { ActionKeys } from '../sales/actionKeys'
import { cancelOpeningStock, getStockDocument, type StockDocument } from './api'
import { movedByText } from './movedByText'
import type { OpenItem } from './StockPostingForm'
import { useInventoryFailure } from './useInventoryFailure'
import { withTrace } from './withTrace'

type Products = ReturnType<typeof useRecordSummaries>

/**
 * Taking a posted opening stock document back (ERPCO-509): the question, the retry key and the server's refusal. A refusal
 * for products that have moved since names each line; an answer that never came leaves the button to press again.
 */
export function useOpeningCancel(document: StockDocument, onChange: (document: StockDocument) => void) {
  const intl = useIntl()
  const reason = useInventoryFailure()
  const [keys] = useState(() => new ActionKeys())
  const sending = useRef(false)
  const [asking, setAsking] = useState(false)
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState<Said | null>(null)
  // The places, in the document's lines, of the products that have moved since.
  const [moved, setMoved] = useState<number[]>([])
  const [movedBy, setMovedBy] = useState<MovedBy>({})
  // Who takes it back is named in the question, as on a posting (ERPCO-548).
  const employee = useEmployeeChoice(asking)

  async function cancel() {
    if (sending.current) return
    sending.current = true
    setAsking(false)
    setError(null)
    setMoved([])
    setBusy(true)
    const { employeeId } = employee
    try {
      onChange(await keys.run(`cancel:${employeeId ?? ''}`, (key) => cancelOpeningStock(document.id, key, employeeId)))
    } catch (cause) {
      const code = cause instanceof ProblemError ? cause.code : undefined
      if (employee.refused(cause)) {
        // The list asks for another name; the button then asks the question again (ERPCO-548).
      } else if (code === 'inventory.opening_cancel_moved' && cause instanceof ProblemError) {
        setMovedBy(cause.movedBy ?? {})
        setMoved(
          Object.keys(cause.errors).flatMap((pointer) => {
            const found = /^\/lines\/(\d+)\//.exec(pointer)
            return found ? [Number(found[1])] : []
          }),
        )
      } else if (code === 'inventory.cancel_already_cancelled') {
        // Somebody else took it back: show what it is now.
        await getStockDocument(document.id, new AbortController().signal).then(onChange, (failed: unknown) => setError(reason(failed)))
      } else {
        const answered =
          cause instanceof ForbiddenError ||
          (cause instanceof ProblemError && cause.status < 500 && cause.code !== 'idempotency.in_progress')
        const said = inSentence(reason(cause), (words) =>
          intl.formatMessage(message(answered ? 'openingStock.cancel.failed' : 'openingStock.cancel.unknown'), {
            reason: words,
          }),
        )
        setError(withTrace(said, cause))
      }
    }
    sending.current = false
    setBusy(false)
  }

  return { asking, setAsking, busy, error, moved, movedBy, cancel, employee }
}

export type OpeningCancel = ReturnType<typeof useOpeningCancel>

/** The buttons an opening stock document has beside "Close". */
export function OpeningToolbar({
  document,
  cancelling,
  onCreate,
  onMovements,
}: {
  document: StockDocument
  cancelling: OpeningCancel
  onCreate?: () => void
  onMovements: () => void
}) {
  const intl = useIntl()
  const text = (key: MessageKey) => intl.formatMessage(message(key))
  return (
    <>
      {onCreate && (
        <button type="button" className="journal-button primary" onClick={onCreate}>
          + {text('journal.action.create')}
        </button>
      )}
      <FormButton
        text={text('openingStock.cancel')}
        offReason={document.cancelledAt ? text('openingStock.cancel.already') : null}
        busy={cancelling.busy}
        onClick={() => cancelling.setAsking(true)}
      />
      <FormButton text={text('form.action.more')} onClick={onMovements} />
    </>
  )
}

/** The line under the bar: the document is final, or who cancelled it and when. */
export function CancelledNotice({ document }: { document: StockDocument }) {
  const intl = useIntl()
  const format = useDisplayFormat()
  const members = useMemberNames(!!document.cancelledBy)
  const email = document.cancelledBy ? members.get(document.cancelledBy) : undefined
  return (
    <Banner role="status">
      {intl.formatMessage(message('openingStock.cancelled'), {
        when: document.cancelledAt ? formatDateTime(document.cancelledAt, format) : '',
        who: email ? ` (${email})` : '',
      })}
    </Banner>
  )
}

/** What the server said about a cancel: the lines that stand in the way, or why it failed. */
export function CancelRefusal({
  document,
  cancelling,
  products,
  warehouse,
  openItem,
}: {
  document: StockDocument
  cancelling: OpeningCancel
  products: Products
  warehouse: string
  openItem?: OpenItem
}) {
  const intl = useIntl()
  const text = (key: MessageKey) => intl.formatMessage(message(key))
  const { error, moved, movedBy } = cancelling

  if (moved.length > 0) {
    return (
      <Banner role="alert">
        <div className="refusal-list">
          <p>{text('openingStock.cancel.moved')}</p>
          <ul>
            {moved.map((index) => {
              const line = document.lines[index]
              return line ? (
                <li key={index}>
                  {intl.formatMessage(message('openingStock.moved.line'), {
                    line: line.lineNo,
                    // The name alone, as a refused posting words it.
                    product: products[line.productId]?.name || text('sales.missing'),
                    warehouse,
                  })}
                  <div>{movedByText(intl, movedBy[line.productId])}</div>
                </li>
              ) : null
            })}
          </ul>
          <p>
            {text('openingStock.cancel.movedNext')}{' '}
            {openItem && (
              <button type="button" onClick={() => openItem('warehouse', 'warehouse.movements')}>
                {text('openingStock.moved.link')}
              </button>
            )}
          </p>
        </div>
      </Banner>
    )
  }

  return error ? (
    <p role="alert" className="error">
      <ProblemText said={error} />
    </p>
  ) : null
}

export function CancelQuestion({
  document,
  cancelling,
  title,
  date,
  warehouse,
  amount,
}: {
  document: StockDocument
  cancelling: OpeningCancel
  title: string
  date: string
  warehouse: string
  amount: ReactNode
}) {
  const intl = useIntl()
  const text = (key: MessageKey) => intl.formatMessage(message(key))
  return (
    <ConfirmDialog
      title={text('openingStock.cancel.title')}
      details={[
        [text('confirm.detail.document'), title],
        [text('journal.column.date'), date],
        [text('form.field.warehouse'), warehouse],
        [text('employee.label'), cancelling.employee.name],
        [text('journal.column.lines'), document.lines.length],
        [text('confirm.detail.amount'), amount],
      ]}
      message={text('openingStock.cancel.message')}
      confirmLabel={text('openingStock.cancel')}
      cancelLabel={text('form.close')}
      onConfirm={() => void cancelling.cancel()}
      onCancel={() => cancelling.setAsking(false)}
    />
  )
}

/** "Hərəkətlər" of an opening document: what it put into stock and, once cancelled, what took it back. */
export function OpeningMovements({
  document,
  products,
  warehouse,
  onClose,
}: {
  document: StockDocument
  products: Products
  warehouse: string
  onClose: () => void
}) {
  const intl = useIntl()
  const text = (key: MessageKey) => intl.formatMessage(message(key))
  const rows = [
    ...document.lines.map((line) => ({ kind: 'opening' as const, line })),
    ...(document.reversalLines ?? []).map((line) => ({ kind: 'opening_cancel' as const, line })),
  ].map(({ kind, line }) => ({
    id: `${kind}:${line.lineNo}`,
    kind,
    productId: line.productId,
    warehouseName: warehouse,
    quantity: line.quantity,
    totalCost: line.totalCost ?? undefined,
  }))

  return (
    <DocumentDialog title={text('form.action.more')} onClose={onClose}>
      <section>
        <h4>{text('movements.stock')}</h4>
        <StockMovementsTable rows={rows} products={products} />
      </section>
      <div className="modal-actions">
        <button type="button" className="journal-button" onClick={onClose}>
          {text('movements.close')}
          <kbd aria-hidden="true">Esc</kbd>
        </button>
      </div>
    </DocumentDialog>
  )
}
