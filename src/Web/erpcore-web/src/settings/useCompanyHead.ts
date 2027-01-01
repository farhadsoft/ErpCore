import { useEffect, useState } from 'react'
import { getCompany } from './api'

/** What stands at the top right of a printed sheet; a part the company has not filled in is empty. */
export type CompanyHead = { name: string; address: string; phone: string; taxId?: string }

export const NO_COMPANY_HEAD: CompanyHead = { name: '', address: '', phone: '' }

/** The company's name, address and phone for the head of a printed sheet; null until they are read, and empty when they cannot be. */
export function useCompanyHead(enabled = true): CompanyHead | null {
  const [head, setHead] = useState<CompanyHead | null>(null)
  useEffect(() => {
    if (!enabled) return
    const abort = new AbortController()
    getCompany(abort.signal).then(
      ({ company }) => {
        const town = [company.postalCode, company.city].filter(Boolean).join(' ')
        const address = [company.addressLine1, company.addressLine2, town].filter(Boolean).join(', ')
        if (!abort.signal.aborted) setHead({ name: company.name, address, phone: company.phone, taxId: company.taxId })
      },
      () => {
        if (!abort.signal.aborted) setHead(NO_COMPANY_HEAD)
      },
    )
    return () => abort.abort()
  }, [enabled])
  return head
}
