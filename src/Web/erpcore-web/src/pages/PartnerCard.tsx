import { useCallback, useState, type ReactNode } from 'react'
import { useIntl } from 'react-intl'
import { ProductActions } from '../catalog/ProductActions'
import { MetadataForm } from '../components/MetadataForm'
import { usePhone } from '../components/usePhone'
import { message, type MessageKey } from '../i18n/locale'
import { useRetailBuyers } from '../documents/useRetailBuyers'
import { activeFields, pick } from '../metadata/fields'
import type { EntityDefinition, FieldErrors, RecordView } from '../metadata/types'
import { PartyDetails } from '../parties/PartyDetails'
import { retailBuyer, shopOfBuyer } from '../sales/retail'
import { CustomerDebtSum } from '../tills/CustomerDebtSum'

/** The partner card's two columns (PartnerCard.dc.html) for a definition without a form layout. */
const CARD_COLUMNS = [
  ['name', 'kind', 'taxId', 'country'],
  ['group', 'email', 'phone', 'creditLimit', 'isActive'],
]

function cardLayout(definition: EntityDefinition, extraTitle: string): EntityDefinition {
  // A company's own layout (set_form_layout, ADR-0008) wins; what it does not place makes one more column.
  const columns = definition.form?.layout ?? CARD_COLUMNS.map((fields) => ({ fields }))
  const placed = new Set(columns.flatMap((column) => column.fields))
  const extra = activeFields(definition)
    .map((field) => field.name)
    .filter((name) => !placed.has(name))
  const layout = [...columns, ...(extra.length > 0 ? [{ title: { en: extraTitle }, fields: extra }] : [])]
  return { ...definition, form: { layout } }
}

/** A customer or a supplier: the record's buttons and fields, then its addresses and contact persons side by side. */
export function PartnerCard({
  role,
  definition,
  record,
  formKey,
  form,
  notices,
  typed,
  onTyped,
  onCopy,
  onClose,
  onRoleAdded,
  readOnly: withoutRight,
  addsOnly = false,
}: {
  role: 'customer' | 'supplier'
  definition: EntityDefinition
  /** Null for a new partner, which has no address book yet. */
  record: RecordView | null
  formKey: string
  form: {
    initial?: Record<string, unknown>
    fieldErrors: FieldErrors
    onSubmit: (data: Record<string, unknown>, submitter?: string) => void
    busy: boolean
    locale: string
  }
  notices: ReactNode
  typed: boolean
  onTyped: () => void
  onCopy?: () => void
  onClose: () => void
  onRoleAdded: () => void
  /** The member may not write parties: the card, its addresses and contacts are shown only. */
  readOnly: boolean
  /** The member adds customers and changes none, so has no addresses to add after saving either. */
  addsOnly?: boolean
}) {
  const intl = useIntl()
  const t = (key: MessageKey, values?: Record<string, string>) => intl.formatMessage(message(key), values)
  // The party's "add as the other role" button sits in the toolbar, which is part of the form.
  const [roleSlot, setRoleSlot] = useState<HTMLElement | null>(null)
  const name = record && typeof record.data.name === 'string' ? record.data.name : ''
  // A shop's retail buyer is the server's card (ERPCO-512): anyone may look at it, nobody edits or copies it.
  const { buyers } = useRetailBuyers()
  const buyer = retailBuyer(buyers, record?.id)
  const readOnly = withoutRight || buyer !== undefined
  // On a phone the card of a customer who owes opens on the debt: what is collected, not what is typed (ERPCO-942). It is
  // decided once, when the debt is first read: a card that is being typed on, or was just paid, does not change under the hand.
  const onPhone = usePhone()
  const [decided, setDecided] = useState<{ id: string; lead: boolean } | null>(null)
  const id = record?.id ?? ''
  const owes = useCallback(() => setDecided((was) => (was?.id === id ? was : { id, lead: !typed })), [id, typed])
  const lead = onPhone && decided?.id === id && decided.lead
  const [detailsOpen, setDetailsOpen] = useState(false)
  const [listsOpen, setListsOpen] = useState(false)
  const [tableSlot, setTableSlot] = useState<HTMLElement | null>(null)
  const phoneNumber = record && typeof record.data.phone === 'string' ? record.data.phone.trim() : ''
  // Two numbers in one field would dial as one that does not exist: the first is called.
  const dialled = phoneNumber.split(/[,;/]/)[0].replace(/[^+\d]/g, '')

  const debt = role === 'customer' && record && (
    <CustomerDebtSum
      key={`debt:${record.id}`}
      customerId={record.id}
      onOwes={owes}
      lead={lead ? { detailsOpen, onClose, tableSlot } : undefined}
    />
  )
  const fold = (label: MessageKey, open: boolean, toggle: (open: boolean) => void) => (
    <button key={label} type="button" className="card-fold-toggle" aria-expanded={open} onClick={() => toggle(!open)}>
      {t(label)}
    </button>
  )

  return (
    <section className="records journal product-card partner-card">
      <div className="journal-heading">
        {/* A new card is headed as its window's tab is: the whole phrase is translated, not built around the entity's label. */}
        <h2>{name || (record ? t('record.title.edit', { name: pick(definition.label, form.locale) }) : t(`nav.document.new.${role}`))}</h2>
        {!lead && <span className="role-badge">{t(`partner.role.${role}`)}</span>}
        {(!record || typed) && <span className="tag">{t('form.unsaved')}</span>}
        {!lead && <span className="muted">{t(`partner.catalog.${role}`)}</span>}
        {lead && dialled && (
          <a className="journal-button partner-call" href={`tel:${dialled}`}>
            {t('partner.call')}
          </a>
        )}
      </div>
      {lead && phoneNumber && <p className="muted partner-phone">{phoneNumber}</p>}
      {notices}
      {lead && debt}
      {lead && fold('partner.details', detailsOpen, setDetailsOpen)}
      {/* Folded, not taken away: what was typed in it stays. */}
      <div key="details" className="card-fold" hidden={lead && !detailsOpen}>
        <MetadataForm
          key={formKey}
          definition={cardLayout(definition, t('partner.extraFields'))}
          {...form}
          className="card-form"
          readOnly={readOnly}
          onChanged={onTyped}
          lead={buyer && <p className="state-locked">{t('retail.card.locked', { shop: shopOfBuyer(buyer) })}</p>}
          actions={<ProductActions busy={form.busy} readOnly={readOnly} onCopy={buyer ? undefined : onCopy} onClose={onClose} extra={<span ref={setRoleSlot} className="role-slot" />} />}
        />
      </div>
      {!lead && debt}
      {lead && fold('partner.lists', listsOpen, setListsOpen)}
      <div key="lists" className="card-fold" hidden={lead && !listsOpen}>
        {lead && <div ref={setTableSlot} />}
        {record ? (
          <PartyDetails
            key={record.id}
            partyId={record.id}
            country={typeof record.data.country === 'string' ? record.data.country : ''}
            onRoleAdded={onRoleAdded}
            roleSlot={roleSlot}
            readOnly={readOnly}
          />
        ) : (
          !addsOnly && <p className="muted">{t('partner.saveFirst')}</p>
        )}
      </div>
    </section>
  )
}
