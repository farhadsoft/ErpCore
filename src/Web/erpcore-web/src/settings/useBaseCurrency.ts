import { useEffect, useState } from 'react'
import { getCompany } from './api'

/**
 * The currency of the company's own amounts, `''` until it is read and when it cannot be: the figure then shows without it.
 */
export function useBaseCurrency(enabled: boolean): string {
  const [currency, setCurrency] = useState('')
  useEffect(() => {
    if (!enabled) return
    const abort = new AbortController()
    getCompany(abort.signal).then(
      (company) => !abort.signal.aborted && setCurrency(company.baseCurrency),
      () => undefined,
    )
    return () => abort.abort()
  }, [enabled])
  return currency
}
