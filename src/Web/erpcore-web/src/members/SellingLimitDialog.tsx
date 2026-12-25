import { useEffect, useId, useState, type FormEvent, type KeyboardEvent } from 'react'
import { useIntl } from 'react-intl'
import { LeaveDialog } from '../components/LeaveDialog'
import { isSaveKey } from '../components/shellKeys'
import { DocumentDialog } from '../documents/DocumentDialog'
import { useDisplayFormat } from '../i18n/displayFormat'
import { formatMoney, trimZeros } from '../i18n/format'
import { message, type MessageKey } from '../i18n/locale'
import { getJson, type PriceList } from '../journal/api'
import { normalizeDecimal } from '../metadata/fields'
import { useUnsavedChanges } from '../unsaved'
import { getSellingLimit, type LimitInput, type Member, type SellingLimit } from './api'

/** The two refusals that belong to a field of the dialog; every other one is said on the page. */
export type LimitRefusal = 'identity.max_discount_invalid' | 'identity.price_list_not_found'

const PERCENT = /^\d{1,3}([.,]\d{1,2})?$/

/** A typed percent as sent: the point, no idle zeros, empty as 0; null when it is not 0 to 100 with at most two decimals. */
function percentOf(typed: string): string | null {
  const value = typed.trim() || '0'
  if (!PERCENT.test(value)) return null
  const wire = trimZeros(normalizeDecimal(value))
  return Number(wire) <= 100 ? wire : null
}

/** The lowest price of a product priced 100.00 under this discount, worked in hundredths so that nothing is rounded. */
function exampleFloor(percent: string): string {
  const [whole, fraction = ''] = percent.split('.')
  const floor = 10000 - (Number(whole) * 100 + Number(fraction.padEnd(2, '0')))
  return `${Math.floor(floor / 100)}.${String(floor % 100).padStart(2, '0')}`
}

type Choice = { limited: boolean; priceListId: string; discount: string }

const choiceOf = (stored: SellingLimit, decimalSeparator: string): Choice => ({
  limited: stored.limited,
  priceListId: stored.priceListId ?? '',
  discount: stored.limited ? trimZeros(stored.maxDiscountPercent).replace('.', decimalSeparator) : '',
})

/** What a choice sends: null is no limit, and a percent that is not one is kept as typed, so that Save can say so. */
const inputOf = (choice: Choice): LimitInput | null =>
  choice.limited
    ? { priceListId: choice.priceListId || null, maxDiscountPercent: percentOf(choice.discount) ?? choice.discount }
    : null

/**
 * The selling limit of one member (ERPCO-687): a price list and the largest discount from it. Saving replaces the limit,
 * "No limit" removes it. The list of members does not carry it, so it is read when the dialog opens.
 */
