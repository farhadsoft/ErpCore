import { useEffect, useId, useRef, useState, type FormEvent } from 'react'
import { useIntl } from 'react-intl'
import { listMembers } from '../audit/api'
import { useAuth } from '../auth/AuthProvider'
import { can } from '../auth/session'
import { ProblemText } from '../components/ProblemText'
import { LoadError, Skeleton } from '../components/states'
import { useBackCloses } from '../components/useBackCloses'
import { DecimalInput } from '../documents/DecimalInput'
import { showTyped } from '../documents/draft'
import { useFailureText } from '../documents/useFailureText'
import { useLostAnswer } from '../documents/useLostAnswer'
import { MoneyText, useDisplayFormat } from '../i18n/displayFormat'
import { formatDate, formatDateTime, formatMoney, formatMoneyParts } from '../i18n/format'
import { message, type MessageKey } from '../i18n/locale'
import { inSentence, type Said } from '../i18n/useProblemTitle'
import { useGrowingList } from '../journal/useJournal'
import { useRead } from '../ledger/useRead'
import { amountWire } from '../components/amountMark'
import { ActionKeys } from '../sales/actionKeys'
import { useCompanyToday } from '../today'
import { countTill, giveCountReason, listTillCounts, listTills, type OwnerMoney, type TillCountRow } from './api'
import { OwnerMoneyDialog } from './OwnerMoneyDialog'
import { AMOUNT, opposite } from './TillAfter'

/** The till that is counted. `warehouseId` and `name` are null in a company without warehouses. */
export type CountedTill = { warehouseId: string | null; name: string | null; currency: string }

type Props = {
  till: CountedTill
  /** The button that leaves the counts for the screen the count was started from. */
  backLabel: 'tillCount.backToDay' | 'tillCount.backToTills'
  onClose: () => void
}

const isZero = (amount: string) => /^-?0+(\.0+)?$/.test(amount)

/**
 * The program has the till below zero: what was counted above it is not a surplus, it is money whose coming in was never recorded,
 * or a wrong entry (decision 222).
 */
const unrecorded = (row: TillCountRow) => row.expected.startsWith('-') && !isZero(row.expected)

/** The owner's money from a count: the till is read for the window, which then starts where the count was made. */
function CountOwnerMoney({
  till,
  amount,
  keys,
  onRecorded,
  onClose,
}: {
  till: CountedTill
  amount: string
  keys: ActionKeys
  onRecorded: (record: OwnerMoney) => void
  onClose: () => void
}) {
  const tills = useRead('tills', listTills)
  // The window takes a history entry of its own: the phone's Back closes it, not the count under it.
  const close = useBackCloses(onClose)
  return (
    <OwnerMoneyDialog
      tillId={till.warehouseId}
      tills={tills.data?.rows ?? []}
      currency={till.currency}
      keys={keys}
      onChanged={tills.retry}
      onClose={close}
      lacking={{
        amount,
        words: 'ownerMoney.unrecorded',
        // Gives the window's history entry back; the window itself goes at once, so a second Enter finds nothing to save.
        onRecorded: (record) => {
          close()
          onRecorded(record)
        },
      }}
    />
  )
}

/**
 * Counting the cash of one till (decision 208). The counted sum is typed first: the program's figure and the difference show only
 * after "Compare", which saves the count. A count is never changed; counting again makes a new row.
 */
export function TillCount({ till, backLabel, onClose }: Props) {
  const close = useBackCloses(onClose)
  // Which count of this screen is on: "Count again" starts an empty one.
  const [round, setRound] = useState(0)
  const [keys] = useState(() => new ActionKeys())

  return <Count key={round} till={till} keys={keys} backLabel={backLabel} onClose={close} onAgain={() => setRound(round + 1)} />
}

