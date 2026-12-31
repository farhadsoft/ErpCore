import { useEffect, useId, useRef, useState } from 'react'
import { useIntl } from 'react-intl'
import { ProblemText } from '../components/ProblemText'
import { message, type MessageKey } from '../i18n/locale'
import type { Said } from '../i18n/useProblemTitle'
import { ProblemError } from '../metadata/api'
import { listWarehouses, type WarehouseName } from '../sales/api'
import type { PaymentMethod } from '../sales/payments'
import { useFailureText } from './useFailureText'
import { useAuth } from '../auth/AuthProvider'
import { onlyWarehouse, ownWarehouses } from '../auth/session'
import { lastTill, rememberTill } from '../tills/lastTill'

/** A till is a warehouse that is in use; the list also answers the ones that are not. */
const active = (list: readonly WarehouseName[]) => list.filter((warehouse) => warehouse.isActive !== false)

const TILL_REFUSALS = ['payments.till_required', 'payments.till_invalid']

/**
 * The till that takes or gives cash and card money. It is asked only when the server cannot tell the till by itself or the user has a choice,
 * starts at the invoice's shop, or without one at the only shop of a member limited to one, and for a bank payment it is neither shown nor sent. Without a till in the request the server applies its own default.
 *
 * With `remember`, a field nothing else fills starts at the till last chosen on this device, and a choice made in it is kept.
 */
export function useTill(invoiceWarehouseId: string | null | undefined, method: PaymentMethod, { remember = false } = {}) {
  const [tills, setTills] = useState<readonly WarehouseName[]>([])
  // Null until the user or a refusal touches the field: until then it follows the invoice's shop.
  const [chosen, setChosen] = useState<string | null>(null)
  const [refusal, setRefusal] = useState<Said | null>(null)
  const reason = useFailureText()
  const intl = useIntl()
  const { user } = useAuth()

  useEffect(() => {
    const abort = new AbortController()
    listWarehouses(abort.signal).then(
      (list) => !abort.signal.aborted && setTills(active(list)),
      // Not this user's to read: the field stays away and the server's default applies.
      () => undefined,
    )
    return () => abort.abort()
  }, [])

  /*
   * There is something to ask when the user has a choice of tills, or has one that the server would not take by itself:
   * it takes the invoice's shop, or the company's only till in use.
   */
  function asks(list: readonly WarehouseName[]) {
    const mine = ownWarehouses(user, list)
    if (method === 'bank') return false
    return mine.length > 1 || (mine.length === 1 && list.length > 1 && mine[0].id !== invoiceWarehouseId)
  }

  const own = ownWarehouses(user, tills)
  const shown = asks(tills)
  const last = remember ? lastTill(user) : ''
  const wanted = chosen ?? invoiceWarehouseId ?? (onlyWarehouse(user) || last)
  const value = own.some((till) => till.id === wanted) ? wanted : ''

  /** Whether the field now says why the request was refused; if not, the window has to. */
  async function refused(cause: unknown): Promise<boolean> {
    if (!(cause instanceof ProblemError) || !cause.code || !TILL_REFUSALS.includes(cause.code)) return false
    const refusedName = shown ? tills.find((till) => till.id === value)?.name : undefined
    // The tills changed since the window was opened. If they cannot be read again, the ones on screen stay.
    const next = await listWarehouses().then(active, () => tills)
    setTills(next)
    if (cause.code === 'payments.till_invalid') setChosen('')
    if (!asks(next)) return false
    const said = reason(cause)
    setRefusal(
      cause.code === 'payments.till_invalid' && refusedName
        ? { ...said, text: intl.formatMessage(message('moneyRefusal.till'), { till: refusedName }) }
        : said,
    )
    return true
  }

  return {
    shown,
    tills: own,
    value,
    /** The field stands on the till this device remembers, and nobody has touched it. */
    fromMemory: shown && chosen === null && value !== '' && value === last,
    /** What the request names, or nothing. */
    warehouseId: shown && value ? value : undefined,
    refusal,
    choose: (id: string) => {
      setChosen(id)
      setRefusal(null)
      if (remember) rememberTill(user, id)
    },
    clearRefusal: () => setRefusal(null),
    refused,
  }
}

/** `label`: what a screen calls the place whose till it is, when that is not "till". */
export function TillField({ till, label = 'payment.till' }: { till: ReturnType<typeof useTill>; label?: MessageKey }) {
  const intl = useIntl()
  const id = useId()
  const select = useRef<HTMLSelectElement>(null)
  const { refusal } = till

  useEffect(() => {
    if (refusal) select.current?.focus()
  }, [refusal])

  if (!till.shown) return null
  return (
    <div className="field">
      <label htmlFor={id}>{intl.formatMessage(message(label))}</label>
      <select
        ref={select}
        id={id}
        value={till.value}
        aria-invalid={refusal ? true : undefined}
        aria-describedby={refusal ? `${id}-error` : undefined}
        onChange={(event) => till.choose(event.target.value)}
      >
        {!till.value && <option value="">{intl.formatMessage(message('sales.missing'))}</option>}
        {till.tills.map((warehouse) => (
          <option key={warehouse.id} value={warehouse.id}>
            {warehouse.name}
          </option>
        ))}
      </select>
      {refusal && (
        <p id={`${id}-error`} role="alert" className="field-error">
          <ProblemText said={refusal} />
        </p>
      )}
    </div>
  )
}
