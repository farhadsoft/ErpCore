import { useId, useState, type FormEvent } from 'react'
import { flushSync } from 'react-dom'
import { useIntl } from 'react-intl'
import { ProductActions } from '../catalog/ProductActions'
import { useFormValidation } from '../components/formValidation'
import { LeaveDialog } from '../components/LeaveDialog'
import { WAREHOUSE_KIND_LABELS, WAREHOUSE_KINDS, type Warehouse, type WarehouseKind } from '../journal/api'
import { message } from '../i18n/locale'
import { ProblemError } from '../metadata/api'
import type { FieldErrors } from '../metadata/types'
import { useRetailAdmin } from '../documents/useRetailAdmin'
import { useRetailBuyers } from '../documents/useRetailBuyers'
import { offerRetailBuyer } from '../sales/retail'
import { useUnsavedChanges } from '../unsaved'
import { saveWarehouse, type WarehouseInput } from './api'
import { useWarehouseList } from './useWarehouses'
import { useInventoryFailure } from './useInventoryFailure'
import { useWarehouseCodeOff } from './useWarehouseCodeOff'
import { inlineRefusal } from '../i18n/useProblemTitle'

const inputOf = (warehouse: Warehouse | null): WarehouseInput => ({
  code: warehouse?.code ?? '',
  name: warehouse?.name ?? '',
  isActive: warehouse?.isActive ?? true,
  kind: warehouse?.kind ?? 'warehouse',
})

