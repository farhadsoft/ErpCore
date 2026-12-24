import { useEffect, useId, useRef, useState } from 'react'
import { useIntl } from 'react-intl'
import { ProblemText } from '../components/ProblemText'
import { message } from '../i18n/locale'
import type { Said } from '../i18n/useProblemTitle'
import { ProblemError } from '../metadata/api'
import { listWarehouses, type WarehouseName } from '../sales/api'
import type { PaymentMethod } from '../sales/payments'
import { useFailureText } from './useFailureText'

/** A till is a warehouse that is in use; the list also answers the ones that are not. */
const active = (list: readonly WarehouseName[]) => list.filter((warehouse) => warehouse.isActive !== false)

const TILL_REFUSALS = ['payments.till_required', 'payments.till_invalid']

/**
 * The till that takes or gives cash and card money. It is asked only when there is a choice, starts at the invoice's shop, and
 * for a bank payment it is neither shown nor sent. Without a till in the request the server applies its own default.
 */
export function useTill(invoiceWarehouseId: string | null | undefined, method: PaymentMethod) {
  const [tills, setTills] = useState<readonly WarehouseName[]>([])
  // Null until the user or a refusal touches the field: until then it follows the invoice's shop.
  const [chosen, setChosen] = useState<string | null>(null)
  const [refusal, setRefusal] = useState<Said | null>(null)
  const reason = useFailureText()

  useEffect(() => {
    const abort = new AbortController()
    listWarehouses(abort.signal).then(
      (list) => !abort.signal.aborted && setTills(active(list)),
      // Not this user's to read: the field stays away and the server's default applies.
      () => undefined,
    )
    return () => abort.abort()
  }, [])

  const shown = method !== 'bank' && tills.length > 1
  const wanted = chosen ?? invoiceWarehouseId ?? ''
  const value = tills.some((till) => till.id === wanted) ? wanted : ''

  /** Whether the field now says why the request was refused; if not, the window has to. */
  async function refused(cause: unknown): Promise<boolean> {
    if (!(cause instanceof ProblemError) || !cause.code || !TILL_REFUSALS.includes(cause.code)) return false
    // The tills changed since the window was opened. If they cannot be read again, the ones on screen stay.
    const next = await listWarehouses().then(active, () => tills)
    setTills(next)
    if (cause.code === 'payments.till_invalid') setChosen('')
    if (method === 'bank' || next.length < 2) return false
    setRefusal(reason(cause))
    return true
  }

  return {
    shown,
    tills,
    value,
    /** What the request names, or nothing. */
    warehouseId: shown && value ? value : undefined,
    refusal,
    choose: (id: string) => {
      setChosen(id)
      setRefusal(null)
    },
    clearRefusal: () => setRefusal(null),
    refused,
  }
}

export function TillField({ till }: { till: ReturnType<typeof useTill> }) {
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
      <label htmlFor={id}>{intl.formatMessage(message('payment.till'))}</label>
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
