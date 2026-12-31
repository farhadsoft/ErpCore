import { useEffect, useId, useState, type FormEvent } from 'react'
import { useIntl } from 'react-intl'
import { useAuth } from '../auth/AuthProvider'
import { isLimited, ownWarehouses } from '../auth/session'
import { ProblemText } from '../components/ProblemText'
import { DecimalInput } from '../documents/DecimalInput'
import { DocumentDialog } from '../documents/DocumentDialog'
import { showTyped } from '../documents/draft'
import { useFailureText } from '../documents/useFailureText'
import { useLostAnswer } from '../documents/useLostAnswer'
import { MoneyText, useDisplayFormat } from '../i18n/displayFormat'
import { formatDate, formatMoney } from '../i18n/format'
import { message, type MessageKey } from '../i18n/locale'
import { inSentence, type Said } from '../i18n/useProblemTitle'
import { normalizeDecimal } from '../metadata/fields'
import type { ActionKeys } from '../sales/actionKeys'
import { listWarehouses, type WarehouseName } from '../sales/api'
import { useCompanyToday, useOwnDayOnly } from '../today'
import { createTransfer, type MoveMethod, type Till, type Transfer, type TransferInput } from './api'
import { placeName } from './moveText'
import { AMOUNT, TillAfter, opposite } from './TillAfter'
import { missingMoney } from '../documents/missingMoney'

/** A place money is taken from or put into: the bank, a shop's till, or the cash recorded without a shop. */
type Place = { value: string; method: MoveMethod; warehouseId: string | null; name: string | null; noShop?: true }

const BANK: Place = { value: 'bank', method: 'bank', warehouseId: null, name: null }
const cash = (warehouseId: string | null, name: string | null, noShop?: true): Place => ({
  value: `cash:${warehouseId ?? ''}`,
  method: 'cash',
  warehouseId,
  name,
  noShop,
})

/**
 * Where money can come from and where it can go. A closed shop and the cash of no shop only give; a member limited to some shops
 * gives from an own till to any till, and the bank is not theirs.
 */
function places(tills: readonly Till[], warehouses: readonly WarehouseName[], limited: boolean, own: readonly WarehouseName[]) {
  const open = (list: readonly WarehouseName[]) => list.filter((warehouse) => warehouse.isActive !== false)
  // A company without warehouses has one till, of no shop, and nothing to name.
  const single = warehouses.length === 0
  const closed = tills.filter((till) => till.warehouseId !== null && !till.active)
  const from = [
    ...(single ? [cash(null, null)] : open(own).map((warehouse) => cash(warehouse.id, warehouse.name))),
    ...closed.map((till) => cash(till.warehouseId, till.name)),
    ...(!single && !limited && tills.some((till) => till.warehouseId === null) ? [cash(null, null, true)] : []),
    ...(limited ? [] : [BANK]),
  ]
  const to = [
    ...(single ? [cash(null, null)] : open(warehouses).map((warehouse) => cash(warehouse.id, warehouse.name))),
    ...(limited ? [] : [BANK]),
  ]
  return { from, to }
}

type Props = {
  /** The till on screen: the window starts there. `undefined` for all of them together. */
  tillId?: string | null
  /** The tills and what they hold; empty while they are read again. */
  tills: readonly Till[]
  currency: string
  /** The screen's keys: a move repeated after a lost answer must reuse its key, also after the window was closed. */
  keys: ActionKeys
  /** The tills may have changed: after a save and after a lost answer. */
  onChanged: () => void
  onClose: () => void
}

