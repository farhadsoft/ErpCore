import { useState } from 'react'
import { useAuth } from '../auth/AuthProvider'
import { can, isLimited } from '../auth/session'
import type { Warehouse } from '../journal/api'
import { WarehousesJournal } from '../journal/CatalogJournals'
import { WarehouseForm } from './WarehouseForm'

type View = { mode: 'list' } | { mode: 'form'; warehouse: Warehouse | null }

/** Anbarlar: the journal and the warehouse form. */
export function Warehouses({ startNew = false }: { startNew?: boolean }) {
  const [view, setView] = useState<View>(startNew ? { mode: 'form', warehouse: null } : { mode: 'list' })
  const { user } = useAuth()
  // A member limited to some shops reads the warehouses but changes none (GH #620).
  const canWrite = can(user, 'inventory.write') && !isLimited(user)

  // Who may not write gets no new form, however the screen was opened.
  if (view.mode === 'form' && (view.warehouse || canWrite)) return <WarehouseForm initial={view.warehouse} readOnly={!canWrite} onClose={() => setView({ mode: 'list' })} />
  return (
    <WarehousesJournal
      onOpen={(warehouse) => setView({ mode: 'form', warehouse })}
      onCreate={canWrite ? () => setView({ mode: 'form', warehouse: null }) : undefined}
    />
  )
}
