import { createContext, useContext, useEffect, useState, type ReactNode } from 'react'
import { Button, Dialog, Modal, ModalOverlay } from 'react-aria-components'
import { useIntl } from 'react-intl'
import { message } from '../i18n/locale'
import type { NavItem, Section } from '../navigation'
import { useNavigation } from '../useNavigation'
import { BrandLogo, ChevronDown, ChevronRight, Close, MenuIcon } from './icons'
import { SideNav } from './SideNav'

type PhoneMenuProps = {
  /** The active section's id, or null on Home; its list is open when the menu opens. */
  sectionId: string | null
  itemId: string | null
  onHome: () => void
  onNavigate: (section: Section, item: NavItem) => void
  companySwitcher?: ReactNode
  /** The open windows; whatever is picked or closed there closes the menu first. */
  windows: (close: () => void) => ReactNode
  /** The language switch and the user menu, and the assistant for who has it. */
  footer: (close: () => void) => ReactNode
}

/**
 * What a part of the menu says while it must not be closed: the company switcher, from the moment it moves the session until
 * its question is answered. Closing the menu unmounts the part, and with it the question about work typed meanwhile.
 */
const HoldMenu = createContext<(held: boolean) => void>(() => {})

/** Keeps the phone menu open while `held` is true; outside the menu it does nothing. */
export function useHoldMenu(held: boolean): void {
  const hold = useContext(HoldMenu)
  useEffect(() => {
    hold(held)
    return () => hold(false)
  }, [hold, held])
}

/**
 * The shell's menu on a phone (UI redesign v1, step 10): the header keeps the logo and the search, and everything else it
 * holds on a wide screen is here. The button is only shown at phone width (CSS).
 */
export function PhoneMenu({ sectionId, itemId, onHome, onNavigate, companySwitcher, windows, footer }: PhoneMenuProps) {
  const intl = useIntl()
  const { sections } = useNavigation()
  const [open, setOpen] = useState(false)
  const [expanded, setExpanded] = useState<string | null>(sectionId)
  const [held, setHeld] = useState(false)
  const title = intl.formatMessage(message('nav.menu'))
  // A pick in the menu closes it too, but not while a part holds it open.
  const close = () => {
    if (!held) setOpen(false)
  }

  return (
    <>
      <Button
        className="phone-menu-button"
        aria-label={title}
        onPress={() => {
          setExpanded(sectionId)
          setOpen(true)
        }}
      >
        <MenuIcon />
      </Button>
      <ModalOverlay
        className="phone-menu-overlay"
        isOpen={open}
        onOpenChange={setOpen}
        isDismissable={!held}
        isKeyboardDismissDisabled={held}
      >
        <Modal className="phone-menu">
          <Dialog className="phone-menu-dialog" aria-label={title}>
            <div className="phone-menu-head">
              <BrandLogo />
              <Button className="phone-menu-close" aria-label={intl.formatMessage(message('form.close'))} isDisabled={held} onPress={close}>
                <Close />
              </Button>
            </div>
            {companySwitcher && (
              <div className="phone-menu-company">
                <HoldMenu.Provider value={setHeld}>{companySwitcher}</HoldMenu.Provider>
              </div>
            )}
            <nav aria-label={intl.formatMessage(message('nav.sections'))}>
              <button
                type="button"
                className="phone-menu-section"
                aria-current={sectionId === null ? 'page' : undefined}
                onClick={() => {
                  close()
                  onHome()
                }}
              >
                {intl.formatMessage(message('nav.window.home'))}
              </button>
              {sections.map((section) => {
                const shown = expanded === section.id
                return (
                  <div key={section.id}>
                    <button
                      type="button"
                      className="phone-menu-section"
                      aria-expanded={shown}
                      data-current={section.id === sectionId || undefined}
                      onClick={() => setExpanded(shown ? null : section.id)}
                    >
                      {intl.formatMessage(message(section.label))}
                      {shown ? <ChevronDown /> : <ChevronRight />}
                    </button>
                    {shown && (
                      <SideNav
                        sectionId={section.id}
                        itemId={itemId}
                        onNavigate={(item) => {
                          close()
                          onNavigate(section, item)
                        }}
                      />
                    )}
                  </div>
                )
              })}
            </nav>
            <div className="phone-menu-windows">{windows(close)}</div>
            <div className="phone-menu-foot">{footer(close)}</div>
          </Dialog>
        </Modal>
      </ModalOverlay>
    </>
  )
}
