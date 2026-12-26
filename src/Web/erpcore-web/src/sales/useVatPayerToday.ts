import { useEffect, useState } from 'react'
import { apiFetch } from '../auth/apiFetch'

/**
 * Whether the company is a VAT payer today (GH #89), for screens with no document to carry the answer; every member may ask.
 * Null until answered, and when it cannot be read: the screen then speaks of VAT as it does for a payer.
 */
export function useVatPayerToday(on = true): boolean | null {
  const [payer, setPayer] = useState<boolean | null>(null)

  useEffect(() => {
    if (!on) return
    const abort = new AbortController()
    apiFetch('/api/sales/vat-status', { signal: abort.signal })
      .then(async (response) => (response.ok ? ((await response.json()) as { isVatPayer?: boolean }).isVatPayer : undefined))
      .then(
        (answer) => !abort.signal.aborted && setPayer(answer ?? null),
        () => undefined,
      )
    return () => abort.abort()
  }, [on])

  return payer
}