/** Moves money from one till to another, or between a till and the bank, and shows what each till will hold. */
export function MoveMoneyDialog({ tillId, tills, currency, keys, onChanged, onClose }: Props) {
  const intl = useIntl()
  const format = useDisplayFormat()
  const reason = useFailureText()
  const lostAnswer = useLostAnswer()
  const { user } = useAuth()
  const ids = useId()
  const [warehouses, setWarehouses] = useState<readonly WarehouseName[] | null>(null)
  // Null until the user picks: until then the place follows what the window was opened from.
  const [fromChosen, setFrom] = useState<string | null>(null)
  const [toChosen, setTo] = useState<string | null>(null)
  const [amount, setAmount] = useState('')
  const [date, setDate] = useState('')
  const ownDay = useOwnDayOnly(useCompanyToday((today) => setDate((typed) => typed || today)))
  const [comment, setComment] = useState('')
  const [error, setError] = useState<Said | null>(null)
  const [busy, setBusy] = useState(false)
  const [recorded, setRecorded] = useState<Transfer | null>(null)
  // The last read of the tills, kept while the next one is on its way.
  const [known, setKnown] = useState(tills)
  if (tills.length > 0 && tills !== known) setKnown(tills)

  const label = (key: MessageKey) => intl.formatMessage(message(key))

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

  const offered = warehouses
    ? places(known, warehouses, isLimited(user), ownWarehouses(user, warehouses))
    : { from: [], to: [] }
  const startsAt = tillId === undefined ? undefined : offered.from.find((place) => place.method === 'cash' && place.warehouseId === tillId)
  const from = offered.from.find((place) => place.value === fromChosen) ?? startsAt ?? offered.from.at(0)
  // Cash goes to the bank more often than anywhere else; the bank's money goes to a till.
  const usual = from?.method === 'cash' ? offered.to.find((place) => place.method === 'bank') : undefined
  const to =
    offered.to.find((place) => place.value === toChosen) ?? usual ?? offered.to.find((place) => place.value !== from?.value)

  const wire = normalizeDecimal(amount.trim())
  const typed = AMOUNT.test(wire) ? wire : null
  // After a lost answer the balances are read again and may hold this very move: no "after" until the form says something else.
  const said = JSON.stringify([from?.value, to?.value, wire, date, comment.trim()])
  const [lost, setLost] = useState<string | null>(null)
  const placeText = (place: Place) => placeName(intl, place.method, place.warehouseId, place.name, place.noShop)

  async function save(event: FormEvent) {
    event.preventDefault()
    // The money is on its way: a second Enter must not record it again.
    if (busy || !from || !to) return
    if (!wire || !date) {
      missingMoney(event.currentTarget as HTMLFormElement, !wire, !date)
      setError({ text: label(date ? 'move.incomplete.amount' : wire ? 'move.incomplete.date' : 'move.incomplete') })
      return
    }
    if (from.value === to.value) {
      setError({ text: label('refusal.payments.transfer_same_place') })
      return
    }
    const input: TransferInput = {
      date,
      fromMethod: from.method,
      toMethod: to.method,
      amount: wire,
      ...(from.warehouseId && { fromWarehouseId: from.warehouseId }),
      ...(from.noShop && { fromNoShop: true }),
      ...(to.warehouseId && { toWarehouseId: to.warehouseId }),
      ...(comment.trim() && { comment: comment.trim() }),
    }
    setError(null)
    setBusy(true)
    try {
      setRecorded(await keys.run(`transfer:${JSON.stringify(input)}`, (key) => createTransfer(input, key)))
      onChanged()
    } catch (cause) {
      const unknown = lostAnswer(cause, 'lost.checkList')
      if (unknown) {
        setLost(said)
        onChanged()
      }
      setError(unknown ?? inSentence(reason(cause), (said) => intl.formatMessage(message('move.failed'), { reason: said })))
    } finally {
      setBusy(false)
    }
  }

  if (recorded) {
    const route = [
      placeName(intl, recorded.fromMethod, recorded.fromWarehouseId, recorded.fromWarehouseName),
      placeName(intl, recorded.toMethod, recorded.toWarehouseId, recorded.toWarehouseName),
    ].join(' → ')
    return (
      <DocumentDialog title={label('move.title')} onClose={onClose}>
        <div className="expense-recorded">
          <p role="status">
            <span aria-hidden="true">✓ </span>
            {label('move.recorded')}
          </p>
          <strong>
            <MoneyText amount={recorded.amount} currency={recorded.currency} />
          </strong>
          <p className="muted">{[recorded.number, route, formatDate(recorded.date, format)].join(' · ')}</p>
        </div>
        <div className="modal-actions">
          <button type="button" className="journal-button primary" autoFocus onClick={onClose}>
            {label('expense.close')}
          </button>
        </div>
      </DocumentDialog>
    )
  }

  /** The tills the move touches, each with what it holds and what it would hold. */
  const sides = [
    { place: from, change: typed && opposite(typed) },
    { place: to, change: typed },
  ].flatMap(({ place, change }) => {
    const till = place?.method === 'cash' ? known.find((row) => row.warehouseId === place.warehouseId) : undefined
    // Two times the same till is refused: nothing to show twice.
    return place && till ? [{ place, till, change: from?.value === to?.value || lost === said ? null : change }] : []
  })

  const picker = (name: MessageKey, list: readonly Place[], value: string | undefined, choose: (value: string) => void) => (
    <label>
      {label(name)}
      <select
        value={value ?? ''}
        onChange={(event) => {
          choose(event.target.value)
          setError(null)
        }}
      >
        {list.map((place) => (
          <option key={place.value} value={place.value}>
            {placeText(place)}
          </option>
        ))}
      </select>
    </label>
  )

  return (
    <DocumentDialog title={label('move.title')} onClose={onClose}>
      <form noValidate onSubmit={(event) => void save(event)}>
        <div className="dialog-fields">
          {picker('move.from', offered.from, from?.value, setFrom)}
          {picker('move.to', offered.to, to?.value, setTo)}
          <label>
            {label('payment.amount')}
            <DecimalInput label={label('payment.amount')} value={amount} show={(text) => showTyped(text, format)} onChange={setAmount} />
          </label>
          <label>
            {label('payment.date')}
            <input type="date" {...ownDay} value={date} onChange={(event) => setDate(event.target.value)} />
          </label>
          <label>
            {label('form.field.comment')}
            <input
              type="text"
              autoComplete="off"
              maxLength={500}
              value={comment}
              aria-describedby={`${ids}comment`}
              onChange={(event) => setComment(event.target.value)}
            />
          </label>
          <p id={`${ids}comment`} className="dialog-note">
            {label('form.field.comment.hint')}
          </p>
        </div>
        {sides.map(({ place, till, change }) => (
          <TillAfter key={place.value} name={placeText(place)} balance={till.balance} change={change} currency={currency} />
        ))}
        {error && (
          <p role="alert" className="error">
            <ProblemText said={error} />
          </p>
        )}
        <div className="modal-actions">
          <span className="dialog-hint">
            <kbd>Tab</kbd> {label('dialog.tabHint')}
          </span>
          <button type="submit" className="journal-button primary" disabled={busy || !from || !to}>
            {typed ? intl.formatMessage(message('move.save'), { amount: formatMoney(typed, currency, format) }) : label('move.action')}
            <kbd aria-hidden="true">Enter</kbd>
          </button>
          <button type="button" className="journal-button" onClick={onClose}>
            {label('journal.confirm.cancel')}
            <kbd aria-hidden="true">Esc</kbd>
          </button>
        </div>
      </form>
    </DocumentDialog>
  )
}
