import { useEffect, useId, useState } from 'react'
import { useIntl } from 'react-intl'
import { message, type MessageKey } from '../i18n/locale'
import { getJson, type PriceList } from '../journal/api'
import type { NewLimit } from './newLimit'

/**
 * The lowest price a new worker may sell at, asked where the worker is made: a price type and the largest discount from it, or no
 * limit, chosen by hand. `version` reads the lists again after the server refused one.
 */
export function NewWorkerLimit({
  value,
  onChange,
  version,
  wrong,
}: {
  value: NewLimit
  onChange: (value: NewLimit) => void
  version: number
  wrong: (field: string) => true | undefined
}) {
  const intl = useIntl()
  const id = useId()
  const [lists, setLists] = useState<PriceList[] | null>(null)
  const [failed, setFailed] = useState(false)
  const [retry, setRetry] = useState(0)
  const limited = value.mode === 'limit'

  useEffect(() => {
    if (!limited) return
    const abort = new AbortController()
    getJson<PriceList[]>('/api/catalog/price-lists', abort.signal).then(
      (all) => {
        if (abort.signal.aborted) return
        setLists(all.filter((list) => list.standardKind !== 'cost'))
        setFailed(false)
      },
      () => {
        if (!abort.signal.aborted) setFailed(true)
      },
    )
    return () => abort.abort()
  }, [limited, version, retry])

  const text = (key: MessageKey, values?: Record<string, string>) => intl.formatMessage(message(key), values)

  const radio = (mode: 'limit' | 'none', title: MessageKey, note: MessageKey) => (
    <label className="member-scope-choice">
      <input type="radio" name={id} checked={value.mode === mode} onChange={() => onChange({ ...value, mode })} />
      <span>
        <strong>{text(title)}</strong> <small className="muted">{text(note)}</small>
      </span>
    </label>
  )

  return (
    <fieldset className="member-scope" data-field="sellingLimit" aria-invalid={wrong('sellingLimit')}>
      <legend>{text('members.limit.title')}</legend>
      {radio('limit', 'members.worker.limit.on', 'members.limit.on.note')}
      {radio('none', 'members.worker.limit.none', 'members.limit.none.note')}
      {limited && failed && (
        <p role="alert" className="error">
          <span>{text('members.limit.loadFailed')}</span>
          <button
            type="button"
            className="inline-action"
            onClick={() => {
              setFailed(false)
              setRetry((current) => current + 1)
            }}
          >
            {text('journal.retry')}
          </button>
        </p>
      )}
      {limited && !failed && (
        <div className="member-limit-fields">
          <label>
            {text('members.limit.priceList')}
            <select
              data-field="priceListId"
              value={value.list}
              aria-label={text('members.limit.priceList')}
              aria-invalid={wrong('priceListId')}
              onChange={(event) => onChange({ ...value, list: event.target.value })}
            >
              <option value="" disabled>
                {text(lists ? 'members.worker.limit.choose' : 'members.limit.loading')}
              </option>
              {lists && (
                <option value="default">
                  {text('members.limit.priceList.default', { name: lists.find((list) => list.isDefault)?.name ?? '—' })}
                </option>
              )}
              {lists?.map((list) => (
                <option key={list.id} value={list.id}>
                  {list.name}
                </option>
              ))}
            </select>
          </label>
          <label>
            {text('members.limit.discount')}
            <input
              data-field="maxDiscountPercent"
              type="text"
              inputMode="decimal"
              value={value.discount}
              aria-label={text('members.limit.discount')}
              aria-invalid={wrong('maxDiscountPercent')}
              aria-describedby={`${id}-discount`}
              onChange={(event) => onChange({ ...value, discount: event.target.value })}
            />
            <small id={`${id}-discount`} className="muted">
              {text('members.limit.discount.hint')}
            </small>
          </label>
        </div>
      )}
    </fieldset>
  )
}
