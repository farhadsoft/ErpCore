import { useState } from 'react'
import { useAuth } from '../auth/AuthProvider'
import { can } from '../auth/session'
import type { Warehouse } from '../journal/api'
import { WarehousesJournal } from '../journal/CatalogJournals'
import { WarehouseForm } from './WarehouseForm'

type View = { mode: 'list' } | { mode: 'form'; warehouse: Warehouse | null }

/** Anbarlar: the journal and the warehouse form. */
export function Warehouses() {
  const [view, setView] = useState<View>({ mode: 'list' })
  const canWrite = can(useAuth().user, 'inventory.write')

  if (view.mode === 'form') return <WarehouseForm initial={view.warehouse} onClose={() => setView({ mode: 'list' })} />
  return (
    <WarehousesJournal
      onOpen={(warehouse) => setView({ mode: 'form', warehouse })}
      onCreate={canWrite ? () => setView({ mode: 'form', warehouse: null }) : undefined}
    />
  )
}
