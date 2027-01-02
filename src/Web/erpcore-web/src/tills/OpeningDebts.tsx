import { useEffect, useLayoutEffect, useRef, useState, type KeyboardEvent } from 'react'
import { useIntl } from 'react-intl'
import { OPENING_BALANCE_COUNTRIES } from '../catalog/openingBalanceCountries'
import { ProblemText } from '../components/ProblemText'
import { DecimalInput } from '../documents/DecimalInput'
import { PaidNotice } from '../documents/PaidNotice'
import { PaymentDialog } from '../documents/PaymentDialog'
import { RowFaults } from '../documents/RowFaults'
import { showTyped } from '../documents/draft'
import { ReferenceSelect } from '../documents/ReferenceSelect'
import { useAsked } from '../documents/useAsked'
import { useFailureText } from '../documents/useFailureText'
import { useGoToField } from '../documents/useGoToField'
import { useLostAnswer } from '../documents/useLostAnswer'
import { useRefusedLines } from '../documents/useRefusedLines'
import { MoneyText, useDisplayFormat } from '../i18n/displayFormat'
import { formatDate } from '../i18n/format'
import { message, type MessageKey } from '../i18n/locale'
import type { Said } from '../i18n/useProblemTitle'
import type { Payment } from '../journal/api'
import { addDecimals } from '../journal/decimal'
import { ReverseForm } from '../journal/ReverseForm'
import { ProblemError } from '../metadata/api'
import { useAmountMark } from '../components/amountMark'
import { normalizeDecimal } from '../metadata/fields'
import { useVatPayerToday } from '../sales/useVatPayerToday'
import type { ActionKeys } from '../sales/actionKeys'
import { useCompanyToday } from '../today'
import { useUnsavedChanges } from '../unsaved'
import { recordOpeningDebts, reverseOpeningDebt, type OpeningDebt, type OpeningDebtInput } from './api'

/** The most lines one save takes. */
const MOST_LINES = 100
const AMOUNT = /^\d+(\.\d{1,2})?$/
/** The earliest date the server takes for an old document. */
const EARLIEST = '2000-01-01'

type Field = 'customerId' | 'number' | 'documentDate' | 'dueDate' | 'amount'
type Line = { key: number; customerId: string; customerLabel: string; number: string; documentDate: string; halfDate: boolean; dueDate: string; amount: string }
type LineError = { key: number; field: Field; said: Said }
/** A refusal of the server names lines; a field it names may be one this form has no box for. */
type Refused = { key: number; field: string; said: Said }

const emptyLine = (key: number): Line => ({ key, customerId: '', customerLabel: '', number: '', documentDate: '', halfDate: false, dueDate: '', amount: '' })

/** A line nothing was typed in: it is not sent. */
const isBlank = (line: Line) => !line.customerId && !line.number.trim() && !line.documentDate && !line.halfDate && !line.dueDate && !line.amount.trim()

export const nonZero = (amount: string) => /[1-9]/.test(amount)

/** The server's order, oldest document first, with the debts paid in full moved to the end. */
export const unpaidFirst = <T extends { remaining: string }>(rows: readonly T[]) =>
  [...rows].sort((a, b) => Number(!nonZero(a.remaining)) - Number(!nonZero(b.remaining)))
/** Something is left and its day is past, counted as the dashboard counts it: without a due date, from the document date. */
export const isOverdue = (debt: Pick<OpeningDebt, 'dueDate' | 'documentDate' | 'remaining'>, today: string) =>
  nonZero(debt.remaining) && today !== '' && (debt.dueDate ?? debt.documentDate) < today

function dayBefore(date: string): string {
  const day = new Date(`${date}T00:00:00Z`)
  day.setUTCDate(day.getUTCDate() - 1)
  return day.toISOString().slice(0, 10)
}

type Props = {
  rows: readonly OpeningDebt[]
  country: string
  startDate: string
  currency: string
  /** The right to enter old debts and take them back. */
  enters: boolean
  /** The right to take a payment on one. */
  pays: boolean
  keys: ActionKeys
  onChanged: (said: MessageKey | null) => void
  /** A question is about to be asked: the last "saved" note goes. */
  onAsk: () => void
  /** The screen was opened for this part of it (ERPCO-962): it is brought into view. */
  arrive?: boolean
  /** Opens the load of these debts from a file (ERPCO-958). */
  onFromFile: () => void
}

