import { useAuth } from '../auth/AuthProvider'
import { can } from '../auth/session'
import { useDocuments } from '../components/documentWindows'
import { CountsJournal } from '../journal/CountsJournal'

/** İnventarizasiya: the journal. A stock count has a window of its own. */
export function StockCounts() {
  const documents = useDocuments()
  const canWrite = can(useAuth().user, 'inventory.write')

  return (
    <CountsJournal
      onOpen={(id) => documents.open({ type: 'count', id })}
      onCreate={canWrite ? () => documents.open({ type: 'count', id: null }) : undefined}
    />
  )
}
