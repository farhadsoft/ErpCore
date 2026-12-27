import { useDocuments } from '../../components/documentWindows'
import { PriceSettingJournal } from './PriceSettingJournal'

export type OpenRecord = (sectionId: string, itemId: string, recordId?: string) => void

/**
 * The journal of price setting documents (GH #775). Each document has a window of its own, so the journal stays as it was
 * (decision 175).
 */
export function PriceSetting() {
  const documents = useDocuments()

  return (
    <PriceSettingJournal
      onOpen={(id) => documents.open({ type: 'priceDocument', id })}
      onCreate={() => documents.open({ type: 'priceDocument', id: null })}
      onCopy={(id) => documents.open({ type: 'priceDocument', id: null, copyOf: id })}
    />
  )
}
