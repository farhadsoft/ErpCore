import { useState } from 'react'
import { useIntl } from 'react-intl'
import { useAuth } from '../auth/AuthProvider'
import { can } from '../auth/session'
import { LoadError } from '../components/states'
import { ExpenseState } from '../expenses/ExpenseState'
import { PAID_FROM } from '../expenses/expenseText'
import { MoneyText, useDisplayFormat } from '../i18n/displayFormat'
import { formatDate } from '../i18n/format'
import { message, type MessageKey } from '../i18n/locale'
import { PeriodPopover } from '../journal/JournalFilters'
import { JournalView, type JournalColumn } from '../journal/JournalView'
import { ALL_TIME, periodRange, THIS_MONTH, type PeriodChoice } from '../journal/period'
import { ReverseForm } from '../journal/ReverseForm'
import { pagerOf, seenCount, useJournal } from '../journal/useJournal'
import { useReason } from '../i18n/useProblemTitle'
import { ActionKeys } from '../sales/actionKeys'
import { useCompanyDate } from '../today'
import { listSupplierPaymentPage, reverseSupplierPayment, type SupplierPayment } from './api'

/** The payments made to suppliers, and taking a wrong one back. */
export function SupplierPayments({ initialDate }: { initialDate?: string }) {
  const intl = useIntl()
  const reason = useReason('journal.forbidden')
  // "This month" has no bounds until the company's date is known: the list waits for it instead of asking for every year.
  const { today, error: dateError, retry } = useCompanyDate()
  // `initialDate` opens the list on that one day (a search hit).
  const [period, setPeriod] = useState<PeriodChoice>(
    initialDate ? { kind: 'range', from: initialDate, to: initialDate } : THIS_MONTH,
  )
  const label = (key: MessageKey) => intl.formatMessage(message(key))

  if (!today) {
    return (
      <section className="records journal" aria-busy={!dateError}>
        <div className="journal-heading">
          <h2>{label('nav.item.supplierPayments')}</h2>
        </div>
        {dateError ? (
          <LoadError
            text={intl.formatMessage(message('journal.error'), { reason: reason(dateError) })}
            cause={dateError}
            onRetry={retry}
          />
        ) : (
          <p className="muted" role="status">
            {label('sales.list.loading')}
          </p>
        )}
      </section>
    )
  }
  return <Entries today={today} period={period} onPeriod={setPeriod} />
}

type EntriesProps = { today: string; period: PeriodChoice; onPeriod: (period: PeriodChoice) => void }

function Entries({ today, period, onPeriod }: EntriesProps) {
  const intl = useIntl()
  const format = useDisplayFormat()
  const { user } = useAuth()
  const label = (key: MessageKey) => intl.formatMessage(message(key))
  const range = periodRange(period, today)
  const [selectedId, setSelectedId] = useState<string | null>(null)
  const [reversing, setReversing] = useState<SupplierPayment | null>(null)
  const [keys] = useState(() => new ActionKeys())
  const [done, setDone] = useState(false)
  const reverses = can(user, 'payments.out') && can(user, 'payments.reverse')

  const journal = useJournal<SupplierPayment>(
    JSON.stringify(range),
    (cursor, signal) => listSupplierPaymentPage(range, cursor, signal),
    'journal.forbidden',
  )
  // Only a row on screen can be acted on.
  const selected = journal.rows.find((payment) => payment.id === selectedId)
  const offReason: MessageKey | null = !selected
    ? 'journal.reason.select'
    : selected.reversesId
      ? 'refusal.payments.not_reversible'
      : selected.reversedById
        ? 'refusal.payments.already_reversed'
        : selected.books !== 'posted'
          ? 'refusal.payments.original_not_booked'
          : null

  const columns: JournalColumn<SupplierPayment>[] = [
    { label: 'journal.column.number', cell: (payment) => payment.number },
    { label: 'journal.column.date', cell: (payment) => formatDate(payment.date, format) },
    { label: 'form.field.supplier', cell: (payment) => payment.supplierName },
    {
      label: 'expense.from',
      cell: (payment) => [label(PAID_FROM[payment.method]), payment.warehouseName].filter(Boolean).join(' · '),
    },
    {
      label: 'journal.column.amount',
      numeric: true,
      cell: (payment) => <MoneyText amount={payment.amount} currency={payment.currency} />,
    },
    { label: 'journal.column.status', className: 'state-cell', cell: (payment) => <ExpenseState expense={payment} /> },
  ]

  return (
    <>
      <JournalView
        title="nav.item.supplierPayments"
        count="journal.count.records"
        seen={seenCount(journal)}
        actions={
          reverses
            ? {
                reverse: offReason
                  ? { kind: 'off', reason: label(offReason) }
                  : {
                      kind: 'live',
                      onClick: () => {
                        setDone(false)
                        setReversing(selected!)
                      },
                    },
              }
            : {}
        }
        selected={selected?.number}
        selection={
          reverses
            ? {
                key: selected?.id ?? null,
                onSelect: (payment) => {
                  if (payment.id === selectedId) return
                  setSelectedId(payment.id)
                  setDone(false)
                },
                onDrop: () => {
                  setSelectedId(null)
                  setDone(false)
                },
                // A payment has no screen of its own to open.
                onOpen: () => undefined,
              }
            : undefined
        }
        notice={
          done && (
            <p role="status" className="toast">
              {label('supplierPayments.reverse.done')}
            </p>
          )
        }
        filters={<PeriodPopover value={period} onChange={onPeriod} />}
        columns={columns}
        rows={journal.rows}
        rowKey={(payment) => payment.id}
        loading={journal.loading}
        error={journal.error}
        cause={journal.cause}
        onRetry={journal.reload}
        pager={pagerOf(journal)}
        filtered={range.from !== null || range.to !== null}
        onClear={() => onPeriod(ALL_TIME)}
        empty={{ none: 'supplierPayments.none', filtered: 'supplierPayments.noneInPeriod' }}
      />
      {reversing && (
        <ReverseForm
          title="supplierPayments.reverse.title"
          record={reversing}
          // Dated as the payment, the undo gives the debt back as of that day too.
          fromRecordDate
          hint="supplierPayments.reverse.hint"
          personalHint="journal.reverse.hintPersonal"
          send={(input, key) => reverseSupplierPayment(reversing.id, input, key)}
          keys={keys}
          onReversed={(undo) => {
            setReversing(null)
            setSelectedId(undo.id)
            setDone(true)
            journal.reload()
          }}
          onClose={(stale) => {
            setReversing(null)
            if (stale) journal.reload()
          }}
        >
          <dl className="dialog-summary">
            <div>
              <dt>{label('journal.column.number')}</dt>
              <dd>{reversing.number}</dd>
            </div>
            <div>
              <dt>{label('form.field.supplier')}</dt>
              <dd>{reversing.supplierName}</dd>
            </div>
            <div className="dialog-summary-total">
              <dt>{label('payment.amount')}</dt>
              <dd>
                <MoneyText amount={reversing.amount} currency={reversing.currency} />
              </dd>
            </div>
          </dl>
        </ReverseForm>
      )}
    </>
  )
}