/** What the form holds; a kind nobody has chosen is left out. */
type Draft = Omit<WarehouseInput, 'kind'> & { kind?: WarehouseKind }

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
  const id = useId()
  const validation = useFormValidation()
  const [warehouse, setWarehouse] = useState(initial)
  const [draft, setDraft] = useState<Draft>(() => {
    const input = inputOf(initial)
    return initial ? input : { ...input, kind: undefined }
  })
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
  // While the company has no active shop, a new warehouse starts as one (ERPCO-937): without a shop nothing is sold.
  const list = useWarehouseList()
  const startKind: WarehouseKind = list && !list.some((other) => other.kind === 'shop' && other.isActive) ? 'shop' : 'warehouse'
  // What the form shows with nothing typed.
  const untouched = warehouse ? inputOf(warehouse) : { ...inputOf(null), kind: startKind }
  const kind = draft.kind ?? untouched.kind
  const input: WarehouseInput = { ...draft, kind }
  // Choosing the kind "shop" is enough (decision 182): the buyer comes with it, without a tick of its own.
  const choosing = kind === 'shop' && warehouse?.kind !== 'shop' && !ownBuyer
  const shop = choosing || (ticked ?? offered)

  // The buyer of a shop that the form itself proposed is no change of the user's.
  const proposed = !warehouse && kind === 'shop' && startKind === 'shop'
  const changed = JSON.stringify(input) !== JSON.stringify(untouched) || (!proposed && shop !== offered)
  useUnsavedChanges(changed)

  // A new warehouse may leave the code to the program; one that exists keeps its own.
  const codeRule = useWarehouseCodeOff(warehouse === null)
  const codeNeeded = warehouse !== null || codeRule.off
  const codeOffText = intl.formatMessage(message('record.refusal.numbering.code_series_disabled'))

  function edit(patch: Partial<WarehouseInput>) {
    setNotice(null)
    setDraft((current) => ({ ...current, ...patch }))
  }

  async function onSave(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    // The button that sent the form says whether the card stays open; Enter in a box is the first one, which closes.
    const stay = (event.nativeEvent as SubmitEvent).submitter?.getAttribute('value') === 'stay'
    setBusy(true)
    try {
      const next = await saveWarehouse(warehouse?.id ?? null, input)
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
        if (stay) {
          await retail.reload().then(
            () => setTold(null),
            () => undefined,
          )
        }
      }
      if (!stay) {
        onClose()
        return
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
      if (cause instanceof ProblemError && cause.code === 'inventory.warehouse_code_taken') fields = { '/code': [reason(cause).text] }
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

  // The saved name, as on the other catalog cards: what is being typed is not the warehouse's name yet.
  const title = warehouse ? warehouse.name : intl.formatMessage(message('warehouse.title.new'))

  const field = (name: 'code' | 'name', maxLength: number, required: boolean) => {
    const wrong = fieldErrors[`/${name}`]
    const describedBy = `${id}-${name}-error`
    return (
      <div className="field">
        <label htmlFor={`${id}-${name}`}>
          {intl.formatMessage(message(`journal.column.${name}`))}
          {required && ' *'}
        </label>
        <input
          id={`${id}-${name}`}
          type="text"
          autoComplete="off"
          // A new warehouse starts in its first box (ERPCO-1040); an opened one stays where the reader is.
          autoFocus={name === 'name' && !initial}
          required={required}
          maxLength={maxLength}
          value={draft[name]}
          placeholder={name === 'code' && !codeNeeded ? intl.formatMessage(message('record.code.auto')) : undefined}
          aria-invalid={wrong ? true : undefined}
          aria-describedby={wrong ? describedBy : undefined}
          onChange={(event) => edit({ [name]: event.target.value })}
        />
        {wrong && (
          <p id={describedBy} className="field-error">
            {wrong.join(' ')}
          </p>
        )}
        {/* Why a code is asked for here and nowhere else: the company's rule gives none. */}
        {name === 'code' && !wrong && warehouse === null && codeRule.off && (
          <p className="field-warning">{codeOffText}</p>
        )}
      </div>
    )
  }

  return (
    <section className="records journal product-card" aria-busy={busy}>
      <div className="journal-heading">
        <h2>{title}</h2>
        {(!warehouse || changed) && <span className="tag">{intl.formatMessage(message('form.unsaved'))}</span>}
        <span className="muted">{intl.formatMessage(message('warehouse.catalog'))}</span>
      </div>

      {confirmLeave && <LeaveDialog onLeave={onClose} onStay={() => setConfirmLeave(false)} />}
      {error && (
        <p role="alert" className="error">
          {error}
        </p>
      )}
      {notice && (
        <p role="status" className="muted">
          {notice}
        </p>
      )}

      <form
        className="card-form"
        {...validation.form((event) => void onSave(event))}
        // Every press, a refused one too, takes away what the last one said. At once: drawn after the check, the old
        // message's going would take the red mark the check has just set on the same box.
        onSubmitCapture={() =>
          flushSync(() => {
            setNotice(null)
            setError(null)
            setFieldErrors({})
          })
        }
      >
        <ProductActions busy={busy} readOnly={readOnly} onClose={() => (changed ? setConfirmLeave(true) : onClose())} />
        {validation.alert}
        {/* Locked while saving: the answer replaces the draft, so anything typed meanwhile would be lost. */}
        <fieldset disabled={busy || readOnly}>
          {field('name', 200, true)}
          {field('code', 32, codeNeeded)}
          <div className="field">
            <label htmlFor={`${id}-kind`}>{intl.formatMessage(message('journal.column.kind'))}</label>
            <select id={`${id}-kind`} value={kind} onChange={(event) => edit({ kind: event.target.value as WarehouseKind })}>
              {WAREHOUSE_KINDS.map((kind) => (
                <option key={kind} value={kind}>
                  {intl.formatMessage(message(WAREHOUSE_KIND_LABELS[kind]))}
                </option>
              ))}
            </select>
          </div>
        </fieldset>
        <fieldset disabled={busy || readOnly}>
          <div className="field field-inline">
            <label htmlFor={`${id}-active`}>{intl.formatMessage(message('warehouse.active'))}</label>
            <input
              id={`${id}-active`}
              type="checkbox"
              checked={draft.isActive}
              onChange={(event) => edit({ isActive: event.target.checked })}
            />
          </div>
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
              {shop && !ownBuyer && told === null && nameFor(draft.name) && (
                <p className="muted">{intl.formatMessage(message('retail.admin.willCreate'), { name: nameFor(draft.name) })}</p>
              )}
            </>
          )}
        </fieldset>
      </form>
    </section>
  )
}
