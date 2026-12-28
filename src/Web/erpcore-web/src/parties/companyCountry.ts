import { useEffect, useState } from 'react'
import type { EntityDefinition } from '../metadata/types'
import { readCountry } from '../tills/api'

/**
 * The company's country, where a new customer or supplier starts. `null` until the server has answered: a select takes its
 * first value only when it appears, so the form waits. Empty when there is nothing to fill in.
 */
export function useCompanyCountry(entity: string, isNew: boolean): string | null {
  const wanted = isNew && (entity === 'customer' || entity === 'supplier')
  const [country, setCountry] = useState<string | null>(null)

  useEffect(() => {
    if (!wanted) return
    const abort = new AbortController()
    readCountry(abort.signal).then(setCountry, () => {
      if (!abort.signal.aborted) setCountry('')
    })
    return () => abort.abort()
  }, [wanted])

  return wanted ? country : ''
}

/** Only a country the form offers: given any other value, a select would show its first country. */
export function countryDefault(definition: EntityDefinition, country: string | null): { country?: string } {
  const offered = definition.fields.find((field) => field.name === 'country')?.options?.some((option) => option.value === country)
  return country && offered ? { country } : {}
}
