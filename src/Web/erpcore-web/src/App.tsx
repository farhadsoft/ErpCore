import { Fragment, useEffect, useState, useSyncExternalStore } from 'react'
import { FormattedMessage, useIntl } from 'react-intl'
import { AuditLog } from './audit/AuditLog'
import { AuthProvider, useAuth } from './auth/AuthProvider'
import { can, isLimited } from './auth/session'
import { SessionNotice } from './auth/SessionNotice'
import { TenantSwitcher } from './auth/TenantSwitcher'
import { SectionBar } from './components/SectionBar'
import { SideNav } from './components/SideNav'
import { StatusBar } from './components/StatusBar'
import { LeaveDialog } from './components/LeaveDialog'
import { UnsavedWindowsDialog } from './components/UnsavedWindowsDialog'
import { message } from './i18n/locale'
import { LanguageSwitch, TopBar } from './components/TopBar'
import { PhoneMenu } from './components/PhoneMenu'
import { SessionBar } from './auth/SessionBar'
import type { SearchTarget } from './components/SearchBox'
import { UpdateBanner } from './components/UpdateBanner'
import { WindowPane } from './components/WindowPane'
import { WindowStrip } from './components/WindowStrip'
import { visibleWindows, windowKey, withWindow, type OpenWindow } from './components/windows'
import {
  applyTheme,
  initialChoice,
  resolveTheme,
  storeChoice,
  systemPrefersDark,
  watchSystemTheme,
  type ThemeChoice,
} from './theme'
import { STUDIO_ENTITIES, firstLiveItem, type Destination, type NavItem, type Section, type SettingsTab } from './navigation'
import { useNavigation } from './useNavigation'
import { DashboardPage } from './pages/DashboardPage'
import { EntityPage } from './pages/EntityPage'
import { PriceListsJournal, UnitsJournal, VatRatesJournal } from './journal/CatalogJournals'
import { PriceSetting } from './catalog/priceSetting/PriceSetting'
import { MovementsJournal, PaymentsJournal } from './journal/RegisterJournals'
import { SalesDocuments } from './documents/SalesDocuments'
import { SalesOrders } from './documents/SalesOrders'
import { OldPriceSales } from './documents/OldPriceSales'
import { StockLookup } from './inventory/StockLookup'
import { GoodsOnTheWay } from './inventory/GoodsOnTheWay'
import { TransferDifferences } from './inventory/TransferDifferences'
import { StockCounts } from './inventory/StockCounts'
import { OrderShipments } from './inventory/OrderShipments'
import { StockDocuments } from './inventory/StockDocuments'
import { Warehouses } from './inventory/Warehouses'
import { AccountCard, type CardChoice } from './ledger/AccountCard'
import { ChartOfAccounts } from './ledger/ChartOfAccounts'
import { PostingFailures } from './ledger/PostingFailures'
import { UnpostedDocuments } from './ledger/UnpostedDocuments'
import { recordOpen } from './home/mostUsed'
import { HomePage } from './pages/HomePage'
import { TrialBalance } from './ledger/TrialBalance'
import { Employees } from './employees/Employees'
import { ExpenseArticles } from './expenses/ExpenseArticles'
import { ExpensesJournal } from './expenses/ExpensesJournal'
import { ShopExpenses } from './expenses/ShopExpenses'
import { OpeningMoney } from './tills/OpeningMoney'
import { Payables } from './payables/Payables'
import { SupplierPayments } from './payables/SupplierPayments'
import { Tills } from './tills/Tills'
import { Members } from './members/Members'
import { IncomeByProductPage } from './pages/IncomeByProductPage'
import { SalesByProductPage } from './pages/SalesByProductPage'
import { ReportsPage } from './pages/ReportsPage'
import { StudioPage } from './pages/StudioPage'
import { CompanyFormatProvider } from './i18n/companyFormat'
import { SettingsPage } from './settings/SettingsPage'
import { notifyNavigation } from './pwa'
import { hasUnsavedChanges, subscribeUnsavedChanges, useDirtyWindows } from './unsaved'

export default function App() {
  return (
    <AuthProvider>
      <Shell />
    </AuthProvider>
  )
}

