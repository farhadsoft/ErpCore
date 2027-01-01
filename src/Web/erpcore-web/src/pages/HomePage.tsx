import { useState } from 'react'
import { useIntl } from 'react-intl'
import { useAuth } from '../auth/AuthProvider'
import { SectionIcon } from '../components/icons'
import { FirstDayCard } from '../home/FirstDayCard'
import { TodayCard } from '../home/TodayCard'
import { MOST_USED_LIMIT, mostUsed, pinnedWith, readUsage, saveUsage } from '../home/mostUsed'
import { useDisplayFormat } from '../i18n/displayFormat'
import { formatDate } from '../i18n/format'
import { message, type MessageKey } from '../i18n/locale'
import { firstLiveItem, isCashier } from '../navigation'
import { useNavigation } from '../useNavigation'
import { EmptyState } from '../components/states'
import { useCompanyToday } from '../today'
import { KeptStrips } from '../kept/KeptStrips'
import { CashierHome } from './CashierHome'

/** The screens "Most used" suggests while it is empty: sales documents, customers and the key figures. */
const START_HERE = ['sales.documents', 'sales.customers', 'reports.dashboard']

type HomeProps = {
  userId?: string
  tenantId?: string
  onOpen: (sectionId: string, itemId: string, recordId?: string) => void
  /** Runs the opening of a line of the start list. */
  onStep?: (open: () => void) => void
}

/** Home: the cashier's own first screen (GH #1640), everyone else's the sections of the program. */
export function HomePage(props: HomeProps) {
  const { user } = useAuth()
  return isCashier(user) ? <CashierHome onOpen={props.onOpen} /> : <SectionsHome {...props} />
}

/**
 * "Əsas" (UI redesign v1, Home.dc.html): every section with its functions, and the user's most used screens. The only
 * figures are today's; the others are under Hesabatlar > Göstəricilər.
 */
