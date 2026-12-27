import { useEffect, useState } from 'react'
import { useAuth } from '../auth/AuthProvider'
import { can } from '../auth/session'
import { retailBuyerName } from '../sales/retail'
import { readCountry } from '../tills/api'

/** Whether this member makes shops, and what a new shop's buyer would be called: null until the country is read. */
export function useRetailAdmin() {
  const admin = can(useAuth().user, 'identity.company.manage')
  const [country, setCountry] = useState<string | null>(null)

  useEffect(() => {
    if (!admin) return
    const abort = new AbortController()
    readCountry(abort.signal).then(
      (code) => !abort.signal.aborted && setCountry(code),
      () => undefined, // without it nothing that names the buyer is offered
    )
    return () => abort.abort()
  }, [admin])

  return { admin, nameFor: (shop: string) => (country === null || !shop.trim() ? null : retailBuyerName(country, shop.trim())) }
}
