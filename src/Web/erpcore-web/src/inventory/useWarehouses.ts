import { useEffect, useState } from 'react'
import { getJson, type Warehouse } from '../journal/api'
import { useWindowState } from '../components/windowContext'

const NONE: Warehouse[] = []

/** Every warehouse, inactive ones included: an old count still has to show its name. Empty while loading or when unreadable. */
export function useWarehouses(): Warehouse[] {
  return useWarehouseList() ?? NONE
}

/**
 * The same, but null until they are read. A read that fails calls `onFailed` (keep it stable) with the `attempt` it was; a new
 * `attempt` reads them again.
 */
export function useWarehouseList(attempt = 0, onFailed?: (attempt: number) => void): Warehouse[] | null {
  const [warehouses, setWarehouses] = useState<Warehouse[] | null>(null)
  const { visit } = useWindowState()

  useEffect(() => {
    const abort = new AbortController()
    getJson<Warehouse[]>('/api/inventory/warehouses', abort.signal).then(
      (list) => !abort.signal.aborted && setWarehouses(list),
      () => !abort.signal.aborted && onFailed?.(attempt),
    )
    return () => abort.abort()
  }, [visit, attempt, onFailed])

  return warehouses
}
