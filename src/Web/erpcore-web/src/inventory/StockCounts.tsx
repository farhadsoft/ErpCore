import { useAuth } from '../auth/AuthProvider'
import { can } from '../auth/session'
import { useDocuments } from '../components/documentWindows'
import { CountsJournal } from '../journal/CountsJournal'
import type { ListLink } from '../journal/listLink'

/** İnventarizasiya: the journal. A stock count has a window of its own. */
export function StockCounts({ initial }: { initial?: ListLink }) {
  const documents = useDocuments()
  const canWrite = can(useAuth().user, 'inventory.write')

  return (
    <CountsJournal
      initial={initial}
      onOpen={(id) => documents.open({ type: 'count', id })}
      onCreate={canWrite ? () => documents.open({ type: 'count', id: null }) : undefined}
    />
  )
}
