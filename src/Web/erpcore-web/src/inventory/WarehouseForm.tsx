import { useId, useState, type FormEvent } from 'react'
import { useIntl } from 'react-intl'
import { LeaveDialog } from '../components/LeaveDialog'
import { WAREHOUSE_KIND_LABELS, WAREHOUSE_KINDS, type Warehouse, type WarehouseKind } from '../journal/api'
import { message } from '../i18n/locale'
import { ProblemError } from '../metadata/api'
import type { FieldErrors } from '../metadata/types'
import { useAsked } from '../documents/useAsked'
import { useRetailAdmin } from '../documents/useRetailAdmin'
import { useRetailBuyers } from '../documents/useRetailBuyers'
import { offerRetailBuyer } from '../sales/retail'
import { useUnsavedChanges } from '../unsaved'
import { saveWarehouse, type WarehouseInput } from './api'
import { useInventoryFailure } from './useInventoryFailure'
import { useWarehouseCodeOff } from './useWarehouseCodeOff'
import { inlineRefusal } from '../i18n/useProblemTitle'

const inputOf = (warehouse: Warehouse | null): WarehouseInput => ({
  code: warehouse?.code ?? '',
  name: warehouse?.name ?? '',
  isActive: warehouse?.isActive ?? true,
  kind: warehouse?.kind ?? 'warehouse',
})

