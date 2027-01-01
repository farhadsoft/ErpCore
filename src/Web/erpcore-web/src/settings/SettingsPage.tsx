import { useId, useState, useSyncExternalStore } from 'react'
import { useIntl } from 'react-intl'
import { useAuth } from '../auth/AuthProvider'
import { can, isLimited } from '../auth/session'
import { moveFocus } from '../components/arrowKeys'
import { LeaveDialog } from '../components/LeaveDialog'
import { message, type MessageKey } from '../i18n/locale'
import type { SettingsTab } from '../navigation'
import { subscribeUnsavedChanges, useWindowUnsaved } from '../unsaved'
import { CompanyTab } from './CompanyTab'
import { FormatsTab } from './FormatsTab'
import { InventoryTab } from './InventoryTab'
import { LegalTab } from './LegalTab'
import { PricesTab } from './PricesTab'
import { ProductsTab } from './ProductsTab'
import { SessionTab } from './SessionTab'
import { VatTab } from './VatTab'

/** Leads to another screen, for a tab that points at one. */
type Open = (sectionId: string, itemId: string, recordId?: string) => void

const TABS: ReadonlyArray<{ id: SettingsTab; label: MessageKey; Panel: (props: { onOpen: Open }) => React.ReactNode }> = [
  { id: 'company', label: 'nav.item.company', Panel: CompanyTab },
  { id: 'legal', label: 'settings.tab.legal', Panel: LegalTab },
  { id: 'formats', label: 'nav.item.formats', Panel: FormatsTab },
  { id: 'tax', label: 'settings.tab.tax', Panel: VatTab },
  { id: 'warehouse', label: 'settings.tab.warehouse', Panel: InventoryTab },
  { id: 'prices', label: 'settings.tab.prices', Panel: PricesTab },
  { id: 'products', label: 'settings.tab.products', Panel: ProductsTab },
  { id: 'session', label: 'settings.tab.session', Panel: SessionTab },
]

/** Only the company's administrators see the session tab: the server holds its two endpoints to this permission. */
const SESSION_PERMISSION = 'identity.company.manage'

/** Settings: one page, a tab per subject. Each tab loads and saves on its own. */
export function SettingsPage({ initialTab = 'company', onOpen = () => {} }: { initialTab?: SettingsTab; onOpen?: Open }) {
  const intl = useIntl()
  const ids = useId()
  const t = (id: MessageKey) => intl.formatMessage(message(id))
  const { user } = useAuth()
  // The host refuses the warehouse settings to a member limited to some shops (GH #620).
  const tabs = TABS.filter(
    ({ id }) => (id !== 'session' || can(user, SESSION_PERMISSION)) && (id !== 'warehouse' || !isLimited(user)),
  )
  const [tab, setTab] = useState(initialTab)
  // The tab a click asked for while this one held unsaved work.
  const [leaving, setLeaving] = useState<SettingsTab | null>(null)
  const unsaved = useSyncExternalStore(subscribeUnsavedChanges, useWindowUnsaved())
  if (leaving && !unsaved) setLeaving(null)
  // A tab this member may not see (after a company switch, say) falls back to the first.
  const { id: shown, Panel } = tabs.find((candidate) => candidate.id === tab) ?? tabs[0]

  function open(next: SettingsTab) {
    if (next !== shown && unsaved) setLeaving(next)
    else setTab(next)
  }

  return (
    <section className="settings">
      <h2>{t('nav.section.settings')}</h2>
      <div
        role="tablist"
        className="document-tabs"
        aria-label={t('nav.section.settings')}
        onKeyDown={(event) => moveFocus(event, 'horizontal')}
      >
        {tabs.map(({ id, label }) => (
          <button
            key={id}
            type="button"
            role="tab"
            id={`${ids}tab-${id}`}
            aria-selected={shown === id}
            aria-controls={`${ids}panel`}
            tabIndex={shown === id ? 0 : -1}
            onClick={() => open(id)}
          >
            {t(label)}
          </button>
        ))}
      </div>
      {leaving && (
        <LeaveDialog
          onLeave={() => {
            setLeaving(null)
            setTab(leaving)
          }}
          onStay={() => setLeaving(null)}
        />
      )}
      <div role="tabpanel" id={`${ids}panel`} aria-labelledby={`${ids}tab-${shown}`}>
        {/* Keyed by company too: after a switch nothing of the other company stays on screen. */}
        <Panel key={`${shown}:${user?.tenantId}`} onOpen={onOpen} />
      </div>
    </section>
  )
}
