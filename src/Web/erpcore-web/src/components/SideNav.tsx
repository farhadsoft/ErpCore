import { useIntl } from 'react-intl'
import { message } from '../i18n/locale'
import type { NavItem } from '../navigation'
import { useNavigation } from '../useNavigation'
import { moveFocus } from './arrowKeys'
import { SoonButton } from './Soon'

type SideNavProps = {
  /** The section's id; the member's menu holds the section, or the sub-menu is empty. */
  sectionId: string
  /** The current item's id, or null when none of this section's items is open. */
  itemId: string | null
  onNavigate: (item: NavItem) => void
}

/**
 * The sub-menu of the active section (the mockup's left column): items in groups. A live item opens its screen and carries
 * `aria-current` when open; an item whose screen does not exist yet is `aria-disabled` with the "Tezliklə" hint, in its place and
 * reachable with the keyboard. Group titles are sentence case. Every label comes from the catalogs.
 */
export function SideNav({ sectionId, itemId, onNavigate }: SideNavProps) {
  const intl = useIntl()
  const section = useNavigation().sections.find((candidate) => candidate.id === sectionId)
  if (!section) return null

  return (
    <aside className="side-nav">
      <nav
        aria-label={intl.formatMessage(message('nav.submenu'))}
        onKeyDown={(event) => moveFocus(event, 'vertical')}
      >
        {section.groups.map((group) => (
          <div className="nav-group" key={group.id} role="group" aria-label={intl.formatMessage(message(group.label))}>
            <div className="nav-group-title" aria-hidden="true">
              {intl.formatMessage(message(group.label))}
            </div>
            <ul>
              {group.items.map((item) => (
                <li key={item.id}>
                  {item.dest === undefined ? (
                    <SoonButton className="nav-item">{intl.formatMessage(message(item.label))}</SoonButton>
                  ) : (
                    <button
                      type="button"
                      className="nav-item"
                      aria-current={item.id === itemId ? 'page' : undefined}
                      onClick={() => onNavigate(item)}
                    >
                      {intl.formatMessage(message(item.label))}
                    </button>
                  )}
                </li>
              ))}
            </ul>
          </div>
        ))}
      </nav>
    </aside>
  )
}