/** One warehouse: code, name, kind and whether it is in use. The journal's row is the whole record, so opening loads nothing. */
export function WarehouseForm({
  initial,
  onClose,
  readOnly = false,
}: {
  initial: Warehouse | null
  onClose: () => void
  /** The member may not write warehouses: no Save, and no field can be changed. */
  readOnly?: boolean
}) {
  const intl = useIntl()
  const reason = useInventoryFailure()
  const errorId = useId()
  const [warehouse, setWarehouse] = useState(initial)
  const [draft, setDraft] = useState(() => inputOf(initial))
  const [confirmLeave, setConfirmLeave] = useState(false)
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState<string | null>(null)
  const [fieldErrors, setFieldErrors] = useState<FieldErrors>({})
  const [notice, setNotice] = useState<string | null>(null)
  const { admin, nameFor } = useRetailAdmin()
  const retail = useRetailBuyers()
  const ownBuyer = warehouse ? retail.buyers.find((buyer) => buyer.warehouseId === warehouse.id) : undefined
  // What this form last set, kept until the list is read again.
  const [told, setTold] = useState<boolean | null>(null)
  const offered = told ?? ownBuyer?.offered === true
  // Null while untouched: the tick then says what the company already has.
  const [ticked, setTicked] = useState<boolean | null>(null)
  // Choosing the kind "shop" is enough (decision 182): the buyer comes with it, without a tick of its own.
  const choosing = draft.kind === 'shop' && warehouse?.kind !== 'shop' && !ownBuyer
  const shop = choosing || (ticked ?? offered)

  const changed = JSON.stringify(draft) !== JSON.stringify(inputOf(warehouse)) || shop !== offered
  useUnsavedChanges(changed)

  // A new warehouse may leave the code to the program; one that exists keeps its own.
  const codeRule = useWarehouseCodeOff(warehouse === null)
  const codeNeeded = warehouse !== null || codeRule.off
  const codeOffText = intl.formatMessage(message('record.refusal.numbering.code_series_disabled'))
  const missing = useAsked(
    (['code', 'name'] as const)
      .filter((name) => !draft[name].trim() && (name !== 'code' || codeNeeded))
      .map((id) => ({ id })),
  )
  const lacking = missing.left.map(({ id }) => intl.formatMessage(message(`journal.column.${id}`))).join(', ')
  const lackingText = lacking ? intl.formatMessage(message('form.required'), { fields: lacking }) : null
  const alert =
    error ??
    (lackingText && codeRule.off && missing.left.some(({ id }) => id === 'code') ? `${lackingText}. ${codeOffText}` : lackingText)

  function edit(patch: Partial<WarehouseInput>) {
    setNotice(null)
    setDraft((current) => ({ ...current, ...patch }))
  }

  async function onSave(event: FormEvent) {
    event.preventDefault()
    setNotice(null)
    setError(null)
    setFieldErrors({})
    if (!missing.ask()) return
    setBusy(true)
    try {
      const next = await saveWarehouse(warehouse?.id ?? null, draft)
      setWarehouse(next)
      setDraft(inputOf(next))
      // The buyer is a second call: a refusal of it leaves a saved warehouse, and the list still offers to make it.
      // Without the right to set it, the server still makes the buyer of a warehouse that became a shop.
      if (admin && shop !== offered) {
        try {
          await offerRetailBuyer(next.id, shop)
        } catch (cause) {
          setError(intl.formatMessage(message('retail.admin.buyerFailed'), { reason: inlineRefusal(reason(cause)) }))
          return
        }
        // The buyer is set by now, so a list that cannot be read again is no failure of it; the tick keeps what was saved.
        setTold(shop)
        setTicked(null)
        await retail.reload().then(
          () => setTold(null),
          () => undefined,
        )
      }
      setNotice(intl.formatMessage(message('form.saved')))
    } catch (cause) {
      // A field's message is shown under the field, and only there; anything else above the form.
      let fields = cause instanceof ProblemError ? cause.errors : {}
      if (cause instanceof ProblemError && cause.code === 'inventory.warehouse_invalid') {
        // The server's field messages are English; these are the screen's (decision 174).
        fields = Object.fromEntries(
          Object.keys(fields).map((pointer) => [
            pointer,
            [intl.formatMessage(message(pointer === '/code' ? 'warehouse.fault.code' : 'warehouse.fault.name'))],
          ]),
        )
      }
      if (cause instanceof ProblemError && cause.code === 'numbering.code_series_disabled') {
        codeRule.turnOff()
        fields = { '/code': [codeOffText] }
      }
      setFieldErrors(fields)
      const placed = '/code' in fields || '/name' in fields
      setError(
        placed
          ? intl.formatMessage(message('warehouse.error.fields'))
          : intl.formatMessage(message('warehouse.error'), { reason: inlineRefusal(reason(cause)) }),
      )
    } finally {
      setBusy(false)
    }
  }

  const title = warehouse
    ? intl.formatMessage(message('warehouse.title'), { code: warehouse.code })
    : intl.formatMessage(message('warehouse.title.new'))

  const field = (name: 'code' | 'name', maxLength: number) => {
    const wrong = fieldErrors[`/${name}`]
    const describedBy = `${errorId}-${name}`
    return (
      <div>
        <label>
          {intl.formatMessage(message(`journal.column.${name}`))}
          <input
            type="text"
            autoComplete="off"
            maxLength={maxLength}
            value={draft[name]}
            placeholder={name === 'code' && !codeNeeded ? intl.formatMessage(message('record.code.auto')) : undefined}
            aria-invalid={wrong ? true : undefined}
            aria-describedby={wrong ? describedBy : undefined}
            onChange={(event) => edit({ [name]: event.target.value })}
          />
        </label>
        {wrong && (
          <p id={describedBy} className="error">
            {wrong.join(' ')}
          </p>
        )}
      </div>
    )
  }

  return (
    <section className="records document" aria-busy={busy}>
      <div className="journal-heading">
        <button
          type="button"
          className="journal-button"
          onClick={() => (changed ? setConfirmLeave(true) : onClose())}
        >
          {intl.formatMessage(message('form.back'))}
        </button>
        <h2>{title}</h2>
      </div>

      {confirmLeave && <LeaveDialog onLeave={onClose} onStay={() => setConfirmLeave(false)} />}
      {alert && (
        <p role="alert" className="error">
          {alert}
        </p>
      )}
      {notice && (
        <p role="status" className="muted">
          {notice}
        </p>
      )}

      <form noValidate onSubmit={(event) => void onSave(event)}>
        {!readOnly && (
          <div className="journal-toolbar">
            <button type="submit" className="journal-button" disabled={busy}>
              {intl.formatMessage(message('form.action.save'))}
            </button>
          </div>
        )}
        {/* Locked while saving: the answer replaces the draft, so anything typed meanwhile would be lost. */}
        <fieldset className="form-body" disabled={busy || readOnly}>
          <div className="document-header">
            {field('code', 32)}
            {field('name', 200)}
            <label>
              {intl.formatMessage(message('journal.column.kind'))}
              <select value={draft.kind} onChange={(event) => edit({ kind: event.target.value as WarehouseKind })}>
                {WAREHOUSE_KINDS.map((kind) => (
                  <option key={kind} value={kind}>
                    {intl.formatMessage(message(WAREHOUSE_KIND_LABELS[kind]))}
                  </option>
                ))}
              </select>
            </label>
          </div>
          {/* Outside the header grid, whose labels stack their text over the control. */}
          <label className="journal-toggle">
            <input type="checkbox" checked={!draft.isActive} onChange={(event) => edit({ isActive: !event.target.checked })} />
            {intl.formatMessage(message('journal.notActive'))}
          </label>
          {admin && (
            <>
              {!choosing && (
                <label className="journal-toggle">
                  <input
                    type="checkbox"
                    checked={shop}
                    onChange={(event) => {
                      setNotice(null)
                      setTicked(event.target.checked)
                    }}
                  />
                  {intl.formatMessage(message('retail.admin.toggle'))}
                </label>
              )}
              {shop && !ownBuyer && nameFor(draft.name) && (
                <p className="muted">{intl.formatMessage(message('retail.admin.willCreate'), { name: nameFor(draft.name) })}</p>
              )}
            </>
          )}
        </fieldset>
      </form>
    </section>
  )
}