/** Where a search hit's record lives. */
const RECORD_PLACE: Record<SearchTarget['kind'], { sectionId: string; itemId: string }> = {
  customer: { sectionId: 'sales', itemId: 'sales.customers' },
  supplier: { sectionId: 'purchases', itemId: 'purchases.suppliers' },
  product: { sectionId: 'warehouse', itemId: 'warehouse.products' },
  invoice: { sectionId: 'sales', itemId: 'sales.documents' },
  credit_note: { sectionId: 'sales', itemId: 'sales.returns' },
}

type Place = { sectionId: string | null; itemId: string | null; recordId?: string; askAssistant?: boolean }

function Shell() {
  const { user } = useAuth()
  // What the member may see; every reader of the menu takes it from here or from the same hook (AC2-15).
  const menu = useNavigation()
  // The landing is the first visible live item (sales documents when permitted), or Home when the member sees none.
  const [sectionId, setSectionId] = useState<string | null>(menu.landing?.sectionId ?? null)
  const [itemId, setItemId] = useState<string | null>(menu.landing?.itemId ?? null)
  // Nothing in the app drops unsaved work without asking: whatever navigates, reloads or changes the session's company checks
  // `hasUnsavedChanges()` first (GH #76, #246, #90). The shell's clicks ask here, the company switcher asks itself.
  // What a click wanted to do to a window holding unsaved work; non-null while the question is on screen. Switching windows
  // drops nothing (GH #477), so only replacing or closing one window's screen asks, and only about that window.
  const [leaving, setLeaving] = useState<{ window: string | undefined; proceed: () => void } | null>(null)
  const [windows, setWindows] = useState<OpenWindow[]>(() => withWindow([], menu.items, menu.landing?.sectionId ?? null, menu.landing?.itemId ?? null))
  // The form can be left or saved while the question is up; then there is nothing left to ask about.
  const unsaved = useSyncExternalStore(subscribeUnsavedChanges, () => hasUnsavedChanges(leaving?.window))
  if (leaving && !unsaved) setLeaving(null)
  const [bulk, setBulk] = useState<{ keys: string[]; all: boolean } | null>(null)
  const dirtyWindows = useDirtyWindows()
  const intl = useIntl()
  const [studioEntity, setStudioEntity] = useState(STUDIO_ENTITIES[0])
  // The assistant's routes ask for the permission to manage definitions; whether one is configured is the panel's to say.
  const assistantAllowed = can(user, 'metadata.definitions.manage') && !isLimited(user)
  // The assistant was asked for and its panel has not taken the focus yet.
  const [assistantAsked, setAssistantAsked] = useState(false)
  const [themeChoice, setThemeChoice] = useState<ThemeChoice>(() => initialChoice(localStorage))
  const [prefersDark, setPrefersDark] = useState(() => systemPrefersDark())
  const theme = resolveTheme(themeChoice, prefersDark)
  // A place the menu no longer holds (the permission was lost) is not shown: the shell falls back to Home, and the stored place and
  // windows stay as they are.
  const section = menu.sections.find((candidate) => candidate.id === sectionId)
  const item = menu.items.find((candidate) => candidate.id === itemId)
  const shownSectionId = item ? (section?.id ?? null) : null
  const shownItemId = item?.id ?? null
  const shownWindows = visibleWindows(windows, menu.items)
  const current = windowKey(menu.items, itemId)
  const bulkUnsaved = bulk ? shownWindows.filter((candidate) => bulk.keys.includes(candidate.key) && dirtyWindows.has(candidate.key)) : []
  // The same when the work was saved while the question was up.
  if (bulk && bulkUnsaved.length === 0) setBulk(null)

  // Auto follows the system live; a fixed choice ignores the flip but keeps the subscription cheap and always correct.
  useEffect(() => watchSystemTheme(setPrefersDark), [])
  useEffect(() => applyTheme(theme), [theme])

  // A switch here is the app's only navigation (there is no router), and the moment a pending bundle reload may run. It is
  // reported from the click, not from an effect: an effect runs after React unmounts the old view, and a form that just went away
  // can no longer tell the watcher it held work.
  function go({ sectionId: nextSection, itemId: nextItem, recordId, askAssistant }: Place) {
    // A hidden item is not a control: nothing opens it, whatever asked (the host would refuse its calls anyway).
    if (nextItem !== null && !menu.items.some((candidate) => candidate.id === nextItem)) return
    setLeaving(null)
    setBulk(null)
    setAssistantAsked(askAssistant === true)
    notifyNavigation()
    if (nextItem && nextItem !== itemId) recordOpen(nextItem, user?.userId, user?.tenantId ?? undefined)
    setWindows((list) => withWindow(list, menu.items, nextSection, nextItem, recordId))
    setSectionId(nextSection)
    setItemId(nextItem)
  }

  // Opening a record replaces what its window holds, so that asks first when there is unsaved work (GH #246), with the window
  // on screen: the user sees what the question is about.
  function open(nextSection: string | null, nextItem: string | null, recordId?: string, askAssistant?: boolean) {
    const place = { sectionId: nextSection, itemId: nextItem, recordId, askAssistant }
    const target = windowKey(menu.items, nextItem)
    if (recordId !== undefined && target !== undefined && hasUnsavedChanges(target)) {
      go({ sectionId: nextSection, itemId: nextItem })
      setLeaving({ window: target, proceed: () => go(place) })
    } else go(place)
  }

  // The Studio page is keyed by its entity, so another entity replaces it just as another screen would.
  function pickStudioEntity(next: string) {
    function proceed() {
      setLeaving(null)
      setStudioEntity(next)
    }

    if (hasUnsavedChanges(current)) setLeaving({ window: current, proceed })
    else proceed()
  }

  function pickSection(picked: Section) {
    const first = firstLiveItem(picked)
    open(picked.id, first?.id ?? null)
  }

  function navigate(picked: NavItem) {
    if (picked.dest !== undefined) {
      open(sectionId, picked.id)
    }
  }

  // Closing the window on screen goes to the one before it, or to Home. A window holding unsaved work asks first, on
  // screen; closing a hidden one then returns to where the user was.
  function closeWindow(closed: OpenWindow) {
    const index = shownWindows.findIndex((candidate) => candidate.key === closed.key)
    const next = closed.key === current ? (shownWindows[index - 1] ?? { sectionId: null, itemId: null }) : null
    const back = next ?? { sectionId: shownSectionId, itemId: shownItemId }
    const drop = () => setWindows((list) => list.filter((candidate) => candidate.key !== closed.key))

    if (!hasUnsavedChanges(closed.key)) {
      drop()
      if (next) go(next)
      return
    }

    if (!next) go(closed)
    setLeaving({
      window: closed.key,
      proceed: () => {
        go({ sectionId: back.sectionId, itemId: back.itemId })
        drop()
      },
    })
  }

  // Closing several windows (GH #817). Those with nothing unsaved go without a question. If any holds unsaved work, one question
  // names them all, and nothing closes before it is answered. "Close all" ends on Home.
  function closeMany(all: boolean) {
    const keys = shownWindows.filter((candidate) => all || candidate.key !== current).map((candidate) => candidate.key)
    if (keys.some((key) => hasUnsavedChanges(key))) setBulk({ keys, all })
    else drop(keys, all)
  }

  function drop(keys: string[], all: boolean) {
    setBulk(null)
    setWindows((list) => list.filter((candidate) => !keys.includes(candidate.key)))
    if (all) go({ sectionId: null, itemId: null })
  }

  const openItem = (nextSection: string, nextItem: string, recordId?: string) => open(nextSection, nextItem, recordId)

  // The screen of one open window. Studio is one window whatever entity it shows.
  function screenOf(open: OpenWindow) {
    const dest = menu.items.find((candidate) => candidate.id === open.itemId)?.dest
    if (!dest) return null
    if (dest.view !== 'studio')
      return content(open.key, dest, open.record, openItem, user?.userId, user?.tenantId ?? undefined)
    return (
      <>
        <label className="entity-picker">
          <FormattedMessage id="nav.studioEntity" />
          <select value={studioEntity} onChange={(event) => pickStudioEntity(event.target.value)}>
            {STUDIO_ENTITIES.map((value) => (
              <option key={value} value={value}>
                {intl.formatMessage({ id: `studio.entity.${value}` })}
              </option>
            ))}
          </select>
        </label>
        <StudioPage
          key={studioEntity}
          entity={studioEntity}
          focusAssistant={assistantAsked && open.key === current}
          onAssistantFocused={() => setAssistantAsked(false)}
        />
      </>
    )
  }

  function chooseTheme(next: ThemeChoice) {
    storeChoice(next)
    setThemeChoice(next)
  }

  return (
    <CompanyFormatProvider tenantId={user?.tenantId ?? undefined}>
      <div className="app-shell">
        <TopBar
          user={user}
          themeChoice={themeChoice}
          onChooseTheme={chooseTheme}
          onHome={() => open(null, null)}
          onOpenRecord={({ kind, id }) => open(RECORD_PLACE[kind].sectionId, RECORD_PLACE[kind].itemId, id)}
          // The assistant lives in Studio, where its proposal is previewed and applied.
          onAssistant={assistantAllowed ? () => open('settings', 'settings.studio', undefined, true) : undefined}
          sections={<SectionBar sectionId={shownSectionId} onPick={pickSection} onHome={() => open(null, null)} />}
          companySwitcher={user && <TenantSwitcher user={user} />}
          menu={
            <PhoneMenu
              sectionId={shownSectionId}
              itemId={shownItemId}
              onHome={() => open(null, null)}
              onNavigate={(picked, chosen) => open(picked.id, chosen.id)}
              companySwitcher={user && <TenantSwitcher user={user} />}
              windows={(close) => (
                <WindowStrip
                  list
                  windows={windows}
                  itemId={shownItemId}
                  home={shownSectionId === null}
                  onHome={() => {
                    close()
                    open(null, null)
                  }}
                  onPick={(picked) => {
                    close()
                    open(picked.sectionId, picked.itemId)
                  }}
                  onClose={(closed) => {
                    // A clean window goes and the menu stays; one with unsaved work is shown, with its question.
                    if (hasUnsavedChanges(closed.key)) close()
                    closeWindow(closed)
                  }}
                  onCloseOthers={() => {
                    close()
                    closeMany(false)
                  }}
                  onCloseAll={() => {
                    close()
                    closeMany(true)
                  }}
                />
              )}
              footer={(close) => (
                <>
                  {assistantAllowed && (
                    <button
                      type="button"
                      className="topbar-ai"
                      onClick={() => {
                        close()
                        open('settings', 'settings.studio', undefined, true)
                      }}
                    >
                      <FormattedMessage id="nav.assistant" />
                    </button>
                  )}
                  <LanguageSwitch />
                  <SessionBar user={user} themeChoice={themeChoice} onChooseTheme={chooseTheme} />
                </>
              )}
            />
          }
        />
        <WindowStrip
          windows={windows}
          itemId={shownItemId}
          home={shownSectionId === null}
          onHome={() => open(null, null)}
          onPick={(picked) => open(picked.sectionId, picked.itemId)}
          onClose={closeWindow}
          onCloseOthers={() => closeMany(false)}
          onCloseAll={() => closeMany(true)}
        />
        <div className={shownSectionId ? 'app-columns' : 'app-columns app-columns-single'}>
          {shownSectionId && <SideNav sectionId={shownSectionId} itemId={shownItemId} onNavigate={navigate} />}
          <main>
            {leaving && (
              // Keyed by the window asked about, so the next question starts afresh, with Stay focused.
              <LeaveDialog key={leaving.window} onLeave={leaving.proceed} onStay={() => setLeaving(null)} />
            )}
            {bulk && bulkUnsaved.length > 0 && (
              <UnsavedWindowsDialog
                names={bulkUnsaved.map((unsaved) => intl.formatMessage(message(menu.items.find((entry) => entry.id === unsaved.itemId)!.label)))}
                onCloseRest={
                  bulkUnsaved.length < bulk.keys.length
                    ? () => drop(bulk.keys.filter((key) => !hasUnsavedChanges(key)), bulk.all)
                    : undefined
                }
                onCloseAll={() => drop(bulk.keys, bulk.all)}
                onCancel={() => setBulk(null)}
              />
            )}
            {shownWindows.map((open) => (
              <WindowPane key={open.key} windowKey={open.key} shown={open.key === current}>
                {screenOf(open)}
              </WindowPane>
            ))}
            {!item && (
              <HomePage
                userId={user?.userId}
                tenantId={user?.tenantId ?? undefined}
                onOpen={(nextSection, nextItem) => open(nextSection, nextItem)}
              />
            )}
          </main>
        </div>
        <StatusBar email={user?.email} />
      </div>
      <UpdateBanner />
      <SessionNotice />
    </CompanyFormatProvider>
  )
}

