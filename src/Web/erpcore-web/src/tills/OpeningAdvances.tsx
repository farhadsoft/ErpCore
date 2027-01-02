import { useState } from 'react'
import { useIntl } from 'react-intl'
import { OPENING_BALANCE_COUNTRIES } from '../catalog/openingBalanceCountries'
import { MoneyText, useDisplayFormat } from '../i18n/displayFormat'
import { formatDate } from '../i18n/format'
import { message, type MessageKey } from '../i18n/locale'
import { OrderMoneyTakeBack } from '../documents/OrderMoneyReverse'
import { isNotPositive } from '../documents/money'
import { addDecimals } from '../journal/decimal'
import { ReverseForm } from '../journal/ReverseForm'
import type { ActionKeys } from '../sales/actionKeys'
import { useVatPayerToday } from '../sales/useVatPayerToday'
import { reverseAdvance } from '../sales/advances'
import { PAYMENT_METHODS } from '../journal/paymentText'
import { AdvanceGiveBack } from './AdvanceGiveBack'
import {
  recordOpeningAdvances,
  reverseOpeningAdvance,
  type OpeningAdvance,
  type OpeningAdvanceGiveBack,
  type OpeningAdvanceUse,
} from './api'
import { EnterLines, type EntryKind } from './OpeningDebts'

const ADVANCES: EntryKind = {
  name: 'openingAdvances',
  id: 'advance',
  words: {
    group: 'opening.advance.new',
    amount: 'opening.advance.amount',
    add: 'opening.advance.add',
    atMost: 'opening.advance.atMost',
    closed: 'opening.advance.closed',
  },
  hasDueDate: false,
  documentOptional: true,
  send: recordOpeningAdvances,
}

type Props = {
  rows: readonly OpeningAdvance[]
  country: string
  startDate: string
  currency: string
  /** The right to enter old advances and take them back. */
  enters: boolean
  /** The right to take money back from an invoice that was paid from an advance. */
  takesBack: boolean
  /** The right to give money back to a customer. */
  givesBack: boolean
  keys: ActionKeys
  onChanged: (said: MessageKey | null) => void
  /** A question is about to be asked: the last "saved" note goes. */
  onAsk: () => void
}

