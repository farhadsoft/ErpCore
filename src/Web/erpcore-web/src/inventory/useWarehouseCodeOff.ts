import { useEffect, useState } from 'react'
import { apiFetch } from '../auth/apiFetch'

/**
 * True only when the company's code rule for warehouses is off, so a new warehouse needs a typed code. While the rule is not read,
 * or when it cannot be, the box stays optional: the server gives the code or refuses the save with its reason. `turnOff` is for that
 * refusal, a rule switched off after this read.
 */
export function useWarehouseCodeOff(isNew: boolean): { off: boolean; turnOff: () => void } {
  const [off, setOff] = useState(false)

  useEffect(() => {
    if (!isNew) return
    const abort = new AbortController()
    void (async () => {
      try {
        const response = await apiFetch('/api/inventory/settings/warehouse-code', { signal: abort.signal })
        if (!response.ok) return
        const rule = (await response.json()) as { enabled?: boolean }
        if (!abort.signal.aborted && rule.enabled === false) setOff(true)
      } catch {
        // Left optional, as above.
      }
    })()
    return () => abort.abort()
  }, [isNew])

  return { off: isNew && off, turnOff: () => setOff(true) }
}
