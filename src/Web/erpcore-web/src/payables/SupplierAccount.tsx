import { useEffect, useRef, useState } from 'react'
import { useIntl } from 'react-intl'
import { useAuth } from '../auth/AuthProvider'
import { can } from '../auth/session'
import { useDocumentName } from '../components/documentWindows'
import { LoadError, Skeleton } from '../components/states'
import { FormButton, useDocumentKeys } from '../documents/DocumentChrome'
import { MoneyText, useDisplayFormat } from '../i18n/displayFormat'
import { formatDate } from '../i18n/format'
import { message, type MessageKey } from '../i18n/locale'
import { useReason } from '../i18n/useProblemTitle'
import { useRead } from '../ledger/useRead'
import { getRecord } from '../metadata/api'
import { readPayable, type Payable } from './api'
import { supplierPayKeys } from './payKeys'
import { PaySupplierDialog } from './PaySupplierDialog'
import { debtName } from './text'

/** One supplier: what is owed, since when, and the debts in the order a payment closes them. */
export function SupplierAccount({ supplierId, onClose }: { supplierId: string; onClose: () => void }) {
  const intl = useIntl()
  const format = useDisplayFormat()
  const { user } = useAuth()
  const reason = useReason('journal.forbidden')
  const label = (key: MessageKey) => intl.formatMessage(message(key))
  const [version, setVersion] = useState(0)
  const [paying, setPaying] = useState(false)
  // Read again each time the window is shown: a payment or a receipt made elsewhere changes the debt.
  const read = useRead(`payable:${supplierId}:${version}`, (signal) => readPayable(supplierId, signal))
  const [shown, setShown] = useState<Payable | null>(null)
  if (read.data && read.data !== shown) setShown(read.data)
  const [phone, setPhone] = useState('')
  const parties = can(user, 'parties.read')
  const section = useRef<HTMLElement>(null)
  useDocumentName(supplierId, { party: shown?.supplierName ?? undefined, posted: true })
  useDocumentKeys(section, { close: onClose })

  useEffect(() => {
    if (!parties) return
    const abort = new AbortController()
    // The number is a convenience: without it the page is whole.
    getRecord('supplier', supplierId, abort.signal).then(
      (record) => {
        const value = record.data.phone
        if (!abort.signal.aborted && typeof value === 'string') setPhone(value)
      },
      () => undefined,
    )
    return () => abort.abort()
  }, [supplierId, parties])

  const money = (amount: string) => <MoneyText amount={amount} currency={shown!.currency} />

  return (
    <section className="records journal supplier-account" aria-busy={read.loading} ref={section}>
      {shown && (
        <div className="journal-heading">
          <h2>{shown.supplierName}</h2>
        </div>
      )}
      <div className="journal-toolbar list-toolbar" role="toolbar" aria-label={label('journal.toolbar')}>
        <span className="journal-toolbar-end">
          <FormButton text={label('form.close')} shortcut="close" onClick={onClose} />
        </span>
      </div>
      {read.failure !== null && (
        <LoadError
          text={intl.formatMessage(message('journal.error'), { reason: reason(read.failure) })}
          cause={read.failure}
          onRetry={read.retry}
        />
      )}
      {!shown && read.loading && <Skeleton />}
      {shown && (
        <>
          {phone && (
            <p>
              <a href={`tel:${phone.replace(/[^+\d]/g, '')}`}>{phone}</a>
            </p>
          )}
          <div className="payables-total">
            <span>{label('payables.total')}</span>
            <strong>{money(shown.owed)}</strong>
            {shown.since && (
              <span className="muted">
                {[
                  intl.formatMessage(message('payables.since'), { date: formatDate(shown.since, format) }),
                  intl.formatMessage(message('payables.unpaid'), {
                    count: shown.debts.filter((debt) => debt.kind === 'receipt').length,
                  }),
                ].join(' · ')}
              </span>
            )}
            {can(user, 'payments.out') && shown.debts.length > 0 && (
              <button type="button" className="journal-button primary" onClick={() => setPaying(true)}>
                {label('payables.pay')}
              </button>
            )}
          </div>
          {shown.debts.length > 0 && (
            <table className="journal-table" data-cards>
              <thead>
                <tr>
                  <th>{label('payables.column.receipt')}</th>
                  <th>{label('journal.column.date')}</th>
                  <th>{label('expense.shop')}</th>
                  <th className="amount">{label('payables.column.debt')}</th>
                </tr>
              </thead>
              <tbody>
                {shown.debts.map((debt) => (
                  <tr key={debt.id}>
                    <td data-card="title">{debtName(intl, debt)}</td>
                    <td data-label={label('journal.column.date')}>{formatDate(debt.date, format)}</td>
                    <td data-label={label('expense.shop')} data-empty={debt.warehouseName ? undefined : true}>
                      {debt.warehouseName ?? label('sales.missing')}
                    </td>
                    <td className="amount" data-card="amount">
                      {money(debt.owed)}
                    </td>
                  </tr>
                ))}
              </tbody>
              <tfoot>
                <tr>
                  <th scope="row">{label('expense.total')}</th>
                  <td />
                  <td />
                  <td className="amount">{money(shown.owed)}</td>
                </tr>
              </tfoot>
            </table>
          )}
        </>
      )}
      {paying && (
        <PaySupplierDialog
          supplierId={supplierId}
          keys={supplierPayKeys}
          onChanged={() => setVersion((current) => current + 1)}
          onClose={() => setPaying(false)}
        />
      )}
    </section>
  )
}