export function SellingLimitDialog({
  member,
  overrides,
  readOnly,
  onSave,
  onClose,
}: {
  member: Member
  /** The member's role may sell below a limit. */
  overrides: boolean
  readOnly: boolean
  onSave: (limit: LimitInput | null) => Promise<LimitRefusal | null>
  onClose: () => void
}) {
  const intl = useIntl()
  const format = useDisplayFormat()
  const id = useId()
  const [stored, setStored] = useState<SellingLimit | null>(null)
  const [lists, setLists] = useState<PriceList[]>([])
  const [failed, setFailed] = useState(false)
  const [version, setVersion] = useState(0)
  const [choice, setChoice] = useState<Choice | null>(null)
  const [refusal, setRefusal] = useState<LimitRefusal | null>(null)
  const [saving, setSaving] = useState(false)
  const [leaving, setLeaving] = useState(false)
  const separator = format.number.decimal

  useEffect(() => {
    const abort = new AbortController()
    Promise.all([
      getSellingLimit(member.membershipId, abort.signal),
      getJson<PriceList[]>('/api/catalog/price-lists', abort.signal),
    ]).then(
      ([limit, all]) => {
        if (abort.signal.aborted) return
        setStored(limit)
        setLists(all)
        setFailed(false)
        // A second read, after a refused list, keeps what has been typed.
        setChoice((current) => current ?? choiceOf(limit, separator))
      },
      () => {
        if (!abort.signal.aborted) setFailed(true)
      },
    )
    return () => abort.abort()
  }, [member.membershipId, version, separator])

  const text = (key: MessageKey, values?: Record<string, string>) => intl.formatMessage(message(key), values)

  const offered = lists.filter((list) => list.standardKind !== 'cost')
  const standard = offered.find((list) => list.isDefault)
  const percent = choice ? percentOf(choice.discount) : null
  // The stored list is gone: the host applies the default one until another is chosen.
  const missing = !!choice && choice.priceListId !== '' && !offered.some((list) => list.id === choice.priceListId)
  const changed =
    !!choice && !!stored && JSON.stringify(inputOf(choice)) !== JSON.stringify(inputOf(choiceOf(stored, separator)))
  const ready = !readOnly && changed && !saving && !(choice.limited && missing)
  useUnsavedChanges(!readOnly && changed)

  const close = () => (changed && !readOnly ? setLeaving(true) : onClose())

  function change(next: Partial<Choice>) {
    setRefusal(null)
    setChoice((current) => current && { ...current, ...next })
  }

  async function save(event: FormEvent) {
    event.preventDefault()
    if (!ready || !choice) return
    if (choice.limited && percent === null) {
      setRefusal('identity.max_discount_invalid')
      return
    }
    setSaving(true)
    const refused = await onSave(inputOf(choice))
    // Nothing came back: the page has closed the dialog.
    if (refused === null) return
    setSaving(false)
    setRefusal(refused)
    if (refused === 'identity.price_list_not_found') setVersion((current) => current + 1)
  }

  function onKey(event: KeyboardEvent<HTMLFormElement>) {
    if (!isSaveKey(event.nativeEvent)) return
    event.preventDefault()
    if (ready && !event.repeat) event.currentTarget.requestSubmit()
  }

  const radio = (limited: boolean, title: MessageKey, note: MessageKey) => (
    <label className="member-scope-choice">
      <input
        type="radio"
        name={id}
        disabled={readOnly}
        checked={choice?.limited === limited}
        onChange={() => change({ limited })}
      />
      <span>
        <strong>{text(title)}</strong> <small className="muted">{text(note)}</small>
      </span>
    </label>
  )

  const money = (amount: string) => formatMoney(amount, standard?.currency ?? '', format)
  const badDiscount = refusal === 'identity.max_discount_invalid'
  const badList = refusal === 'identity.price_list_not_found'

  return (
    <>
      <DocumentDialog title={text('members.limit.dialog', { email: member.email })} onClose={close}>
        <form noValidate onSubmit={(event) => void save(event)} onKeyDown={onKey}>
          {!choice && !failed && (
            <p className="muted" role="status">
              {text('members.limit.loading')}
            </p>
          )}
          {failed && (
            <p role="alert" className="error">
              <span>{text('members.limit.loadFailed')}</span>
              <button
                type="button"
                className="inline-action"
                onClick={() => {
                  setFailed(false)
                  setVersion((current) => current + 1)
                }}
              >
                {text('journal.retry')}
              </button>
            </p>
          )}

          {choice && !failed && (
            <fieldset className="member-scope">
              <legend className="visually-hidden">{text('members.limit.title')}</legend>
              {radio(false, 'members.limit.none', 'members.limit.none.note')}
              {radio(true, 'members.limit.on', 'members.limit.on.note')}

              {choice.limited && (
                <>
                  <div className="member-limit-fields">
                    <label>
                      {text('members.limit.priceList')}
                      <select
                        value={choice.priceListId}
                        disabled={readOnly}
                        aria-label={text('members.limit.priceList')}
                        aria-invalid={missing || badList || undefined}
                        aria-describedby={missing || badList ? `${id}-list` : undefined}
                        onChange={(event) => change({ priceListId: event.target.value })}
                      >
                        <option value="">
                          {text('members.limit.priceList.default', { name: standard?.name ?? '—' })}
                        </option>
                        {missing && (
                          <option value={choice.priceListId}>{text('members.limit.priceList.missing')}</option>
                        )}
                        {offered.map((list) => (
                          <option key={list.id} value={list.id}>
                            {list.name}
                          </option>
                        ))}
                      </select>
                      {(missing || badList) && (
                        <small id={`${id}-list`} className="error" role="alert">
                          {text(badList ? 'members.limit.gone' : 'members.limit.priceList.missing.note')}
                        </small>
                      )}
                    </label>
                    <label>
                      {text('members.limit.discount')}
                      <input
                        type="text"
                        inputMode="decimal"
                        value={choice.discount}
                        disabled={readOnly}
                        aria-label={text('members.limit.discount')}
                        aria-invalid={badDiscount || undefined}
                        aria-describedby={`${id}-discount`}
                        onChange={(event) => change({ discount: event.target.value })}
                      />
                      <small
                        id={`${id}-discount`}
                        className={badDiscount ? 'error' : 'muted'}
                        role={badDiscount ? 'alert' : undefined}
                      >
                        {text(badDiscount ? 'members.limit.discount.invalid' : 'members.limit.discount.hint')}
                      </small>
                    </label>
                  </div>
                  {percent !== null && (
                    <p>
                      <strong>
                        {text('members.limit.example', { price: money('100.00'), floor: money(exampleFloor(percent)) })}
                      </strong>
                    </p>
                  )}
                  <ul className="member-limit-rules muted">
                    <li>{text('members.limit.where')}</li>
                    <li>{text('members.limit.today')}</li>
                    <li>{text('members.limit.noPrice')}</li>
                    <li>{text('members.limit.admin')}</li>
                  </ul>
                  {overrides && (
                    <p role="note" className="dialog-note">
                      {text('members.limit.override')}
                    </p>
                  )}
                </>
              )}

              {!choice.limited && stored?.limited && (
                <p role="note" className="dialog-note">
                  {text('members.limit.remove.note')}
                </p>
              )}
            </fieldset>
          )}

          {readOnly && <p className="muted">{text('members.limit.readOnly')}</p>}

          <div className="modal-actions">
            {!readOnly && (
              <button type="submit" className="journal-button primary" disabled={!ready} aria-keyshortcuts="Control+S">
                {text('members.roles.save')}
                <kbd aria-hidden="true">Ctrl+S</kbd>
              </button>
            )}
            <button type="button" className="journal-button" onClick={close}>
              {text(readOnly ? 'members.limit.close' : 'members.cancel')}
              <kbd aria-hidden="true">Esc</kbd>
            </button>
          </div>
        </form>
      </DocumentDialog>
      {leaving && <LeaveDialog onLeave={onClose} onStay={() => setLeaving(false)} />}
    </>
  )
}
