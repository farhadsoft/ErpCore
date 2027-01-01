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
import { withQuery } from '../journal/api'
import { PeriodPopover } from '../journal/JournalFilters'
import { JournalView, type JournalColumn } from '../journal/JournalView'
import { MethodSelect } from '../journal/MethodSelect'
import { ALL_TIME, periodRange, THIS_MONTH, type PeriodChoice } from '../journal/period'
import { ReverseForm } from '../journal/ReverseForm'
import { useMethodTotals } from '../journal/useMethodTotals'
import { pagerOf, seenCount, useJournal } from '../journal/useJournal'
import { useReason } from '../i18n/useProblemTitle'
import { ActionKeys } from '../sales/actionKeys'
import { useVatPayerToday } from '../sales/useVatPayerToday'
import { useCompanyDate } from '../today'
import { listSupplierPaymentPage, reverseSupplierPayment, type SupplierPayment } from './api'
import { ChoosePayee } from './ChoosePayee'
import { supplierPayKeys } from './payKeys'
import { PaySupplierDialog } from './PaySupplierDialog'

type OpenItem = (sectionId: string, itemId: string, recordId?: string) => void

/** The payments made to suppliers, and taking a wrong one back. */
export function SupplierPayments({
  initialDate,
  initialPeriod,
  openItem,
}: {
  initialDate?: string
  /** The period a link asked for, in place of this month. */
  initialPeriod?: PeriodChoice
  openItem?: OpenItem
}) {
  const intl = useIntl()
  const reason = useReason('journal.forbidden')
  // "This month" has no bounds until the company's date is known: the list waits for it instead of asking for every year.
  const { today, error: dateError, retry } = useCompanyDate()
  // `initialDate` opens the list on that one day (a search hit).
  const [period, setPeriod] = useState<PeriodChoice>(
    initialDate ? { kind: 'range', from: initialDate, to: initialDate } : (initialPeriod ?? THIS_MONTH),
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
  return <Entries today={today} period={period} onPeriod={setPeriod} openItem={openItem} />
}

type EntriesProps = {
  today: string
  period: PeriodChoice
  onPeriod: (period: PeriodChoice) => void
  openItem?: OpenItem
}

function Entries({ today, period, onPeriod, openItem }: EntriesProps) {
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
  // A debt is a cost figure: paying one needs the right to see costs, as on "what we owe". A company that pays VAT keeps no
  // supplier debts here, so it has nobody to pay from this list: offered only once the company is known not to be one.
  const mayPay = can(user, 'payments.out') && can(user, 'inventory.cost.read')
  const vatPayer = useVatPayerToday(mayPay)
  const pays = mayPay && vatPayer === false
  /** A new payment: choosing whom to pay, then the payment to the one chosen. */
  const [paying, setPaying] = useState<'choose' | { supplierId: string } | null>(null)

  const [method, setMethod] = useState<SupplierPayment['method'] | ''>('')

  const journal = useJournal<SupplierPayment>(
    JSON.stringify([range, method]),
    (cursor, signal) => listSupplierPaymentPage(range, cursor, signal, method),
    'journal.forbidden',
  )
  const totals = useMethodTotals({
    url: withQuery('/api/payments/supplier-payments/totals', { from: range.from, to: range.to, method }),
    method,
    period,
    openItem,
  })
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
        actions={{
          ...(pays && {
            create: {
              kind: 'live' as const,
              label: 'payables.pay' as const,
              pays: true,
              onClick: () => {
                setDone(false)
                setPaying('choose')
              },
            },
          }),
          ...(reverses && {
            reverse: offReason
              ? { kind: 'off' as const, reason: label(offReason) }
              : {
                  kind: 'live' as const,
                  onClick: () => {
                    setDone(false)
                    setReversing(selected!)
                  },
                },
          }),
        }}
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
          <>
            {done && (
              <p role="status" className="toast">
                {label('supplierPayments.reverse.done')}
              </p>
            )}
            {totals.failure}
          </>
        }
        filters={
          <>
            <PeriodPopover value={period} onChange={onPeriod} />
            <MethodSelect value={method} methods={['cash', 'bank']} onChange={setMethod} />
          </>
        }
        columns={columns}
        rows={journal.rows}
        rowKey={(payment) => payment.id}
        loading={journal.loading}
        error={journal.error}
        cause={journal.cause}
        onRetry={journal.reload}
        pager={pagerOf(journal)}
        periodTotals={totals.lines}
        filtered={range.from !== null || range.to !== null || method !== ''}
        onClear={() => {
          onPeriod(ALL_TIME)
          setMethod('')
        }}
        empty={{
          none: 'supplierPayments.none',
          // With a method chosen the period alone does not explain an empty list.
          filtered: method ? 'journal.empty.rowsFiltered' : 'supplierPayments.noneInPeriod',
        }}
      />
      {paying === 'choose' && <ChoosePayee onChoose={(supplierId) => setPaying({ supplierId })} onClose={() => setPaying(null)} />}
      {paying && paying !== 'choose' && (
        <PaySupplierDialog
          supplierId={paying.supplierId}
          keys={supplierPayKeys}
          onChanged={() => {
            journal.reload()
            totals.reload()
          }}
          onClose={() => setPaying(null)}
        />
      )}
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
            totals.reload()
          }}
          onClose={(stale) => {
            setReversing(null)
            if (stale) {
              journal.reload()
              totals.reload()
            }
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
