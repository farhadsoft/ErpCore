import { useEffect, useState } from 'react'
import { getJson, type Warehouse } from '../journal/api'
import { useWindowState } from '../components/windowContext'

/** Every warehouse, inactive ones included: an old count still has to show its name. Empty while loading or when unreadable. */
export function useWarehouses(): Warehouse[] {
  const [warehouses, setWarehouses] = useState<Warehouse[]>([])
  const { visit } = useWindowState()

  useEffect(() => {
    const abort = new AbortController()
    getJson<Warehouse[]>('/api/inventory/warehouses', abort.signal).then(
      (list) => !abort.signal.aborted && setWarehouses(list),
      () => undefined,
    )
    return () => abort.abort()
  }, [visit])

  return warehouses
}
