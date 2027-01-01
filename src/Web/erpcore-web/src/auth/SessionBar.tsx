import { useRef, useState } from 'react'
import {
  Button,
  Header,
  Menu,
  MenuItem,
  MenuSection,
  MenuTrigger,
  Popover,
  Separator,
  type Key,
  type Selection,
} from 'react-aria-components'
import { useIntl } from 'react-intl'
import { ChevronUpDown } from '../components/icons'
import { LeaveDialog } from '../components/LeaveDialog'
import { forgetKept } from '../kept/keptForm'
import { message } from '../i18n/locale'
import type { ThemeChoice } from '../theme'
import { hasUnsavedChanges } from '../unsaved'
import { readCookie } from './session'
import type { SessionUser } from './session'
import { forgetEmployeeChoices } from '../employees/memory'
import { forgetWarehouses } from '../inventory/lastWarehouse'

type SessionBarProps = {
  user: SessionUser | null
  themeChoice: ThemeChoice
  onChooseTheme: (choice: ThemeChoice) => void
}

const THEME_CHOICES = [
  { id: 'light', label: 'theme.light', glyph: '☀' },
  { id: 'dark', label: 'theme.dark', glyph: '☾' },
  { id: 'auto', label: 'theme.auto', glyph: '◐' },
] as const satisfies readonly { id: ThemeChoice; label: string; glyph: string }[]

/**
 * The user menu in the top bar: a button with the email's first letter and the email (the session carries no display name or role,
 * so none is shown), opening a menu with the theme (Light, Dark, Auto as one single-choice section) and Log out. Arrows move, Esc
 * closes and focus returns to the button. Log out posts the hidden form with the antiforgery token, like any other state change,
 * after asking when a form holds unsaved work.
 */
export function SessionBar({ user, themeChoice, onChooseTheme }: SessionBarProps) {
  const intl = useIntl()
  const logout = useRef<HTMLFormElement>(null)
  const [asking, setAsking] = useState(false)
  const token = readCookie('XSRF-TOKEN')

  if (!user) return null

  function chooseTheme(keys: Selection) {
    if (keys === 'all') return
    const [next] = keys
    if (next === 'light' || next === 'dark' || next === 'auto') onChooseTheme(next)
  }

  function signOut() {
    setAsking(false)
    // The next person on a shared device does not inherit the name or the warehouse chosen on documents.
    forgetEmployeeChoices()
    forgetWarehouses()
    if (user) forgetKept(user.userId)
    logout.current?.requestSubmit()
  }

  function act(key: Key) {
    if (key !== 'signOut') return
    if (hasUnsavedChanges()) setAsking(true)
    else signOut()
  }

  const themeLabel = intl.formatMessage(message('theme.label'))

  return (
    <>
      <MenuTrigger>
        <Button className="user" aria-label={intl.formatMessage(message('user.menu'), { email: user.email })}>
          {/* The letter is drawn by the style sheet: as text it would stand before the email, which the name holds (GH #931). */}
          <span className="avatar" aria-hidden="true" data-initial={user.email.charAt(0).toLocaleUpperCase(intl.locale)} />
          <span className="user-name">{user.email}</span>
          <ChevronUpDown />
        </Button>
        <Popover className="menu-popover" placement="bottom end">
          <Menu className="menu" onAction={act}>
            <MenuSection
              className="menu-section"
              aria-label={themeLabel}
              selectionMode="single"
              disallowEmptySelection
              selectedKeys={[themeChoice]}
              onSelectionChange={chooseTheme}
            >
              <Header className="menu-header">{themeLabel}</Header>
              {THEME_CHOICES.map((choice) => {
                const label = intl.formatMessage(message(choice.label))
                return (
                  <MenuItem key={choice.id} id={choice.id} className="menu-item" textValue={label}>
                    <span aria-hidden="true">{choice.glyph}</span>
                    <span>{label}</span>
                  </MenuItem>
                )
              })}
            </MenuSection>
            <Separator className="menu-separator" />
            <MenuItem id="signOut" className="menu-item">
              {intl.formatMessage(message('user.signOut'))}
            </MenuItem>
          </Menu>
        </Popover>
      </MenuTrigger>
      {asking && (
        <LeaveDialog
          onLeave={signOut}
          onStay={() => setAsking(false)}
        />
      )}
      <form ref={logout} method="post" action="/bff/logout" hidden>
        <input type="hidden" name="__RequestVerificationToken" value={token ?? ''} />
      </form>
    </>
  )
}
