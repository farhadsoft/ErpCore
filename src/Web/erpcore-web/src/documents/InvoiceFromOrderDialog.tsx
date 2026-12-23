import { useEffect, useState, type FormEvent } from 'react'
import { useIntl } from 'react-intl'
import { message } from '../i18n/locale'
import { ProblemError } from '../metadata/api'
import type { ActionKeys } from '../sales/actionKeys'
import { listWarehouses, type WarehouseName } from '../sales/api'
import { getOrder, invoiceOrder } from '../sales/orders'
import { DocumentDialog } from './DocumentDialog'
import { useCompanyToday } from '../today'
import { useFailureText } from './useFailureText'
import { ProblemText } from '../components/ProblemText'
import { inSentence, type Said } from '../i18n/useProblemTitle'
import { WarehouseSelect } from './WarehouseSelect'

type Props = {
  orderId: string
  /** Where the order's goods are reserved, offered first; empty when it names no warehouse. */
  orderWarehouseId: string
  keys: ActionKeys
  onInvoiced: (invoiceId: string) => void
  onClose: () => void
}

/** "Əsasında yarat → Satış qaiməsi": the warehouse (the order's, when it has one) and the invoice's date. */
export function InvoiceFromOrderDialog({ orderId, orderWarehouseId, keys, onInvoiced, onClose }: Props) {
  const intl = useIntl()
  const reason = useFailureText()
  const [warehouses, setWarehouses] = useState<WarehouseName[]>([])
  const [warehouseId, setWarehouseId] = useState(orderWarehouseId)
  const [issueDate, setIssueDate] = useState('')
  useCompanyToday((today) => setIssueDate((typed) => typed || today))
  const [error, setError] = useState<Said | null>(null)
  const [busy, setBusy] = useState(false)

  useEffect(() => {
    const abort = new AbortController()
    listWarehouses(abort.signal).then(
      (list) => !abort.signal.aborted && setWarehouses(list),
      (cause: unknown) => !abort.signal.aborted && setError(reason(cause)),
    )
    return () => abort.abort()
    // The failure text reads the locale; a language change must not ask again.
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [])

  async function create(event: FormEvent) {
    event.preventDefault()
    if (busy) return
    if (!warehouseId || !issueDate) {
      setError({ text: intl.formatMessage(message('order.invoice.incomplete')) })
      return
    }
    const body = { issueDate, warehouseId }
    setError(null)
    setBusy(true)
    try {
      const invoice = await keys.run(`invoice:${orderId}:${JSON.stringify(body)}`, (key) => invoiceOrder(orderId, body, key))
      onInvoiced(invoice.id)
    } catch (cause) {
      // An earlier attempt whose answer was lost made the invoice already: the order names it.
      if (cause instanceof ProblemError && cause.code === 'sales.order_already_invoiced') {
        const existing = await getOrder(orderId).then(
          (order) => order.invoiceId,
          () => null,
        )
        if (existing) {
          onInvoiced(existing)
          return
        }
      }
      setError(inSentence(reason(cause), (said) => intl.formatMessage(message('order.invoice.failed'), { reason: said })))
      setBusy(false)
    }
  }

  return (
    <DocumentDialog title={intl.formatMessage(message('order.invoice.title'))} onClose={onClose}>
      <form onSubmit={(event) => void create(event)}>
        <div className="dialog-fields">
          <label>
            {intl.formatMessage(message('form.field.warehouse'))}
            <WarehouseSelect
              ariaLabel={intl.formatMessage(message('form.field.warehouse'))}
              value={warehouseId}
              label={
                warehouses.find((warehouse) => warehouse.id === warehouseId)?.name ??
                intl.formatMessage(message('order.warehouse.unlisted'))
              }
              activeOnly
              inputProps={{ placeholder: intl.formatMessage(message('form.select.warehouse')) }}
              onChange={(id, name) => {
                if (id) setWarehouses((list) => (list.some((w) => w.id === id) ? list : [...list, { id, name }]))
                setWarehouseId(id)
              }}
            />
          </label>
          <label>
            {intl.formatMessage(message('form.field.issueDate'))}
            <input type="date" value={issueDate} onChange={(event) => setIssueDate(event.target.value)} />
          </label>
        </div>
        {error && (
          <p role="alert" className="error">
            <ProblemText said={error} />
          </p>
        )}
        <div className="modal-actions">
          <button type="submit" className="journal-button" disabled={busy}>
            {intl.formatMessage(message('order.invoice.create'))}
            <kbd aria-hidden="true">Enter</kbd>
          </button>
          <button type="button" className="journal-button" onClick={onClose}>
            {intl.formatMessage(message('journal.confirm.cancel'))}
            <kbd aria-hidden="true">Esc</kbd>
          </button>
        </div>
      </form>
    </DocumentDialog>
  )
}
