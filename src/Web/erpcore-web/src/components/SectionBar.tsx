import { useIntl } from 'react-intl'
import { message } from '../i18n/locale'
import type { Section } from '../navigation'
import { useNavigation } from '../useNavigation'
import { moveFocus } from './arrowKeys'
import { useShellKey } from './shellKeys'

type SectionBarProps = {
  /** The active section's id, or null on Home ("Əsas" is current there). */
  sectionId: string | null
  onPick: (section: Section) => void
  onHome: () => void
}

/**
 * The section menu in the header: home ("Əsas"), then the sections the member may see (five of the design's six until Cash and bank has a screen), Alt+1 … Alt+5. The active one carries
 * `aria-current`; a click opens the section's first live item (the shell decides what that is). The arrows move between entries,
 * Enter and Space press.
 */
export function SectionBar({ sectionId, onPick, onHome }: SectionBarProps) {
  const intl = useIntl()
  const { sections } = useNavigation()

  // Alt and a digit opens that section. `code`, not `key`: with Alt some layouts type another character. AltGr arrives with Ctrl.
  useShellKey((event) => {
    if (!event.altKey || event.ctrlKey || event.metaKey || event.shiftKey) return false
    const digit = /^Digit([1-9])$/.exec(event.code)?.[1]
    const section = digit === undefined ? undefined : sections[Number(digit) - 1]
    // On a Mac, Option+digit types a character (German Option+5 is "["): a text field keeps it.
    const typing = event.target instanceof Element && event.target.closest('input, textarea, [contenteditable]') !== null
    if (typing && event.key !== digit) return false
    if (section) onPick(section)
    return section !== undefined
  })

  return (
    <nav
      className="section-bar"
      aria-label={intl.formatMessage(message('nav.sections'))}
      onKeyDown={(event) => moveFocus(event, 'horizontal')}
    >
      <button type="button" className="section-item" aria-current={sectionId === null ? 'page' : undefined} onClick={onHome}>
        {intl.formatMessage(message('nav.window.home'))}
      </button>
      {sections.map((section) => (
        <button
          key={section.id}
          type="button"
          className="section-item"
          aria-current={section.id === sectionId ? 'page' : undefined}
          onClick={() => onPick(section)}
        >
          {intl.formatMessage(message(section.label))}
        </button>
      ))}
    </nav>
  )
}