/** The screen of a window; `id` is the window's key, and opening another record on it starts a fresh page. */
function content(
  id: string,
  dest: Destination,
  record: OpenWindow['record'],
  onOpen: (sectionId: string, itemId: string, recordId?: string) => void,
  userId?: string,
  tenantId?: string,
) {
  const openedKey = record && `${id}:${record.n}`
  switch (dest.view) {
    case 'dashboard':
      return <DashboardPage key={id} onOpen={onOpen} />
    case 'reports':
      return <ReportsPage key={id} initialTab={dest.tab} userId={userId} tenantId={tenantId} />
    case 'incomeByProduct':
      return <IncomeByProductPage key={id} />
    case 'salesByProduct':
      return <SalesByProductPage key={id} />
    case 'stockLookup':
      return <StockLookup key={id} />
    case 'trialBalance':
      return (
        <TrialBalance
          key={id}
          onOpenAccount={(code, period) => onOpen('reports', 'reports.accountCard', JSON.stringify({ code, period }))}
        />
      )
    case 'accountCard':
      // The trial balance opens the card on one of its accounts and on its own period.
      return <AccountCard key={openedKey ?? id} initial={record ? (JSON.parse(record.id) as CardChoice) : undefined} />
    case 'postingFailures':
      return (
        <Fragment key={id}>
          <PostingFailures />
          <UnpostedDocuments />
        </Fragment>
      )
    case 'sales':
      return <SalesDocuments key={openedKey ?? id} kind="invoice" initialId={record?.id} userId={userId} openItem={onOpen} />
    case 'returns':
      return <SalesDocuments key={openedKey ?? id} kind="credit_note" initialId={record?.id} userId={userId} openItem={onOpen} />
    case 'orders':
      return <SalesOrders key={openedKey ?? id} initialId={record?.id} userId={userId} openItem={onOpen} />
    case 'oldPriceSales':
      return <OldPriceSales key={id} openItem={onOpen} />
    case 'payments':
      return <PaymentsJournal key={id} userId={userId} openItem={onOpen} />
    case 'movements':
      return <MovementsJournal key={id} />
    case 'warehouses':
      return <Warehouses key={id} />
    case 'goodsReceipt':
      return <StockDocuments key={id} kind="receipt" openItem={onOpen} />
    case 'goodsIssue':
      return <StockDocuments key={id} kind="issue" />
    case 'goodsTransfer':
      return <StockDocuments key={openedKey ?? id} kind="transfer" initialId={record?.id} openItem={onOpen} />
    case 'orderShipments':
      return <OrderShipments key={id} />
    case 'goodsOnTheWay':
      return <GoodsOnTheWay key={id} />
    case 'transferDifferences':
      return <TransferDifferences key={id} />
    case 'openingStock':
      return <StockDocuments key={id} kind="opening" openItem={onOpen} />
    case 'stocktaking':
      return <StockCounts key={id} openItem={onOpen} />
    case 'units':
      return <UnitsJournal key={id} />
    case 'vatRates':
      return <VatRatesJournal key={id} />
    case 'priceLists':
      return <PriceListsJournal key={id} />
    case 'priceSetting':
      return <PriceSetting key={id} openItem={onOpen} />
    case 'studio':
      return null
    case 'audit':
      return <AuditLog key={id} />
    case 'expenses':
      return <ExpensesJournal key={id} userId={userId} />
    case 'shopExpenses':
      return <ShopExpenses key={id} />
    case 'tills':
      return <Tills key={id} />
    case 'openingMoney':
      return <OpeningMoney key={id} />
    case 'payables':
      return <Payables key={id} />
    case 'supplierPayments':
      return <SupplierPayments key={id} />
    case 'expenseArticles':
      return <ExpenseArticles key={id} />
    case 'employees':
      return <Employees key={id} />
    case 'members':
      return <Members key={id} userId={userId} />
    case 'accounts':
      return <ChartOfAccounts key={id} />
    case 'settings':
      // A screen that refuses because of a setting opens Settings on that tab.
      return <SettingsPage key={openedKey ?? id} initialTab={(record?.id as SettingsTab | undefined) ?? dest.settingsTab} />
    default:
      return <EntityPage key={openedKey ?? dest.entity} entity={dest.entity ?? 'customer'} initialRecordId={record?.id} />
  }
}