function Count({ till, keys, backLabel, onClose, onAgain }: Props & { keys: ActionKeys; onAgain: () => void }) {
  const intl = useIntl()
  const format = useDisplayFormat()
  const reasonOf = useFailureText()
  const lostAnswer = useLostAnswer()
  const ids = useId()
  const { user } = useAuth()
  const today = useCompanyToday()
  const [typed, setTyped] = useState('')
  const [why, setWhy] = useState('')
  const [counted, setCounted] = useState<TillCountRow | null>(null)
  // The count is saved and nothing is left to say about it.
  const [listed, setListed] = useState(false)
  // The owner's money, recorded from a count of a till the program has below zero.
  const [adding, setAdding] = useState(false)
  const [added, setAdded] = useState<OwnerMoney | null>(null)
  const [error, setError] = useState<Said | null>(null)
  const [busy, setBusy] = useState(false)
  const reasonBox = useRef<HTMLInputElement>(null)
  // After the owner's window has closed, not before: a closing window would take the focus back.
  useEffect(() => {
    if (added) reasonBox.current?.focus()
  }, [added])
  const label = (key: MessageKey) => intl.formatMessage(message(key))
  // Every message names the till and the day (decision 174).
  const shop = { hasShop: till.name ? 'yes' : 'no', shop: till.name ?? '' }
  const date = counted?.date ?? today
  const place = [till.name, date && formatDate(date, format)].filter(Boolean).join(' · ')
  const currencySign =
    formatMoneyParts('0', till.currency, format).parts.find((part) => part.type === 'currency')?.value ?? till.currency

  async function send(action: string, call: (key: string) => Promise<TillCountRow>, done: (row: TillCountRow) => void) {
    setError(null)
    setBusy(true)
    try {
      done(await keys.run(action, call))
    } catch (cause) {
      const unknown = lostAnswer(cause, 'tillCount.lost')
      setError(
        unknown ??
          inSentence(reasonOf(cause), (said) =>
            intl.formatMessage(message('tillCount.failed'), { place, reason: said }),
          ),
      )
    } finally {
      setBusy(false)
    }
  }

  function compare(event: FormEvent) {
    event.preventDefault()
    if (busy) return
    const wire = amountWire(typed)
    if (!wire) return setError({ text: intl.formatMessage(message('tillCount.error.missing'), shop) })
    if (!AMOUNT.test(wire) || /\.\d\d\d*[1-9]/.test(wire)) {
      return setError({ text: intl.formatMessage(message('tillCount.error.format'), shop) })
    }
    const input = { ...(till.warehouseId && { warehouseId: till.warehouseId }), counted: wire }
    void send(`till-count:${JSON.stringify(input)}`, (key) => countTill(input, key), setCounted)
  }

  function saveReason(event: FormEvent) {
    event.preventDefault()
    if (busy || !counted) return
    const reason = why.trim()
    if (!reason) return setError({ text: intl.formatMessage(message('tillCount.error.reason'), { place }) })
    void send(
      `till-count-reason:${counted.id}:${reason}`,
      (key) => giveCountReason(counted.id, reason, key),
      () => setListed(true),
    )
  }

  const failure = error && (
    <p role="alert" className="error">
      <ProblemText said={error} />
    </p>
  )
  const closeButton = (
    <button type="button" className="journal-button" onClick={onClose}>
      {label('expense.close')}
    </button>
  )

  if (listed) {
    return (
      <Counts till={till} saved onAgain={onAgain} onClose={onClose} backLabel={backLabel} />
    )
  }

  if (!counted) {
    return (
      <form className="till-count" noValidate onSubmit={compare}>
        <h2>{label('tillCount.title')}</h2>
        <p className="till-count-place">{place}</p>
        <label className="till-count-field">
          {intl.formatMessage(message('tillCount.counted'), { currency: currencySign })}
          <DecimalInput
            money
            autoFocus
            label={intl.formatMessage(message('tillCount.counted'), { currency: currencySign })}
            describedBy={`${ids}hint`}
            value={typed}
            show={(text) => showTyped(text, format)}
            onChange={(value) => {
              setTyped(value)
              setError(null)
            }}
          />
        </label>
        <p id={`${ids}hint`} className="till-count-note">
          {label('tillCount.hint')}
        </p>
        {failure}
        <div className="till-count-bar">
          <button type="submit" className="journal-button primary" disabled={busy}>
            {label('tillCount.compare')}
          </button>
          {closeButton}
        </div>
      </form>
    )
  }

  const difference = counted.difference
  const short = difference.startsWith('-') && !isZero(difference)
  const matched = isZero(difference)
  const below = unrecorded(counted)
  const canRecord = can(user, 'payments.out')

  return (
    <>
      <form className="till-count" noValidate onSubmit={saveReason}>
        <h2>{label('tillCount.title')}</h2>
        <p className="till-count-place">{place}</p>
        <dl className="till-count-figures">
          <div>
            <dt>{label('tillCount.sum')}</dt>
            <dd>
              <MoneyText amount={counted.counted} currency={counted.currency} />
            </dd>
          </div>
          <div>
            <dt>{label('tillCount.expected')}</dt>
            <dd>
              <MoneyText amount={counted.expected} currency={counted.currency} />
            </dd>
          </div>
        </dl>
        <p role="status" className={matched ? 'till-count-result' : `till-count-result ${below ? 'unrecorded' : 'differs'}`}>
          <span>
            {label(matched ? 'tillCount.matched' : below ? 'tillCount.unrecorded' : short ? 'tillCount.short' : 'tillCount.over')}
          </span>
          {!matched && (
            <strong>
              <MoneyText amount={short ? opposite(difference) : difference} currency={counted.currency} />
            </strong>
          )}
        </p>
        {below && (
          <>
            <p>
              {label('tillCount.belowZero')}
              {!canRecord && ` ${label('tillCount.belowZero.tell')}`}
            </p>
            {added ? (
              <p role="status" className="till-count-done">
                <span aria-hidden="true">✓ </span>
                {intl.formatMessage(message('tillCount.ownerRecorded'), {
                  amount: formatMoney(added.amount, added.currency, format),
                })}
              </p>
            ) : (
              canRecord && (
                <div>
                  <button type="button" className="journal-button" onClick={() => setAdding(true)}>
                    {label('supplierPayments.pay.ask.owner')}
                  </button>
                </div>
              )
            )}
          </>
        )}
        {!matched && (
          <label className="till-count-field">
            {label('tillCount.reason')}
            <input
              type="text"
              ref={reasonBox}
              autoFocus
              required
              autoComplete="off"
              maxLength={500}
              value={why}
              onChange={(event) => {
                setWhy(event.target.value)
                setError(null)
              }}
            />
          </label>
        )}
        <p className="till-count-note">{label('tillCount.saved.hint')}</p>
        <p className="till-count-note">{label('tillCount.notMoney')}</p>
        {failure}
        <div className="till-count-bar">
          {matched ? (
            <button type="button" className="journal-button primary" autoFocus onClick={() => setListed(true)}>
              {label('tillCount.list')}
            </button>
          ) : (
            <button type="submit" className="journal-button primary" disabled={busy}>
              {label('tillCount.saveReason')}
            </button>
          )}
          {/* A reason the server refused must not hold the person on this screen. */}
          {error && closeButton}
        </div>
      </form>
      {/* Beside the form, not in it: the window has a form of its own, and its submit must not reach this one. */}
      {adding && (
        <CountOwnerMoney
          till={till}
          amount={difference}
          keys={keys}
          onClose={() => setAdding(false)}
          onRecorded={(record) => {
            setAdded(record)
            setAdding(false)
          }}
        />
      )}
    </>
  )
}

