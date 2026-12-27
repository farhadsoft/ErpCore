import type { ReactNode } from 'react'
import { ToggleButton, ToggleButtonGroup } from 'react-aria-components'
import { useIntl } from 'react-intl'
import { SessionBar } from '../auth/SessionBar'
import type { SessionUser } from '../auth/session'
import { LOCALE_NAMES, OFFERED_LOCALES, message, type Locale } from '../i18n/locale'
import { useLocaleChoice } from '../i18n/LocaleProvider'
import type { Section } from '../navigation'
import type { ThemeChoice } from '../theme'
import { BrandLogo } from './icons'
import { SearchBox } from './SearchBox'

type TopBarProps = {
  user: SessionUser | null
  themeChoice: ThemeChoice
  onChooseTheme: (choice: ThemeChoice) => void
  /** Opens Home: the product name is one of its two entries ("Əsas" in the section menu is the other). */
  onHome: () => void
  /** The member's own menu: the search box finds its places and offers only what they can open. */
  menuTree: readonly Section[]
  /** Opens what a search hit stands for. */
  onOpenRecord: (sectionId: string, itemId: string, recordId?: string) => void
  /** Opens the AI assistant; absent for a user who may not use it, and then there is no button. */
  onAssistant?: () => void
  /** The section menu, placed after the logo. */
  sections?: ReactNode
  /** The company switcher, placed before the language switch; the shell passes it in so the bar holds no session logic. */
  companySwitcher?: ReactNode
  /** The phone menu's button and drawer, first in the bar; CSS shows the button at phone width only. */
  menu?: ReactNode
}

/**
 * The dark header: the logo (opens Home), the section menu, the search box, the AI button (only for a user the
 * assistant answers), the company switcher, the language switch and the user menu. The switch is one labelled single-choice group (assistive
 * technology hears a radio group, arrows move between languages); each choice shows its code and is named by the language's own
 * name, in that language. Only the offered locales are listed (Ukrainian waits for its native review).
 */
export function TopBar({ user, themeChoice, onChooseTheme, onHome, menuTree, onOpenRecord, onAssistant, sections, companySwitcher, menu }: TopBarProps) {
  const intl = useIntl()

  return (
    <header className="topbar">
      <div className="topbar-start">
        {menu}
        {/* The page's heading. Beside the button, not inside it: a button's content is not announced as a heading. */}
        {/* eslint-disable-next-line formatjs/no-literal-string-in-jsx */}
        <h1 className="visually-hidden">ErpCore</h1>
        <button type="button" className="brand-button" onClick={onHome} aria-label={intl.formatMessage(message('nav.home'))}>
          <BrandLogo />
        </button>
      </div>
      {sections}
      <div className="topbar-end">
        {user && <SearchBox menu={menuTree} onOpen={onOpenRecord} />}
        {onAssistant && (
          <button type="button" className="topbar-ai" onClick={onAssistant}>
            {intl.formatMessage(message('nav.assistant'))}
          </button>
        )}
        {companySwitcher}
        <LanguageSwitch />
        <SessionBar user={user} themeChoice={themeChoice} onChooseTheme={onChooseTheme} />
      </div>
    </header>
  )
}

/** The language switch: one labelled single-choice group, each choice its code and named in its own language. */
export function LanguageSwitch() {
  const intl = useIntl()
  const { locale, choose } = useLocaleChoice()

  return (
    <ToggleButtonGroup
      className="seg"
      aria-label={intl.formatMessage(message('topbar.language'))}
      selectionMode="single"
      disallowEmptySelection
      selectedKeys={[locale]}
    >
      {OFFERED_LOCALES.map((option: Locale) => (
        <ToggleButton
          key={option}
          id={option}
          className="seg-choice"
          aria-label={LOCALE_NAMES[option]}
          lang={option}
          // Not the group's selection change: going back to the language on screen, while another still loads, changes no selection.
          onPress={() => void choose(option)}
        >
          {option.toUpperCase()}
        </ToggleButton>
      ))}
    </ToggleButtonGroup>
  )
}