/** What customers had paid before the company started here, for goods they have not had yet: the advances entered, and the lines to enter more. */
export function OpeningAdvances({ rows, country, startDate, currency, enters, takesBack, givesBack, keys, onChanged, onAsk }: Props) {
  const intl = useIntl()
  const format = useDisplayFormat()
  const payer = useVatPayerToday(enters)
  const label = (key: MessageKey) => intl.formatMessage(message(key))
  const [reversing, setReversing] = useState<OpeningAdvance | null>(null)
  const [takingBack, setTakingBack] = useState<{ use: OpeningAdvanceUse; currency: string } | null>(null)
  const [giving, setGiving] = useState<OpeningAdvance | null>(null)
  const [undoing, setUndoing] = useState<{ row: OpeningAdvance; back: OpeningAdvanceGiveBack } | null>(null)
  // The lines open on a press, so the cursor is never taken from the debts above; they stay open after a save.
  const [opened, setOpened] = useState(false)
  const total = addDecimals(rows.map((row) => row.amount))

  if (country !== '' && !OPENING_BALANCE_COUNTRIES.includes(country)) return null
  // A VAT payer with nothing saved has nothing to read or write here: the heading and the reason only.
  const nothingToDo = enters && payer === true && rows.length === 0

  return (
    <section className="opening-debts opening-advances" aria-labelledby="opening-advances-title">
      <div className="opening-heading">
        <h3 id="opening-advances-title">{label('opening.advance.title')}</h3>
        {!nothingToDo && (
          <span>
            {rows.length === 0 || total === null ? label('opening.none') : <MoneyText amount={total} currency={currency} />}
          </span>
        )}
      </div>
      {!nothingToDo && <p className="muted">{label('opening.advance.note')}</p>}
      {rows.length > 0 && (
        <table className="journal-table" data-cards aria-labelledby="opening-advances-title">
          <thead>
            <tr>
              <th>{label('form.field.customer')}</th>
              <th>{label('opening.debt.number')}</th>
              <th>{label('opening.debt.documentDate')}</th>
              <th className="amount">{label('opening.advance.amount')}</th>
              <th className="amount">{label('opening.advance.left')}</th>
              <th>{label('opening.advance.usedOn')}</th>
              <th>
                <span className="visually-hidden">{label('opening.debt.actions')}</span>
              </th>
            </tr>
          </thead>
          <tbody>
            {rows.map((row) => (
              <tr key={row.id}>
                <td data-card="title" data-label={label('form.field.customer')}>
                  {row.customerName}
                </td>
                <td data-label={label('opening.debt.number')}>{row.number}</td>
                <td data-label={label('opening.debt.documentDate')}>{formatDate(row.documentDate, format)}</td>
                <td className="amount" data-card="amount" data-label={label('opening.advance.amount')}>
                  <MoneyText amount={row.amount} currency={row.currency} />
                </td>
                <td className="amount" data-label={label('opening.advance.left')}>
                  <MoneyText amount={row.left} currency={row.currency} />
                </td>
                <td data-label={label('opening.advance.usedOn')} data-empty={row.uses.length + (row.giveBacks?.length ?? 0) === 0 || undefined}>
                  {row.uses.length + (row.giveBacks?.length ?? 0) > 0 && (
                    <ul className="advance-uses">
                      {row.uses.map((use) => (
                        <li key={use.id}>
                          <span>
                            {use.invoiceNumber} · {formatDate(use.date, format)}: <MoneyText amount={use.amount} currency={row.currency} />
                          </span>
                          {takesBack && (
                            <button
                              type="button"
                              className="journal-button"
                              aria-label={`${label('order.money.takeBack')}: ${use.invoiceNumber}, ${row.customerName}`}
                              onClick={() => {
                                onAsk()
                                setTakingBack({ use, currency: row.currency })
                              }}
                            >
                              {label('order.money.takeBack')}
                            </button>
                          )}
                        </li>
                      ))}
                      {row.giveBacks?.map((back) => (
                        <li key={back.id}>
                          <span>
                            {label('opening.advance.givenBack')} · {formatDate(back.date, format)} · {label(PAYMENT_METHODS[back.method])}:{' '}
                            <MoneyText amount={back.amount} currency={row.currency} />
                          </span>
                          {takesBack && (
                            <button
                              type="button"
                              className="journal-button"
                              aria-label={`${label('journal.action.cancelRecord')}: ${label('opening.advance.givenBack')} ${formatDate(back.date, format)}, ${row.customerName}`}
                              onClick={() => {
                                onAsk()
                                setUndoing({ row, back })
                              }}
                            >
                              {label('journal.action.cancelRecord')}
                            </button>
                          )}
                        </li>
                      ))}
                    </ul>
                  )}
                </td>
                <td>
                  {row.books !== 'posted' ? (
                    <span className="muted">{label(row.books === 'failed' ? 'expense.books.failed' : 'expense.books.pending')}</span>
                  ) : (
                    <div className="advance-actions">
                      {givesBack && !isNotPositive(row.left) && (
                        <button
                          type="button"
                          className="journal-button"
                          aria-label={`${label('refund.title')}: ${row.customerName}, ${row.number}`}
                          onClick={() => {
                            onAsk()
                            setGiving(row)
                          }}
                        >
                          {label('refund.title')}
                        </button>
                      )}
                      {enters && (
                        <button
                          type="button"
                          className="journal-button"
                          aria-label={`${label('journal.action.cancelRecord')}: ${row.customerName}, ${row.number}`}
                          onClick={() => {
                            onAsk()
                            setReversing(row)
                          }}
                        >
                          {label('journal.action.cancelRecord')}
                        </button>
                      )}
                    </div>
                  )}
                </td>
              </tr>
            ))}
          </tbody>
        </table>
      )}
      {enters &&
        (payer === true ? (
          <p className="muted">{label('refusal.payments.opening_advance_vat_payer')}</p>
        ) : opened ? (
          <>
            <p className="muted">{label('opening.advance.optional')}</p>
            <EnterLines kind={ADVANCES} startDate={startDate} currency={currency} keys={keys} focused onChanged={onChanged} />
          </>
        ) : (
          <button type="button" className="journal-button opening-debt-add" onClick={() => setOpened(true)}>
            {label('opening.advance.add')}
          </button>
        ))}
      {takingBack && (
        <OrderMoneyTakeBack
          use={takingBack.use}
          currency={takingBack.currency}
          invoiceNumber={takingBack.use.invoiceNumber}
          keys={keys}
          hint="oldAdvance.takeBack.note"
          onTakenBack={() => {
            setTakingBack(null)
            onChanged('order.money.takeBack.done')
          }}
          onClose={(stale) => {
            setTakingBack(null)
            if (stale) onChanged(null)
          }}
        />
      )}
      {giving && (
        <AdvanceGiveBack
          advance={giving}
          cash={takesBack}
          keys={keys}
          onGiven={() => {
            setGiving(null)
            onChanged('refund.saved')
          }}
          onClose={(stale) => {
            setGiving(null)
            if (stale) onChanged(null)
          }}
        />
      )}
      {undoing && (
        <ReverseForm
          title="journal.reverse.titleRefund"
          record={undoing.back}
          fixedDate
          hint="journal.reverse.hintRefund"
          action="journal.action.cancelRecord"
          personalHint="journal.reverse.hintPersonal"
          send={({ reason }, key) => reverseAdvance(undoing.back.id, { reason }, key)}
          keys={keys}
          onReversed={() => {
            setUndoing(null)
            onChanged('journal.reverse.done')
          }}
          onClose={(stale) => {
            setUndoing(null)
            if (stale) onChanged(null)
          }}
        >
          <dl className="dialog-summary">
            <div>
              <dt>{label('form.field.customer')}</dt>
              <dd>{undoing.row.customerName}</dd>
            </div>
            <div>
              <dt>{label('confirm.detail.document')}</dt>
              <dd>{intl.formatMessage(message('journal.oldAdvance'), { number: undoing.row.number })}</dd>
            </div>
            <div>
              <dt>{label('payment.date')}</dt>
              <dd>{formatDate(undoing.back.date, format)}</dd>
            </div>
            <div>
              <dt>{label('payment.method')}</dt>
              <dd>{label(PAYMENT_METHODS[undoing.back.method])}</dd>
            </div>
            <div className="dialog-summary-total">
              <dt>{label('journal.reverse.amountReturned')}</dt>
              <dd>
                <MoneyText amount={undoing.back.amount} currency={undoing.row.currency} />
              </dd>
            </div>
          </dl>
        </ReverseForm>
      )}
      {reversing && (
        <ReverseForm
          title="opening.advance.reverse.title"
          record={{ id: reversing.id, date: reversing.entryDate }}
          undated={{ closed: 'opening.advance.closed' }}
          hint="opening.advance.reverse.hint"
          ledgerNote={false}
          action="journal.action.cancelRecord"
          personalHint="journal.reverse.hintPersonal"
          send={(input, key) => reverseOpeningAdvance(reversing.id, input.reason, key)}
          keys={keys}
          onReversed={() => {
            setReversing(null)
            onChanged('opening.advance.reverse.done')
          }}
          onClose={(stale) => {
            setReversing(null)
            if (stale) onChanged(null)
          }}
        >
          <dl className="dialog-summary">
            <div>
              <dt>{label('form.field.customer')}</dt>
              <dd>{reversing.customerName}</dd>
            </div>
            <div>
              <dt>{label('opening.debt.oldDocument')}</dt>
              <dd>
                {reversing.number} · {formatDate(reversing.documentDate, format)}
              </dd>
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
    </section>
  )
}
