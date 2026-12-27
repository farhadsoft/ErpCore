import { useEffect, useState } from 'react'
import { useIntl } from 'react-intl'
import { useAuth } from '../auth/AuthProvider'
import { can } from '../auth/session'
import { LoadError, Skeleton } from '../components/states'
import { foldSearch } from '../documents/foldSearch'
import { MoneyText, useDisplayFormat } from '../i18n/displayFormat'
import { formatDate } from '../i18n/format'
import { message, type MessageKey } from '../i18n/locale'
import { JournalView, type JournalColumn } from '../journal/JournalView'
import { useReason } from '../journal/useJournal'
import { useRead } from '../ledger/useRead'
import { getRecord, ProblemError } from '../metadata/api'
import { ActionKeys } from '../sales/actionKeys'
import { listPayables, readPayable, type Payable, type PayableRow, type Payables as Answer } from './api'
import { PaySupplierDialog } from './PaySupplierDialog'
import { debtName } from './text'

const keyOf = (row: PayableRow) => row.supplierId ?? ''

/** What the company owes each supplier, one supplier's open debts, and paying them. */
export function Payables() {
  const intl = useIntl()
  const format = useDisplayFormat()
  const { user } = useAuth()
  const reason = useReason('journal.forbidden')
  const label = (key: MessageKey) => intl.formatMessage(message(key))
  const [version, setVersion] = useState(0)
  const [keys] = useState(() => new ActionKeys())
  const [search, setSearch] = useState('')
  const [selectedId, setSelectedId] = useState<string | null>(null)
  const [opened, setOpened] = useState<string | null>(null)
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
      {opened ? (
        <SupplierAccount
          key={opened}
          supplierId={opened}
          version={version}
          onBack={() => setOpened(null)}
          onPay={pays ? () => setPaying(opened) : undefined}
        />
      ) : (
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
            <input
              type="search"
              className="payables-search"
              aria-label={label('payables.search')}
              placeholder={label('payables.search')}
              value={search}
              onChange={(event) => setSearch(event.target.value)}
            />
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
            // Goods from nobody named have no account to open.
            onOpen: (row) => row.supplierId && setOpened(row.supplierId),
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
      )}
      {paying && <PaySupplierDialog supplierId={paying} keys={keys} onChanged={changed} onClose={() => setPaying(null)} />}
    </>
  )
}

type AccountProps = { supplierId: string; version: number; onBack: () => void; onPay?: () => void }

/** One supplier: what is owed, since when, and the debts in the order a payment closes them. */
function SupplierAccount({ supplierId, version, onBack, onPay }: AccountProps) {
  const intl = useIntl()
  const format = useDisplayFormat()
  const { user } = useAuth()
  const reason = useReason('journal.forbidden')
  const label = (key: MessageKey) => intl.formatMessage(message(key))
  const read = useRead(`payable:${supplierId}:${version}`, (signal) => readPayable(supplierId, signal))
  const [shown, setShown] = useState<Payable | null>(null)
  if (read.data && read.data !== shown) setShown(read.data)
  const [phone, setPhone] = useState('')
  const parties = can(user, 'parties.read')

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
    <section className="records journal supplier-account" aria-busy={read.loading}>
      <button type="button" className="link-button supplier-back" onClick={onBack}>
        <span aria-hidden="true">← </span>
        {label('nav.item.payables')}
      </button>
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
          <div className="journal-heading">
            <h2>{shown.supplierName}</h2>
          </div>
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
            {onPay && shown.debts.length > 0 && (
              <button type="button" className="journal-button primary" onClick={onPay}>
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
    </section>
  )
}