/** What customers already owed when the company started to keep its money here: the debts entered, and the lines to enter more. */
export function OpeningDebts({ rows, country, startDate, currency, enters, pays, keys, onChanged, onAsk, arrive, onFromFile }: Props) {
  const intl = useIntl()
  const format = useDisplayFormat()
  const today = useCompanyToday()
  const payer = useVatPayerToday(enters)
  const label = (key: MessageKey) => intl.formatMessage(message(key))
  const [reversing, setReversing] = useState<OpeningDebt | null>(null)
  const [paying, setPaying] = useState<OpeningDebt | null>(null)
  /** The payment just taken here, whose receipt is offered. */
  const [taken, setTaken] = useState<Payment | null>(null)
  const left = addDecimals(rows.map((row) => row.remaining))
  const listed = unpaidFirst(rows)
  // With nothing saved the lines are open; otherwise the button opens them, and they stay after a save.
  const [opened, setOpened] = useState(rows.length === 0)
  const [asked, setAsked] = useState(false)
  const section = useRef<HTMLElement>(null)
  useEffect(() => {
    if (arrive) section.current?.scrollIntoView?.({ block: 'start' })
  }, [arrive])

  if (country !== '' && !OPENING_BALANCE_COUNTRIES.includes(country)) return null
  // A VAT payer with nothing saved has nothing to read or write here: the heading and the reason only.
  const nothingToDo = enters && payer === true && rows.length === 0

  return (
    <section ref={section} className="opening-debts" aria-labelledby="opening-debts-title">
      <div className="opening-heading">
        <h3 id="opening-debts-title">{label('opening.debt.title')}</h3>
        {!nothingToDo && (
          <span>
            {rows.length === 0 || left === null ? (
              label('opening.none')
            ) : (
              <>
                {label('opening.debt.leftTotal')} <MoneyText amount={left} currency={currency} />
              </>
            )}
          </span>
        )}
      </div>
      {taken && <PaidNotice key={taken.id} of={{ payment: taken }} onClose={() => setTaken(null)} />}
      {!nothingToDo && <p className="muted">{label('opening.debt.note')}</p>}
      {enters && payer !== true && (
        <p>
          <button type="button" className="journal-button opening-debt-file" onClick={onFromFile}>
            {label('debtFile.open.customer')}
          </button>
        </p>
      )}
      {rows.length > 0 && (
        <>
          <table className="journal-table" data-cards aria-labelledby="opening-debts-title">
            <thead>
              <tr>
                <th>{label('form.field.customer')}</th>
                <th>{label('opening.debt.number')}</th>
                <th>{label('opening.debt.documentDate')}</th>
                <th>{label('opening.debt.dueDate')}</th>
                <th className="amount">{label('opening.debt.debt')}</th>
                <th className="amount">{label('opening.debt.paid')}</th>
                <th className="amount">{label('opening.debt.left')}</th>
                <th>
                  <span className="visually-hidden">{label('opening.debt.actions')}</span>
                </th>
              </tr>
            </thead>
            <tbody>
              {listed.map((row) => {
                const paid = nonZero(row.paid)
                const overdue = isOverdue(row, today)
                return (
                  <tr key={row.id}>
                    <td data-card="title" data-label={label('form.field.customer')}>
                      {row.customerName}
                    </td>
                    <td data-label={label('opening.debt.number')}>{row.number}</td>
                    <td data-label={label('opening.debt.documentDate')}>{formatDate(row.documentDate, format)}</td>
                    <td data-label={label('opening.debt.dueDate')}>
                      {row.dueDate === null ? '—' : formatDate(row.dueDate, format)}
                      {overdue && <strong className="field-error"> {label('opening.debt.overdue')}</strong>}
                    </td>
                    <td className="amount" data-label={label('opening.debt.debt')}>
                      <MoneyText amount={row.amount} currency={row.currency} />
                    </td>
                    <td className="amount" data-label={label('opening.debt.paid')}>
                      <MoneyText amount={row.paid} currency={row.currency} />
                    </td>
                    <td className="amount" data-card="amount" data-label={label('opening.debt.left')}>
                      <strong>
                        <MoneyText amount={row.remaining} currency={row.currency} />
                      </strong>
                    </td>
                    <td>
                      {row.books !== 'posted' ? (
                        <span className="muted">{label(row.books === 'failed' ? 'expense.books.failed' : 'expense.books.pending')}</span>
                      ) : (
                        <>
                          {!nonZero(row.remaining) && <span className="muted">{label('opening.debt.fullyPaid')} </span>}
                          {pays && nonZero(row.remaining) && (
                            <button
                              type="button"
                              className="journal-button opening-debt-pay"
                              aria-label={`${label('opening.debt.pay')}: ${row.customerName}, ${row.number}`}
                              onClick={() => {
                                onAsk()
                                setPaying(row)
                              }}
                            >
                              {label('opening.debt.pay')}
                            </button>
                          )}
                          {enters && (
                            <button
                              type="button"
                              className="journal-button"
                              disabled={paid}
                              aria-label={`${label('journal.action.cancelRecord')}: ${row.customerName}, ${row.number}`}
                              onClick={() => {
                                onAsk()
                                setReversing(row)
                              }}
                            >
                              {label('journal.action.cancelRecord')}
                            </button>
                          )}
                        </>
                      )}
                    </td>
                  </tr>
                )
              })}
            </tbody>
          </table>
          {enters && rows.some((row) => nonZero(row.paid)) && <p className="muted">{label('opening.debt.paidNote')}</p>}
        </>
      )}
      {enters &&
        (payer === true ? (
          <p className="muted">{label('refusal.payments.old_debts_vat_payer')}</p>
        ) : opened || rows.length === 0 ? (
          <EnterLines
            kind={DEBTS}
            startDate={startDate}
            currency={currency}
            keys={keys}
            focused={asked}
            onChanged={(said) => {
              setOpened(true)
              onChanged(said)
            }}
          />
        ) : (
          <button
            type="button"
            className="journal-button opening-debt-add"
            onClick={() => {
              setAsked(true)
              setOpened(true)
            }}
          >
            {label('opening.debt.add')}
          </button>
        ))}
      {paying && (
        <PaymentDialog
          debt={paying}
          keys={keys}
          // A lost or refused answer can leave the list old: read it again.
          onClose={() => {
            setPaying(null)
            onChanged(null)
          }}
          onPaid={(payment) => {
            setPaying(null)
            setTaken(payment)
            onChanged(null)
          }}
        />
      )}
      {reversing && (
        <ReverseForm
          title="opening.debt.reverse.title"
          record={{ id: reversing.id, date: reversing.entryDate }}
          undated={{ closed: 'opening.debt.closed' }}
          hint="opening.debt.reverse.hint"
          ledgerNote={false}
          action="journal.action.cancelRecord"
          personalHint="journal.reverse.hintPersonal"
          send={(input, key) => reverseOpeningDebt(reversing.id, input.reason, key)}
          keys={keys}
          onReversed={() => {
            setReversing(null)
            onChanged('opening.debt.reverse.done')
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

/** What the lines are: old debts, or old advances. */
export type EntryKind = {
  /** Starts the key an unsure save is repeated with. */
  name: string
  /** Starts the ids of the fields' errors: both kinds can stand open on one screen. */
  id: string
  words: { group: MessageKey; amount: MessageKey; add: MessageKey; atMost: MessageKey; closed: MessageKey }
  /** A debt may say when it was due. */
  hasDueDate: boolean
  /** The old books may have no number or date for it. */
  documentOptional: boolean
  send: (lines: EntryInput[], key: string) => Promise<unknown>
}
type EntryInput = { customerId: string; amount: string; number?: string; documentDate?: string; dueDate?: string }

const DEBTS: EntryKind = {
  name: 'openingDebts',
  id: 'debt',
  words: {
    group: 'opening.debt.new',
    amount: 'opening.debt.amount',
    add: 'opening.debt.add',
    atMost: 'opening.debt.atMost',
    closed: 'opening.debt.closed',
  },
  hasDueDate: true,
  documentOptional: false,
  // The form sends no line of a debt without its number and date.
  send: (lines, key) => recordOpeningDebts(lines as OpeningDebtInput[], key),
}

type EnterProps = {
  kind: EntryKind
  startDate: string
  currency: string
  keys: ActionKeys
  /** Whether a press asked for the lines: the cursor then goes to them. */
  focused: boolean
  onChanged: (said: MessageKey | null) => void
}

/** Up to 100 old debts or advances, saved all or none. */
export function EnterLines({ kind, startDate, currency, keys, focused, onChanged }: EnterProps) {
  const intl = useIntl()
  const format = useDisplayFormat()
  const failure = useFailureText()
  const lostAnswer = useLostAnswer()
  const refusedLines = useRefusedLines()
  const label = (key: MessageKey) => intl.formatMessage(message(key))
  const next = useRef(1)
  const [lines, setLines] = useState<Line[]>(() => [emptyLine(0)])
  const [refused, setRefused] = useState<Refused[]>([])
  const [summary, setSummary] = useState<Said | null>(null)
  const [busy, setBusy] = useState(false)
  const entry = useRef<HTMLDivElement>(null)
  // Set when the person asks for a line: the cursor goes to the last one once it is drawn.
  const goToLast = useRef(focused)

  useUnsavedChanges(lines.some((line) => !isBlank(line)))
  useLayoutEffect(() => {
    if (!goToLast.current) return
    goToLast.current = false
    entry.current?.querySelector<HTMLInputElement>('tbody tr:last-child input')?.focus()
  }, [lines.length])

  const add = () => {
    if (lines.length >= MOST_LINES) return
    goToLast.current = true
    setLines((current) => [...current, emptyLine(next.current++)])
  }

  /** The browser says nothing about a date typed by half but this. */
  const noteHalfDate = (line: Line, input: HTMLInputElement) => {
    if (input.validity.badInput !== line.halfDate) edit(line.key, { halfDate: input.validity.badInput })
  }

  const lineNumber = (key: number) => lines.findIndex((line) => line.key === key) + 1
  const say = (key: MessageKey, values: Record<string, string | number>) => intl.formatMessage(message(key), values)
  const amountMark = useAmountMark()

  const edit = (key: number, change: Partial<Line>) => {
    setLines((current) => current.map((line) => (line.key === key ? { ...line, ...change } : line)))
    setRefused((current) => current.filter((fault) => fault.key !== key))
  }

  const filled = lines.filter((line) => !isBlank(line))
  const amounts = filled.map((line) => normalizeDecimal(line.amount.trim())).filter((amount) => AMOUNT.test(amount))
  const total = amounts.length > 0 ? addDecimals(amounts) : null

  /** What is wrong on one line, each with what was typed and what is allowed (decision 174). */
  function check(line: Line): LineError[] {
    const found: LineError[] = []
    const wrong = (field: Field, text: string) => found.push({ key: line.key, field, said: { text } })
    const amount = normalizeDecimal(line.amount.trim())
    if (!line.customerId) wrong('customerId', label('opening.debt.customerMissing'))
    if (!line.number.trim() && !kind.documentOptional) wrong('number', label('refusal.payments.opening_debt_number_invalid'))
    // A date typed by half has no value: it must not pass for one left out on purpose.
    const undated = !line.documentDate && (line.halfDate || !kind.documentOptional)
    if (undated || (line.documentDate && (line.documentDate >= startDate || line.documentDate < EARLIEST))) {
      const range = { from: formatDate(EARLIEST, format), to: formatDate(dayBefore(startDate), format) }
      wrong(
        'documentDate',
        line.documentDate
          ? say('opening.debt.documentDateWrong', { ...range, typed: formatDate(line.documentDate, format) })
          : say('opening.debt.documentDateMissing', range),
      )
    }
    if (line.dueDate && line.documentDate && line.dueDate < line.documentDate) {
      const dates = { typed: formatDate(line.dueDate, format), documentDate: formatDate(line.documentDate, format) }
      wrong('dueDate', say('opening.debt.dueDateEarly', dates))
    }
    if (!AMOUNT.test(amount) || !nonZero(amount)) {
      const typed = line.amount.trim().slice(0, 40)
      const said = typed ? say('opening.debt.amountWrong', { typed }) : label('opening.debt.amountInvalid')
      wrong('amount', amountMark(line.amount) ?? said)
    }
    return found
  }

  // With nothing typed, the first line is the one asked about.
  const sending = filled.length > 0 ? filled : lines.slice(0, 1)
  // All of them at once, after a press; each goes when its value is corrected.
  const asked = useAsked(sending.flatMap(check).map((fault) => ({ ...fault, id: `${fault.key}:${fault.field}` })))
  const faults: (Refused & { id: string })[] = [...asked.left, ...refused.map((fault) => ({ ...fault, id: `refused:${fault.key}:${fault.field}` }))]
  const goTo = useGoToField(entry, busy)

  /** The line and whose debt it is: the number on screen, the customer and the old document's number. */
  function where(key: number): string {
    const line = lineNumber(key)
    const { customerLabel, number } = lines[line - 1]
    const name = [customerLabel, number.trim()].filter(Boolean).join(', ')
    return name ? say('opening.debt.lineNamed', { line, name }) : say('opening.debt.line', { line })
  }

  async function save() {
    // The lines are on their way: a second press must not send them again.
    if (busy) return
    setRefused([])
    setSummary(null)
    if (!asked.ask()) {
      const [first] = sending.flatMap(check)
      goTo(first.key, first.field)
      return
    }
    const input: EntryInput[] = sending.map((line) => ({
      customerId: line.customerId,
      ...(line.number.trim() && { number: line.number.trim() }),
      ...(line.documentDate && { documentDate: line.documentDate }),
      amount: normalizeDecimal(line.amount.trim()),
      ...(line.dueDate && { dueDate: line.dueDate }),
    }))
    setBusy(true)
    try {
      await keys.run(`${kind.name}:${JSON.stringify(input)}`, (key) => kind.send(input, key))
      setLines([emptyLine(next.current++)])
      onChanged('form.saved')
    } catch (cause) {
      const lost = lostAnswer(cause, 'lost.checkList')
      // No other date can be chosen for these lines, so the closed period has its own words here.
      const closed = cause instanceof ProblemError && cause.code === 'identity.period_closed'
      const said = lost ?? (closed ? { text: label(kind.words.closed) } : failure(cause))
      // The server names a refused line by its place among the ones sent.
      const named = lost ? [] : refusedLines(cause, said)
      const wrong = named.flatMap(({ index, ...fault }) => (sending[index] ? [{ ...fault, key: sending[index].key }] : []))
      if (wrong.length > 0) {
        setRefused(wrong)
        goTo(wrong[0].key, wrong[0].field)
      } else setSummary(said)
      // It may be recorded after all: the list is read again.
      if (lost) onChanged(null)
    } finally {
      setBusy(false)
    }
  }

  function keyDown(event: KeyboardEvent<HTMLDivElement>) {
    // A key pressed in a selection window belongs to that window.
    const target = event.target as Element
    if (event.key !== 'Enter' || target.closest('[role="dialog"], dialog')) return
    if (event.ctrlKey || event.metaKey) {
      event.preventDefault()
      void save()
    } else if (target.matches('tbody tr:last-child td.amount input')) {
      event.preventDefault()
      add()
    }
  }

  return (
    <div ref={entry} className="document opening-debt-entry" role="group" aria-label={label(kind.words.group)} onKeyDown={keyDown}>
      <RowFaults
        heading={label('opening.debt.notSaved')}
        faults={faults.map((fault) => ({ ...fault, where: where(fault.key), reason: <ProblemText said={fault.said} /> }))}
        onGo={(fault) => goTo(fault.key, fault.field)}
      />
      {summary && (
        <p role="alert" className="field-error">
          <ProblemText said={summary} />
        </p>
      )}
      <fieldset className="form-body" disabled={busy}>
        <table className="document-lines" data-cards aria-label={label(kind.words.group)}>
          <thead>
            <tr>
              <th>{label('form.line.no')}</th>
              <th>{label('form.field.customer')}</th>
              <th>{label('opening.debt.number')}</th>
              <th>{label('opening.debt.documentDate')}</th>
              {kind.hasDueDate && <th>{label('opening.debt.dueDate')}</th>}
              <th className="amount">{label(kind.words.amount)}</th>
              <th>
                <span className="visually-hidden">{label('opening.debt.actions')}</span>
              </th>
            </tr>
          </thead>
          <tbody>
            {lines.map((line, index) => {
              const errorOf = (field: Field) => faults.find((fault) => fault.key === line.key && fault.field === field)
              const errorId = (field: Field) => `${kind.id}-${line.key}-${field}`
              const attributes = (field: Field) =>
                errorOf(field) ? { 'aria-invalid': true, 'aria-describedby': errorId(field) } : {}
              const under = (field: Field) => {
                const error = errorOf(field)
                return (
                  error && (
                    <p id={errorId(field)} className="field-error">
                      <ProblemText said={error.said} />
                    </p>
                  )
                )
              }
              const named = (key: MessageKey) => `${label(key)}, ${index + 1}`
              return (
                <tr key={line.key} data-line={line.key}>
                  <td data-card="index">{index + 1}</td>
                  <td data-card="title" data-label={label('form.field.customer')} data-field="customerId">
                    <ReferenceSelect
                      entity="customer"
                      ariaLabel={named('form.field.customer')}
                      value={line.customerId}
                      label={line.customerLabel}
                      disabled={busy}
                      inputProps={attributes('customerId')}
                      onChange={(customerId, customerLabel) => edit(line.key, { customerId, customerLabel })}
                    />
                    {under('customerId')}
                  </td>
                  <td data-label={label('opening.debt.number')} data-field="number">
                    <input
                      type="text"
                      autoComplete="off"
                      maxLength={64}
                      aria-label={named('opening.debt.number')}
                      value={line.number}
                      {...attributes('number')}
                      onChange={(event) => edit(line.key, { number: event.target.value })}
                    />
                    {under('number')}
                  </td>
                  <td data-label={label('opening.debt.documentDate')} data-field="documentDate">
                    <input
                      type="date"
                      min={EARLIEST}
                      max={dayBefore(startDate)}
                      aria-label={named('opening.debt.documentDate')}
                      value={line.documentDate}
                      {...attributes('documentDate')}
                      onChange={(event) => edit(line.key, { documentDate: event.target.value, halfDate: event.target.validity.badInput })}
                      onKeyUp={(event) => noteHalfDate(line, event.currentTarget)}
                      onBlur={(event) => noteHalfDate(line, event.currentTarget)}
                    />
                    {under('documentDate')}
                  </td>
                  {kind.hasDueDate && (
                    <td data-label={label('opening.debt.dueDate')} data-field="dueDate">
                      <input
                        type="date"
                        min={line.documentDate || EARLIEST}
                        aria-label={named('opening.debt.dueDate')}
                        value={line.dueDate}
                        {...attributes('dueDate')}
                        onChange={(event) => edit(line.key, { dueDate: event.target.value })}
                      />
                      {under('dueDate')}
                    </td>
                  )}
                  <td className="amount" data-label={label(kind.words.amount)} data-field="amount">
                    <DecimalInput
                      money="listed"
                      label={named(kind.words.amount)}
                      value={line.amount}
                      invalid={errorOf('amount') !== undefined}
                      describedBy={errorOf('amount') && errorId('amount')}
                      show={(wire) => showTyped(wire, format)}
                      onChange={(amount) => edit(line.key, { amount })}
                    />
                    {under('amount')}
                  </td>
                  <td>
                    <button
                      type="button"
                      className="journal-button"
                      aria-label={intl.formatMessage(message('opening.debt.remove'), { line: String(index + 1) })}
                      disabled={lines.length === 1}
                      onClick={() => {
                        setLines((current) => current.filter((other) => other.key !== line.key))
                        setRefused([])
                        setSummary(null)
                      }}
                    >
                      ×
                    </button>
                  </td>
                </tr>
              )
            })}
          </tbody>
        </table>
        <div className="opening-debt-actions">
          <button
            type="button"
            className="journal-button"
            disabled={lines.length >= MOST_LINES}
            onClick={add}
          >
            {label(kind.words.add)}
          </button>
          <span className="muted">
            {intl.formatMessage(message('opening.debt.count'), { count: String(lines.length), most: String(MOST_LINES) })}
          </span>
          {lines.length >= MOST_LINES && (
            <span className="muted">{intl.formatMessage(message(kind.words.atMost), { most: String(MOST_LINES) })}</span>
          )}
          <span className="muted opening-debt-all">{label('opening.debt.allOrNone')}</span>
          {/* On a phone the button is pinned to the foot of the screen once it shows a sum. */}
          <button
            type="button"
            className="journal-button primary opening-debt-save"
            data-bar={total !== null || undefined}
            onClick={() => void save()}
          >
            {label('form.action.save')}
            {total !== null && (
              <>
                : <MoneyText amount={total} currency={currency} />
              </>
            )}
            <kbd aria-hidden="true">Ctrl+Enter</kbd>
          </button>
        </div>
      </fieldset>
    </div>
  )
}
