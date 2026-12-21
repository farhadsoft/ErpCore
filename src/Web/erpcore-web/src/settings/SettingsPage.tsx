import { useId, useState, useSyncExternalStore } from 'react'
import { useIntl } from 'react-intl'
import { useAuth } from '../auth/AuthProvider'
import { moveFocus } from '../components/arrowKeys'
import { LeaveDialog } from '../components/LeaveDialog'
import { message, type MessageKey } from '../i18n/locale'
import type { SettingsTab } from '../navigation'
import { subscribeUnsavedChanges, useWindowUnsaved } from '../unsaved'
import { CompanyTab } from './CompanyTab'
import { FormatsTab } from './FormatsTab'
import { InventoryTab } from './InventoryTab'
import { LegalTab } from './LegalTab'
import { VatTab } from './VatTab'

const TABS: ReadonlyArray<{ id: SettingsTab; label: MessageKey; Panel: () => React.ReactNode }> = [
  { id: 'company', label: 'nav.item.company', Panel: CompanyTab },
  { id: 'legal', label: 'settings.tab.legal', Panel: LegalTab },
  { id: 'formats', label: 'nav.item.formats', Panel: FormatsTab },
  { id: 'tax', label: 'settings.tab.tax', Panel: VatTab },
  { id: 'warehouse', label: 'settings.tab.warehouse', Panel: InventoryTab },
]

/** Settings: one page, a tab per subject. Each tab loads and saves on its own. */
export function SettingsPage({ initialTab = 'company' }: { initialTab?: SettingsTab }) {
  const intl = useIntl()
  const ids = useId()
  const t = (id: MessageKey) => intl.formatMessage(message(id))
  const { user } = useAuth()
  const [tab, setTab] = useState(initialTab)
  // The tab a click asked for while this one held unsaved work.
  const [leaving, setLeaving] = useState<SettingsTab | null>(null)
  const unsaved = useSyncExternalStore(subscribeUnsavedChanges, useWindowUnsaved())
  if (leaving && !unsaved) setLeaving(null)
  const { Panel } = TABS.find((candidate) => candidate.id === tab)!

  function open(next: SettingsTab) {
    if (next !== tab && unsaved) setLeaving(next)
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
        {TABS.map(({ id, label }) => (
          <button
            key={id}
            type="button"
            role="tab"
            id={`${ids}tab-${id}`}
            aria-selected={tab === id}
            aria-controls={`${ids}panel`}
            tabIndex={tab === id ? 0 : -1}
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
      <div role="tabpanel" id={`${ids}panel`} aria-labelledby={`${ids}tab-${tab}`}>
        {/* Keyed by company too: after a switch nothing of the other company stays on screen. */}
        <Panel key={`${tab}:${user?.tenantId}`} />
      </div>
    </section>
  )
}
