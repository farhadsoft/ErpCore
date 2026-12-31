import { useEffect, useRef, useState } from 'react'
import { useIntl } from 'react-intl'
import { apiFetch } from '../auth/apiFetch'
import { useAuth } from '../auth/AuthProvider'
import { can, isLimited } from '../auth/session'
import { ProblemText } from '../components/ProblemText'
import { Banner } from '../components/states'
import { message, type MessageKey } from '../i18n/locale'
import { inSentence, type Said } from '../i18n/useProblemTitle'
import type { Warehouse } from '../journal/api'
import { ProblemError } from '../metadata/api'
import { saveWarehouse } from './api'
import { useInventoryFailure } from './useInventoryFailure'
import { withTrace } from './withTrace'

/** The code offered where the company's rule gives none: ANB-1, or the first ANB number no warehouse holds, switched off or not. */
function ownCode(warehouses: Warehouse[]) {
  const held = new Set(warehouses.map((warehouse) => warehouse.code.toUpperCase()))
  let number = 1
  while (held.has(`ANB-${number}`)) number++
  return `ANB-${number}`
}

/**
 * The code the company's rule would give the next warehouse; null where it gives none (switched off, or unread), undefined
 * until it is read.
 */
function useNextCode(wanted: boolean) {
  const [code, setCode] = useState<string | null>()
  useEffect(() => {
    if (!wanted) return
    const abort = new AbortController()
    void (async () => {
      let next: string | null = null
      try {
        const response = await apiFetch('/api/inventory/settings/warehouse-code/preview', { signal: abort.signal })
        if (response.ok) next = ((await response.json()) as { next?: string }).next ?? null
      } catch {
        // Left null: the button offers its own code.
      }
      if (!abort.signal.aborted) setCode(next)
    })()
    return () => abort.abort()
  }, [wanted])
  return [code, setCode] as const
}

/**
 * Stock is booked into a warehouse, and a new company has none (ERPCO-959): said on the page, with the warehouse made in one
 * press. It is a shop, as a new warehouse card starts while the company has no shop (ERPCO-937).
 */
export function OpeningWarehouse({
  warehouses,
  disabled,
  onSent,
}: {
  /** Null until they are read. */
  warehouses: Warehouse[] | null
  disabled: boolean
  /** A save was tried, so what was read about warehouses, and about the file, may be old. */
  onSent: () => void
}) {
  const intl = useIntl()
  const reason = useInventoryFailure()
  const { user } = useAuth()
  const may = can(user, 'inventory.write') && !isLimited(user)
  const none = warehouses !== null && !warehouses.some((warehouse) => warehouse.isActive)
  const [code, setCode] = useNextCode(none && may)
  const sending = useRef(false)
  const [busy, setBusy] = useState(false)
  const [made, setMade] = useState<Warehouse | null>(null)
  const [failure, setFailure] = useState<Said | null>(null)
  const text = (id: MessageKey, values?: Record<string, string>) => intl.formatMessage(message(id), values)
  const name = text('openingFile.warehouse.name')
  const own = ownCode(warehouses ?? [])

  async function create() {
    if (sending.current) return
    sending.current = true
    setBusy(true)
    setFailure(null)
    try {
      // Empty leaves the code to the company's rule, which may have moved on since it was read.
      setMade(await saveWarehouse(null, { code: code === null ? own : '', name, isActive: true, kind: 'shop' }))
    } catch (cause) {
      // The rule was switched off after it was read: the next press sends a code.
      if (cause instanceof ProblemError && cause.code === 'numbering.code_series_disabled') setCode(null)
      const said = inSentence(reason(cause), (words) => text('warehouse.error', { reason: words }))
      setFailure(withTrace(said, cause))
    }
    onSent()
    sending.current = false
    setBusy(false)
  }

  if (made) return <Banner>{text('openingFile.warehouse.created', { name: made.name, code: made.code })}</Banner>
  if (!none) return null

  return (
    <>
      <Banner className="opening-warehouse">
        <span>
          <strong>{text('openingFile.warehouse.none')}</strong> {text(may ? 'openingFile.warehouse.why' : 'openingFile.warehouse.ask')}
        </span>
        {may && code !== undefined && (
          <button type="button" className="journal-button primary" disabled={disabled || busy} onClick={() => void create()}>
            {text('openingFile.warehouse.create', { name, code: code ?? own })}
          </button>
        )}
      </Banner>
      {failure && (
        <p role="alert" className="error">
          <ProblemText said={failure} />
        </p>
      )}
    </>
  )
}