/** The members' names for the list. A name that cannot be read shows as "—". */
function useNames() {
  const [names, setNames] = useState<ReadonlyMap<string, string>>(new Map())
  useEffect(() => {
    const abort = new AbortController()
    listMembers(abort.signal)
      .then((members) => setNames(new Map(members.map((member) => [member.userId, member.email]))))
      .catch(() => undefined)
    return () => abort.abort()
  }, [])
  return names
}

/** The counts of a till, newest first: the sum, the difference with its reason, who and when. */
function Counts({ till, saved, onAgain, onClose, backLabel }: Props & { saved: boolean; onAgain: () => void }) {
  const intl = useIntl()
  const format = useDisplayFormat()
  const { user } = useAuth()
  const names = useNames()
  const label = (key: MessageKey) => intl.formatMessage(message(key))
  const counts = useGrowingList<TillCountRow>(
    `till-counts:${till.warehouseId}`,
    (cursor, signal) => listTillCounts(till.warehouseId, cursor, signal),
    'journal.forbidden',
  )
  const who = (createdBy: string) =>
    createdBy === user?.userId ? label('journal.recordedByYou') : (names.get(createdBy) ?? label('sales.missing'))

  return (
    <div className="till-count" aria-busy={counts.loading}>
      <h2>{label('tillCount.list')}</h2>
      {saved && (
        <p role="status" className="till-count-done">
          <span aria-hidden="true">✓ </span>
          {label('tillCount.done')}
        </p>
      )}
      {till.name && <p className="till-count-place">{till.name}</p>}
      {counts.loading && <Skeleton />}
      {counts.error && <LoadError text={counts.error} onRetry={counts.reload} />}
      {counts.rows.length > 0 && (
        <ul className="till-count-rows" aria-label={label('tillCount.list')}>
          {counts.rows.map((row) => {
            const short = row.difference.startsWith('-')
            const matched = isZero(row.difference)
            const name = unrecorded(row) ? 'tillCount.unrecorded' : short ? 'tillCount.short' : 'tillCount.over'
            return (
              <li key={row.id}>
                <span>
                  <strong>
                    <MoneyText amount={row.counted} currency={row.currency} />
                  </strong>
                  <small>
                    {formatDateTime(row.createdAt, format)} · {who(row.createdBy)}
                  </small>
                </span>
                <span>
                  {matched ? (
                    label('tillCount.matched')
                  ) : (
                    <>
                      <span>
                        {label(name)}{' '}
                        <MoneyText amount={short ? opposite(row.difference) : row.difference} currency={row.currency} />
                      </span>
                      <small>{row.reason ?? label('tillCount.noReason')}</small>
                    </>
                  )}
                </span>
              </li>
            )
          })}
        </ul>
      )}
      {counts.hasMore && (
        <button type="button" className="journal-button" disabled={counts.loading} onClick={counts.loadMore}>
          {label('sales.list.more')}
        </button>
      )}
      <div className="till-count-bar">
        <button type="button" className="journal-button primary" autoFocus onClick={onClose}>
          {label(backLabel)}
        </button>
        <button type="button" className="journal-button" onClick={onAgain}>
          {label('tillCount.again')}
        </button>
      </div>
    </div>
  )
}