function SectionsHome({ userId, tenantId, onOpen, onStep }: HomeProps) {
  const intl = useIntl()
  const t = (key: MessageKey, values?: Record<string, string | number>) => intl.formatMessage(message(key), values)
  const format = useDisplayFormat()
  const today = useCompanyToday()
  // Everything on Home comes from the menu the member may see: the section cards, the most-used list and the shortcut list.
  const { sections, items } = useNavigation()
  const sectionOf = new Map<string, MessageKey>(
    sections.flatMap((section) => section.groups.flatMap((group) => group.items.map((item) => [item.id, section.label] as const))),
  )
  const [usage, setUsage] = useState(() => readUsage(userId, tenantId))
  const [editing, setEditing] = useState(false)
  const listed = mostUsed(usage, items)

  function pin(pinned: string[] | null) {
    const next = { ...usage, pinned: pinned && pinnedWith(pinned, usage, items) }
    setUsage(next)
    saveUsage(next, userId, tenantId)
  }

  function move(index: number, step: -1 | 1) {
    const next = [...listed]
    ;[next[index], next[index + step]] = [next[index + step], next[index]]
    pin(next)
  }

  // Where a first visit can begin: the screens a new company opens first, when its menu has them and the member may see them.
  const start = START_HERE.flatMap((itemId) => {
    const section = sections.find((candidate) => candidate.groups.some((group) => group.items.some((item) => item.id === itemId)))
    const item = items.find((candidate) => candidate.id === itemId)
    return section && item && item.dest !== undefined ? [{ ...item, sectionId: section.id }] : []
  })

  const nameOf = (itemId: string) => {
    const item = items.find((candidate) => candidate.id === itemId)
    return item ? t(item.label) : itemId
  }

  // Two screens of the same name (Products in two sections) are one choice, and neither is offered while one is listed.
  const listedNames = new Set(items.filter((item) => listed.includes(item.id)).map((item) => item.label))
  const addable = items.filter(
    (item, index) =>
      item.dest !== undefined &&
      !listedNames.has(item.label) &&
      items.findIndex((other) => other.label === item.label) === index,
  )

  return (
    <section className="home">
      <div className="home-heading">
        <h2>{t('nav.window.home')}</h2>
        <span className="muted">{t('home.subtitle')}</span>
        <span className="home-date">{formatDate(today, format)}</span>
      </div>
      <KeptStrips />
      <FirstDayCard userId={userId} tenantId={tenantId} today={today} items={items} onOpen={onOpen} onStep={onStep} />
      <TodayCard onOpen={onOpen} />
      <div className="home-columns">
        <div className="home-sections">
          {sections.map((section, index) => (
            <article key={section.id} className="home-card" aria-labelledby={`home-${section.id}`}>
              <header className="home-card-heading">
                <span className="home-card-icon">
                  <SectionIcon id={section.id} />
                </span>
                <h3 id={`home-${section.id}`}>
                  {/* A section in the menu always holds a screen (GH #883). */}
                  <button type="button" className="home-link" onClick={() => onOpen(section.id, firstLiveItem(section)!.id)}>
                    {t(section.label)}
                  </button>
                </h3>
                <kbd>{`Alt+${index + 1}`}</kbd>
              </header>
              {section.groups.map((group) => (
                <div key={group.id} className="home-group">
                  <h4>{t(group.label)}</h4>
                  <ul>
                    {group.items.map((item) => (
                      <li key={item.id}>
                        <button type="button" className="home-link" onClick={() => onOpen(section.id, item.id)}>
                          {t(item.label)}
                        </button>
                      </li>
                    ))}
                  </ul>
                </div>
              ))}
            </article>
          ))}
        </div>

        <aside className="home-used" aria-labelledby="home-used-title">
          <header className="home-used-heading">
            <h3 id="home-used-title">{t('home.used.title')}</h3>
            <button type="button" className="journal-button" aria-pressed={editing} onClick={() => setEditing(!editing)}>
              {t(editing ? 'home.used.done' : 'home.used.edit')}
            </button>
          </header>
          {listed.length === 0 && (
            <EmptyState title={t('home.used.empty')} hint={start.length > 0 ? t('home.used.start') : undefined}>
              {start.map((item) => (
                <button key={item.id} type="button" className="journal-button" onClick={() => onOpen(item.sectionId, item.id)}>
                  {t(item.label)}
                </button>
              ))}
            </EmptyState>
          )}
          <ol>
            {listed.map((itemId, index) => {
              const sectionLabel = sectionOf.get(itemId)
              const section = sections.find((candidate) => candidate.label === sectionLabel)
              if (!section || !sectionLabel) return null
              const name = nameOf(itemId)
              return (
                <li key={itemId}>
                  <button type="button" className="home-link home-used-open" onClick={() => onOpen(section.id, itemId)}>
                    <span>{name}</span>
                    <span className="muted">{t(sectionLabel)}</span>
                  </button>
                  {editing && (
                    <span className="home-used-actions">
                      <button
                        type="button"
                        className="journal-button"
                        aria-label={t('home.used.up', { name })}
                        disabled={index === 0}
                        onClick={() => move(index, -1)}
                      >
                        ↑
                      </button>
                      <button
                        type="button"
                        className="journal-button"
                        aria-label={t('home.used.down', { name })}
                        disabled={index === listed.length - 1}
                        onClick={() => move(index, 1)}
                      >
                        ↓
                      </button>
                      <button
                        type="button"
                        className="journal-button"
                        aria-label={t('home.used.remove', { name })}
                        onClick={() => pin(listed.filter((other) => other !== itemId))}
                      >
                        ×
                      </button>
                    </span>
                  )}
                </li>
              )
            })}
          </ol>
          {editing && (
            <div className="home-used-tools">
              {listed.length < MOST_USED_LIMIT && (
                <select
                  aria-label={t('home.used.add')}
                  value=""
                  onChange={(event) => event.target.value && pin([...listed, event.target.value])}
                >
                  <option value="">{t('home.used.add')}</option>
                  {addable.map((item) => (
                    <option key={item.id} value={item.id}>
                      {t(item.label)}
                    </option>
                  ))}
                </select>
              )}
              {usage.pinned && (
                <button type="button" className="journal-button" onClick={() => pin(null)}>
                  {t('home.used.reset')}
                </button>
              )}
            </div>
          )}
          <p className="muted">{t('home.used.note')}</p>
        </aside>
      </div>
    </section>
  )
}
