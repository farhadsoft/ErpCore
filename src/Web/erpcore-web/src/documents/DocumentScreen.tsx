import { useAuth } from '../auth/AuthProvider'
import { can } from '../auth/session'
import { useDocumentWindow } from '../components/documentWindows'
import { PriceSettingForm } from '../catalog/priceSetting/PriceSettingForm'
import type { DocumentOpening } from '../components/windows'
import { CountForm } from '../inventory/CountForm'
import { OpeningFile } from '../inventory/OpeningFile'
import { StockDocumentView } from '../inventory/StockDocumentView'
import { StockPostingForm } from '../inventory/StockPostingForm'
import { SupplierAccount } from '../payables/SupplierAccount'
import { RecordCard } from '../pages/RecordCard'
import { InvoiceForm } from './InvoiceForm'
import { OrderForm } from './OrderForm'

type Props = {
  opening: DocumentOpening
  /** Opens another screen of the app: the tax settings, the stock movements, or a document by its place in the menu. */
  openItem: (sectionId: string, itemId: string, recordId?: string) => void
}

/** The form in a document's own window (decision 175). Whatever it links to opens another window. */
export function DocumentScreen({ opening, openItem }: Props) {
  const here = useDocumentWindow()!
  const { user } = useAuth()

  switch (opening.type) {
    case 'order':
      return (
        <OrderForm
          id={opening.id}
          onClose={here.close}
          onOpenInvoice={(id) => here.open({ type: 'invoice', id })}
          onOpenTransfer={(documentId) => openItem('warehouse', 'warehouse.transfer', documentId)}
        />
      )
    case 'count':
      return <CountForm id={opening.id} viewOnly={!can(user, 'inventory.write')} openItem={openItem} onClose={here.close} />
    case 'openingFile':
      return <OpeningFile onClose={here.close} onOpen={(id) => here.open({ type: 'opening', id })} />
    case 'priceDocument':
      return (
        <PriceSettingForm
          id={opening.id}
          copyFrom={'copyOf' in opening ? opening.copyOf : undefined}
          openItem={openItem}
          onClose={here.close}
          onCopy={(id) => here.open({ type: 'priceDocument', id: null, copyOf: id })}
          onOpenDocument={(id) => here.open({ type: 'priceDocument', id })}
        />
      )
    case 'supplierAccount':
      return <SupplierAccount supplierId={opening.id} onClose={here.close} />
    case 'customer':
    case 'supplier':
    case 'product': {
      const entity = opening.type
      return (
        <RecordCard
          entity={entity}
          id={opening.id}
          copyOf={'copyOf' in opening ? opening.copyOf : undefined}
          group={'group' in opening ? opening.group : undefined}
          openItem={openItem}
          onClose={here.close}
          onCopy={(id) => here.open({ type: entity, id: null, copyOf: id })}
        />
      )
    }
    case 'receipt':
    case 'issue':
    case 'transfer':
    case 'opening': {
      const kind = opening.type
      return opening.id === null || 'draft' in opening ? (
        <StockPostingForm kind={kind} draftId={opening.id} openItem={openItem} onClose={here.close} kept={opening.kept} />
      ) : (
        <StockDocumentView
          kind={kind}
          id={opening.id}
          openItem={openItem}
          onCreate={() => here.open({ type: kind, id: null })}
          onClose={here.close}
        />
      )
    }
  }

  // A return being made starts on the form of the invoice it is for.
  const returnOf = 'returnOf' in opening ? opening.returnOf : undefined
  return (
    <InvoiceForm
      kept={opening.kept}
      id={returnOf ?? opening.id}
      copyOf={'copyOf' in opening ? (opening.copyOf ?? null) : null}
      startPanel={returnOf === undefined ? undefined : 'creditNote'}
      onClose={here.close}
      onOpenOrder={(id) => here.open({ type: 'order', id })}
      onOpenVatSettings={() => openItem('settings', 'settings.company', 'tax')}
    />
  )
}
