import { useContext, useRef, useState } from 'react'
import { useIntl } from 'react-intl'
import { useAuth } from '../auth/AuthProvider'
import { can, ownWarehouses } from '../auth/session'
import { DocumentsContext } from '../components/documentWindows'
import { useDisplayFormat } from '../i18n/displayFormat'
import { formatDate } from '../i18n/format'
import { message, type MessageKey } from '../i18n/locale'
import { useWarehouses } from '../inventory/useWarehouses'
import { KeptStrips } from '../kept/KeptStrips'
import { ActionKeys } from '../sales/actionKeys'
import type { CustomerPayment } from '../tills/customerDebt'
import { DebtPaid } from '../tills/DebtPaid'
import { TakeDebtPayment } from '../tills/TakeDebtPayment'
import { useCompanyToday } from '../today'
import { useNavigation } from '../useNavigation'

/**
 * The cashier's "Əsas" (GH #1640): the three things of a day at the counter as large buttons, each shown with its right, and
 * under them the rest of the member's menu as small links. No figures.
 */
export function CashierHome({ onOpen }: { onOpen: (sectionId: string, itemId: string) => void }) {
  const intl = useIntl()
  const t = (key: MessageKey) => intl.formatMessage(message(key))
  const { user } = useAuth()
  const format = useDisplayFormat()
  const today = useCompanyToday()
  const documents = useContext(DocumentsContext)
  const { sections } = useNavigation()
  const own = ownWarehouses(user, useWarehouses().filter((warehouse) => warehouse.isActive))
  const [keys] = useState(() => new ActionKeys())
  const [taking, setTaking] = useState(false)
  const [paid, setPaid] = useState<{ payment: CustomerPayment; customer: string } | null>(null)

  // The payment window replaces the choice, so neither knows where the keyboard came from: the button takes it back.
  const pay = useRef<HTMLButtonElement>(null)
  const toPay = () => requestAnimationFrame(() => pay.current?.focus())
  const done = () => {
    setTaking(false)
    toPay()
  }

  // A name the menu has in several sections is listed once, in the first of them; the day total is a button above.
  const named = new Set<string>(can(user, 'payments.read') ? [t('dayTotal.tab')] : [])
  const rest = sections.flatMap((section) => {
    const links = section.groups
      .flatMap((group) => group.items)
      .flatMap((item) => {
        const name = t(item.label)
        if (item.dest === undefined || named.has(name)) return []
        named.add(name)
        return [{ id: item.id, name }]
      })
    return links.length > 0 ? [{ ...section, links }] : []
  })

  return (
    <section className="home home-cashier">
      <div className="home-heading">
        <h2>{t('nav.window.home')}</h2>
        {own.length === 1 && <span className="muted">{own[0].name}</span>}
        <span className="home-date">{formatDate(today, format)}</span>
      </div>
      {paid && (
        <DebtPaid
          paid={paid.payment}
          customer={paid.customer}
          focusClose
          onClose={() => {
            setPaid(null)
            toPay()
          }}
        />
      )}
      {/* What was left half-made stands above the buttons (decision 222). */}
      <KeptStrips />
      <div className="home-cashier-actions">
        {can(user, 'sales.write') && can(user, 'sales.read') && (
          <button type="button" autoFocus className="home-cashier-action primary" onClick={() => documents?.open({ type: 'invoice', id: null })}>
            <span className="home-cashier-name">{t('home.cashier.sell')}</span>
            <span className="home-cashier-note">{t('home.cashier.sell.note')}</span>
          </button>
        )}
        {can(user, 'payments.write') && can(user, 'payments.read') && can(user, 'parties.read') && (
          <button
            ref={pay}
            type="button"
            className="home-cashier-action"
            onClick={() => {
              setPaid(null)
              setTaking(true)
            }}
          >
            <span className="home-cashier-name">{t('debt.pay.title')}</span>
            <span className="home-cashier-note">{t('home.cashier.pay.note')}</span>
          </button>
        )}
        {can(user, 'payments.read') && (
          <button type="button" className="home-cashier-action" onClick={() => onOpen('sales', 'sales.dayTotal')}>
            <span className="home-cashier-name">{t('dayTotal.tab')}</span>
            <span className="home-cashier-note">{t('home.cashier.day.note')}</span>
          </button>
        )}
      </div>
      <div className="home-cashier-menu">
        {rest.map((section) => (
          <div key={section.id} className={section.links.length > 3 ? 'home-group long' : 'home-group'}>
            <h3>{t(section.label)}</h3>
            <ul>
              {section.links.map((link) => (
                <li key={link.id}>
                  <button type="button" className="home-link" onClick={() => onOpen(section.id, link.id)}>
                    {link.name}
                  </button>
                </li>
              ))}
            </ul>
          </div>
        ))}
      </div>
      {taking && (
        <TakeDebtPayment
          keys={keys}
          onClose={done}
          onPaid={(payment, customer) => {
            // The notice takes the cursor.
            setTaking(false)
            setPaid({ payment, customer })
          }}
        />
      )}
    </section>
  )
}
