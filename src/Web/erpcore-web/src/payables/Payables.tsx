import { useState } from 'react'
import { useIntl } from 'react-intl'
import { useAuth } from '../auth/AuthProvider'
import { can } from '../auth/session'
import { useDocuments } from '../components/documentWindows'
import { foldSearch } from '../documents/foldSearch'
import { MoneyText, useDisplayFormat } from '../i18n/displayFormat'
import { formatDate } from '../i18n/format'
import { message, type MessageKey } from '../i18n/locale'
import { JournalView, type JournalColumn } from '../journal/JournalView'
import { InSearchRow } from '../journal/searchRow'
import { useReason } from '../i18n/useProblemTitle'
import { useRead } from '../ledger/useRead'
import { ProblemError } from '../metadata/api'
import { listPayables, type PayableRow, type Payables as Answer } from './api'
import { supplierPayKeys } from './payKeys'
import { PaySupplierDialog } from './PaySupplierDialog'

const keyOf = (row: PayableRow) => row.supplierId ?? ''

/** What the company owes each supplier, and paying them. One supplier's debts open in a window of their own (decision 175). */
export function Payables() {
  const intl = useIntl()
  const format = useDisplayFormat()
  const { user } = useAuth()
  const reason = useReason('journal.forbidden')
  const documents = useDocuments()
  const label = (key: MessageKey) => intl.formatMessage(message(key))
  const [version, setVersion] = useState(0)
  const [search, setSearch] = useState('')
  const [selectedId, setSelectedId] = useState<string | null>(null)
  const [paying, setPaying] = useState<string | null>(null)
  const read = useRead(`payables:${version}`, listPayables)
  // The list stays on screen while it is read again.
  const [shown, setShown] = useState<Answer | null>(null)
  if (read.data && read.data !== shown) setShown(read.data)

  const changed = () => setVersion((current) => current + 1)
  const pays = can(user, 'payments.out')
  const vatPayer = read.failure instanceof ProblemError && read.failure.code === 'payments.supplier_debts_vat_payer'

  if (vatPayer) {
    return (
      <section className="records journal">
        <div className="journal-heading">
          <h2>{label('nav.item.payables')}</h2>
        </div>
        <p className="undo-warn">{label('payables.vatPayer')}</p>
        <p className="muted">{label('payables.vatPayer.later')}</p>
      </section>
    )
  }

  const nameOf = (row: PayableRow) => row.supplierName ?? label('payables.unnamed')
  const wanted = foldSearch(search.trim())
  const rows = (shown?.rows ?? []).filter((row) => !wanted || foldSearch(nameOf(row)).includes(wanted))
  // Only a row on screen can be acted on.
  const selected = rows.find((row) => keyOf(row) === selectedId)
  const offReason: MessageKey | null = !selected
    ? 'journal.reason.select'
    : selected.supplierId === null
      ? 'payables.unnamed.hint'
      : null

  const columns: JournalColumn<PayableRow>[] = [
    {
      label: 'form.field.supplier',
      // A name that opens an account looks like a link; goods from nobody named have none to open.
      cell: (row) => (row.supplierId ? <span className="payables-link">{nameOf(row)}</span> : nameOf(row)),
    },
    { label: 'payables.column.receipts', className: 'payables-count', cell: (row) => row.receipts },
    { label: 'payables.column.oldest', cell: (row) => (row.since ? formatDate(row.since, format) : label('sales.missing')) },
    {
      label: 'payables.column.debt',
      numeric: true,
      cell: (row) => <MoneyText amount={row.owed} currency={shown!.currency} />,
    },
  ]

  return (
    <>
      <JournalView
        title="nav.item.payables"
        count="journal.count.records"
        seen={String(rows.length)}
        actions={
          pays
            ? {
                create: offReason
                  ? { kind: 'off', label: 'payables.pay', reason: label(offReason), pays: true }
                  : { kind: 'live', label: 'payables.pay', onClick: () => setPaying(selected!.supplierId), pays: true },
              }
            : {}
        }
        selected={selected && nameOf(selected)}
        filters={
          <InSearchRow>
            <input
              type="search"
              className="payables-search"
              aria-label={label('payables.search')}
              placeholder={label('payables.search')}
              value={search}
              onChange={(event) => setSearch(event.target.value)}
            />
          </InSearchRow>
        }
        notice={
          shown &&
          shown.rows.length > 0 && (
            <div className="payables-total">
              <span>{label('payables.total')}</span>
              <strong>
                <MoneyText amount={shown.total} currency={shown.currency} />
              </strong>
              <span className="muted">
                {intl.formatMessage(message('payables.suppliers'), { count: shown.suppliers })}
              </span>
            </div>
          )
        }
        noticeFirst
        columns={columns}
        rows={rows}
        rowKey={keyOf}
        selection={{
          key: selected ? keyOf(selected) : null,
          onSelect: (row) => setSelectedId(keyOf(row)),
          onDrop: () => setSelectedId(null),
          // Goods from nobody named have no account to open.
          onOpen: (row) => row.supplierId && documents.open({ type: 'supplierAccount', id: row.supplierId }),
        }}
        loading={read.loading && !shown}
        error={
          read.failure === null
            ? null
            : intl.formatMessage(message('journal.error'), { reason: reason(read.failure) })
        }
        cause={read.failure}
        onRetry={read.retry}
        filtered={wanted !== ''}
        onClear={() => setSearch('')}
        empty={{ none: 'payables.none', filtered: 'payables.noMatch' }}
      />
      {paying && <PaySupplierDialog supplierId={paying} keys={supplierPayKeys} onChanged={changed} onClose={() => setPaying(null)} />}
    </>
  )
}
