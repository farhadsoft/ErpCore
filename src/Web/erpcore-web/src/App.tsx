import { Fragment, useEffect, useLayoutEffect, useMemo, useRef, useState, useSyncExternalStore, type ReactNode } from 'react'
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
import { UpdateBanner } from './components/UpdateBanner'
import { WindowPane } from './components/WindowPane'
import { WindowStrip } from './components/WindowStrip'
import {
  afterClosing,
  documentWindow,
  freeSerial,
  visibleWindows,
  windowKey,
  withWindow,
  type DocumentName,
  type DocumentOpening,
  type DocumentType,
  type OpenWindow,
} from './components/windows'
import {
  DocumentWindowContext,
  DocumentsContext,
  type Documents,
  type ThisDocumentWindow,
} from './components/documentWindows'
import { ScreenLinkContext, type FixScreen } from './components/screenLinks'
import { titledDocuments } from './components/windowNames'
import { Skeleton } from './components/states'
import { ConfirmDialog } from './components/ConfirmDialog'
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
import { linkedPeriod, readListLink } from './journal/listLink'
import { DocumentScreen } from './documents/DocumentScreen'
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
import { mayStartOnList, startsOnList } from './home/firstDay'
import { recordOpen } from './home/mostUsed'
import { StartListBar } from './home/StartListBar'
import { sweepKept } from './kept/store'
import { HomePage } from './pages/HomePage'
import { TrialBalance } from './ledger/TrialBalance'
import { MonthEnd } from './ledger/MonthEnd'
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
import { discardKept, keptWindow } from './kept/keptForm'

export default function App() {
  // Before and without sign-in: the owner of an old entry may never come back to this device (ERPCO-1055).
  useEffect(() => {
    sweepKept()
  }, [])
  return (
    <AuthProvider>
      <Shell />
    </AuthProvider>
  )
}

type Place = { sectionId: string | null; itemId: string | null; recordId?: string; askAssistant?: boolean; documentKey?: string }

/** Where a link a sentence offers leads: the section, the menu item and the record. */
const SCREEN_LINKS: Record<FixScreen, [string, string, string]> = {
  'settings.company': ['settings', 'settings.company', 'company'],
  'cash.openingMoney': ['cash', 'cash.openingMoney', 'debts'],
}

/**
 * The menu items a document's window can belong to (decision 175): it shows while the member sees that item. A transfer is also
 * read from two reports, by members who may not make one, so it takes the report it was opened from, or the first item they see.
 */
const DOCUMENT_ITEMS: Record<DocumentType, { sectionId: string; itemId: string }[]> = {
  invoice: [{ sectionId: 'sales', itemId: 'sales.documents' }],
  credit_note: [{ sectionId: 'sales', itemId: 'sales.returns' }],
  order: [{ sectionId: 'sales', itemId: 'sales.orders' }],
  receipt: [
    { sectionId: 'warehouse', itemId: 'warehouse.receipt' },
    { sectionId: 'purchases', itemId: 'purchases.receipt' },
  ],
  issue: [{ sectionId: 'warehouse', itemId: 'warehouse.issue' }],
  transfer: [
    { sectionId: 'warehouse', itemId: 'warehouse.transfer' },
    { sectionId: 'warehouse', itemId: 'warehouse.onTheWay' },
    { sectionId: 'warehouse', itemId: 'warehouse.transferDifferences' },
  ],
  opening: [{ sectionId: 'warehouse', itemId: 'warehouse.opening' }],
  openingFile: [{ sectionId: 'warehouse', itemId: 'warehouse.opening' }],
  count: [{ sectionId: 'warehouse', itemId: 'warehouse.stocktaking' }],
  priceDocument: [{ sectionId: 'sales', itemId: 'sales.priceSetting' }],
  supplierAccount: [{ sectionId: 'purchases', itemId: 'purchases.payables' }],
  customer: [{ sectionId: 'sales', itemId: 'sales.customers' }],
  supplier: [{ sectionId: 'purchases', itemId: 'purchases.suppliers' }],
  // Three sections lead to the products: a card takes the one it was opened from, a search hit the warehouse's.
  product: [
    { sectionId: 'warehouse', itemId: 'warehouse.products' },
    { sectionId: 'sales', itemId: 'sales.products' },
    { sectionId: 'purchases', itemId: 'purchases.products' },
  ],
}

/** The menu items whose records open in a window of their own, whatever asked: a list, a link or the search. */
const DOCUMENT_RECORDS: Partial<Record<string, DocumentType>> = {
  'sales.documents': 'invoice',
  'sales.orders': 'order',
  'sales.returns': 'credit_note',
  'sales.priceSetting': 'priceDocument',
  'warehouse.receipt': 'receipt',
  'purchases.receipt': 'receipt',
  'warehouse.issue': 'issue',
  'warehouse.transfer': 'transfer',
  'warehouse.opening': 'opening',
  'warehouse.stocktaking': 'count',
  'sales.customers': 'customer',
  'purchases.suppliers': 'supplier',
  'warehouse.products': 'product',
  'sales.products': 'product',
  'purchases.products': 'product',
}

const placeOf = (open: OpenWindow | undefined): Place =>
  open
    ? { sectionId: open.sectionId, itemId: open.itemId, documentKey: open.document ? open.key : undefined }
    : { sectionId: null, itemId: null }

/** Numbers the windows of documents, so that no two ever share a key. */
let documentsOpened = 0
const newDocumentKey = () => `document:${++documentsOpened}`

/** True while a line of the start list is opening its screen; the opening is one synchronous call. */
let startingStep = false
const isStartingStep = () => startingStep
function openStep(opening: () => void) {
  startingStep = true
  try {
    opening()
  } finally {
    startingStep = false
  }
}

/** What the windows of documents ask of the shell. */
type DocumentActs = Documents & {
  close: (key: string) => void
  named: (key: string, id: string | null, name: DocumentName) => void
}

function Shell() {
  const { user } = useAuth()
  // What the member may see; every reader of the menu takes it from here or from the same hook (AC2-15).
  const menu = useNavigation()
  // The landing is the first visible live item (sales documents when permitted), or Home when the member sees none. A company
  // that has not sold yet lands on Home, where its start list is (decision 207): sign-in waits for that answer only while it can
  // still change where the member lands.
  const [deciding, setDeciding] = useState(() => menu.landing !== null && mayStartOnList(user, menu.items))
  const start = deciding ? null : menu.landing
  const [sectionId, setSectionId] = useState<string | null>(start?.sectionId ?? null)
  const [itemId, setItemId] = useState<string | null>(start?.itemId ?? null)
  // Nothing in the app drops unsaved work without asking: whatever navigates, reloads or changes the session's company checks
  // `hasUnsavedChanges()` first (GH #76, #246, #90). The shell's clicks ask here, the company switcher asks itself.
  // What a click wanted to do to a window holding unsaved work; non-null while the question is on screen. Switching windows
  // drops nothing (GH #477), so only replacing or closing one window's screen asks, and only about that window.
  const [leaving, setLeaving] = useState<{ window: string | undefined; proceed: () => void } | null>(null)
  const [windows, setWindows] = useState<OpenWindow[]>(() => withWindow([], menu.items, start?.sectionId ?? null, start?.itemId ?? null))
  // The form can be left or saved while the question is up; then there is nothing left to ask about.
  const unsaved = useSyncExternalStore(subscribeUnsavedChanges, () => hasUnsavedChanges(leaving?.window))
  if (leaving && !unsaved) setLeaving(null)
  const [bulk, setBulk] = useState<{ keys: string[]; all: boolean } | null>(null)
  // The document window on screen; null while a screen or Home is (decision 175).
  const [front, setFront] = useState<string | null>(null)
  // The document a list was told to leave alone, while that is being said.
  const [held, setHeld] = useState<string | null>(null)
  // The page scrolls, not the window, so each window's place is kept here.
  const [scrolls] = useState(() => new Map<string, number>())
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
  const current = front !== null && shownWindows.some((open) => open.key === front) ? front : windowKey(menu.items, itemId)
  const bulkUnsaved = bulk ? shownWindows.filter((candidate) => bulk.keys.includes(candidate.key) && dirtyWindows.has(candidate.key)) : []
  // The same when the work was saved while the question was up.
  if (bulk && bulkUnsaved.length === 0) setBulk(null)

  // Auto follows the system live; a fixed choice ignores the flip but keeps the subscription cheap and always correct.
  useEffect(() => watchSystemTheme(setPrefersDark), [])
  useEffect(() => applyTheme(theme), [theme])

  // A switch here is the app's only navigation (there is no router), and the moment a pending bundle reload may run. It is
  // reported from the click, not from an effect: an effect runs after React unmounts the old view, and a form that just went away
  // can no longer tell the watcher it held work.
  function go({ sectionId: nextSection, itemId: nextItem, recordId, askAssistant, documentKey }: Place) {
    // A hidden item is not a control: nothing opens it, whatever asked (the host would refuse its calls anyway).
    if (nextItem !== null && !menu.items.some((candidate) => candidate.id === nextItem)) return
    scrolls.set(current ?? '', window.scrollY)
    setLeaving(null)
    setBulk(null)
    setAssistantAsked(askAssistant === true)
    notifyNavigation()
    // Whoever has gone somewhere is not moved by an answer that comes later.
    setDeciding(false)
    setFront(documentKey ?? null)
    if (documentKey === undefined) {
      if (nextItem && nextItem !== itemId) recordOpen(nextItem, user?.userId, user?.tenantId ?? undefined)
      const fromStart = isStartingStep()
      const target = windowKey(menu.items, nextItem)
      setWindows((list) => {
        const opened = withWindow(list, menu.items, nextSection, nextItem, recordId)
        return fromStart ? opened.map((window) => (window.key === target ? { ...window, fromStart } : window)) : opened
      })
    }
    setSectionId(nextSection)
    setItemId(nextItem)
  }

  // Opening a record replaces what its window holds, so that asks first when there is unsaved work (GH #246), with the window
  // on screen: the user sees what the question is about.
  function open(nextSection: string | null, nextItem: string | null, recordId?: string, askAssistant?: boolean) {
    const type = DOCUMENT_RECORDS[nextItem ?? '']
    // '' is the search's "all in the list": it opens the list, not a document.
    // A link that asks a list to open filtered is no document, though the list's records are.
    if (type && recordId && !readListLink(recordId)) {
      openDocument({ type, id: recordId })
      return
    }
    const place = { sectionId: nextSection, itemId: nextItem, recordId, askAssistant }
    const target = windowKey(menu.items, nextItem)
    if (recordId !== undefined && target !== undefined && hasUnsavedChanges(target)) {
      go({ sectionId: nextSection, itemId: nextItem })
      setLeaving({ window: target, proceed: () => go(place) })
    } else go(place)
  }

  /** The way to the screen a sentence names, for a member who has that screen. */
  const screenLink = (screen: FixScreen) => (menu.items.some((candidate) => candidate.id === screen) ? () => open(...SCREEN_LINKS[screen]) : null)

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

  // Closing the window on screen goes to the one before it, or to Home; a document's goes to the window it was opened from.
  // A window holding unsaved work asks first, on screen; closing a hidden one then returns to where the user was.
  function closeWindow(closed: OpenWindow) {
    const next = closed.key === current ? placeOf(afterClosing(shownWindows, closed)) : null
    const back = next ?? { sectionId: shownSectionId, itemId: shownItemId, documentKey: front === current ? (front ?? undefined) : undefined }
    const drop = () => setWindows((list) => list.filter((candidate) => candidate.key !== closed.key))

    if (!hasUnsavedChanges(closed.key)) {
      drop()
      if (next) go(next)
      return
    }

    if (!next) go(placeOf(closed))
    setLeaving({
      window: closed.key,
      proceed: () => {
        discardKept(closed.key)
        go(back)
        drop()
      },
    })
  }

  // A document's form closes its own window: it has asked already, or there was nothing to lose. A save that finishes after
  // the user went elsewhere closes its window without moving them.
  function closeDocument(key: string) {
    const closed = windows.find((candidate) => candidate.key === key)
    if (!closed) return
    setWindows((list) => list.filter((candidate) => candidate.key !== key))
    if (key === current) go(placeOf(afterClosing(shownWindows, closed)))
  }

  // Shows the document's window, or opens one. A stored document has at most one, whatever asked for it.
  function openDocument(opening: DocumentOpening) {
    const places = DOCUMENT_ITEMS[opening.type].filter((place) => menu.items.some((candidate) => candidate.id === place.itemId))
    const from = shownWindows.find((candidate) => candidate.key === current)
    const place = places.find((candidate) => candidate.itemId === from?.itemId) ?? places[0]
    if (!place) return
    const opener = current ?? null
    // What is opened from a line of the start list, or from a screen that was, has the way back to the list.
    const fromStart = isStartingStep() || from?.fromStart
    // A form that holds what was kept is gone to; a window showing the same stored document without it gives way.
    const holding = opening.kept ? windows.find((candidate) => candidate.key === keptWindow(opening.kept!)) : undefined
    const stored = opening.id === null ? undefined : documentWindow(windows, opening.type, opening.id)
    const replaced = opening.kept && !holding && stored && !hasUnsavedChanges(stored.key) ? stored : undefined
    const existing = holding ?? (replaced ? undefined : stored)
    if (existing) {
      // Closing it goes back to where it was asked for this time.
      if (existing.key !== current)
        setWindows((list) =>
          list.map((candidate) =>
            candidate.key === existing.key && candidate.document
              ? { ...candidate, fromStart: candidate.fromStart || fromStart, document: { ...candidate.document, opener } }
              : candidate,
          ),
        )
      go(placeOf(existing))
      return
    }
    const key = newDocumentKey()
    setWindows((list) => [
      ...list.filter((candidate) => candidate.key !== replaced?.key),
      {
        key,
        sectionId: place.sectionId,
        itemId: place.itemId,
        fromStart,
        document: { type: opening.type, opening, id: opening.id, opener, serial: freeSerial(list, opening.type), name: {} },
      },
    ])
    go({ ...place, documentKey: key })
  }

  function nameDocument(key: string, id: string | null, name: DocumentName) {
    setWindows((list) => {
      const open = list.find((candidate) => candidate.key === key)
      const shown = open?.document
      if (!shown) return list
      if (shown.id === id && shown.name.number === name.number && shown.name.party === name.party && shown.name.date === name.date && shown.name.posted === name.posted)
        return list
      return list.map((candidate) => (candidate === open ? { ...candidate, document: { ...shown, id, name } } : candidate))
    })
  }

  // A list does not post or mark a document whose own window holds unsaved work: it shows that window and says why.
  function holdsBack(type: DocumentType, id: string, document: string): boolean {
    const existing = documentWindow(windows, type, id)
    if (!existing || !hasUnsavedChanges(existing.key)) return false
    go(placeOf(existing))
    setHeld(document)
    return true
  }

  function gone(type: DocumentType, id: string) {
    const existing = documentWindow(windows, type, id)
    if (existing && !hasUnsavedChanges(existing.key)) closeDocument(existing.key)
  }

  // The screens keep hold of these, so they are reached through a ref that always has the latest render's.
  const acts = useRef<DocumentActs>(null)
  useLayoutEffect(() => {
    acts.current = { open: openDocument, close: closeDocument, named: nameDocument, holdsBack, gone }
  })
  const documents = useMemo<DocumentActs>(
    () => ({
      open: (opening) => acts.current!.open(opening),
      holdsBack: (type, id, document) => acts.current!.holdsBack(type, id, document),
      gone: (type, id) => acts.current!.gone(type, id),
      close: (key) => acts.current!.close(key),
      named: (key, id, name) => acts.current!.named(key, id, name),
    }),
    [],
  )

  useLayoutEffect(() => {
    const top = scrolls.get(current ?? '') ?? 0
    if (window.scrollY !== top) window.scrollTo(window.scrollX, top)
  }, [current, scrolls])
  // A window opened again after it was closed starts at its top.
  useEffect(() => {
    for (const key of scrolls.keys()) if (key !== '' && !windows.some((open) => open.key === key)) scrolls.delete(key)
  }, [windows, scrolls])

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

  useEffect(() => {
    if (!deciding) return
    const abort = new AbortController()
    // Not through `go`: a landing is nobody's choice of a screen, and is not counted as one.
    const land = () => {
      const landing = menu.landing!
      setWindows((list) => withWindow(list, menu.items, landing.sectionId, landing.itemId))
      setSectionId(landing.sectionId)
      setItemId(landing.itemId)
      setDeciding(false)
    }
    startsOnList(user, menu.items, abort.signal).then(
      (onList) => {
        if (abort.signal.aborted) return
        if (onList) setDeciding(false)
        else land()
      },
      () => {
        if (!abort.signal.aborted) land()
      },
    )
    return () => abort.abort()
    // Asked once for the signed-in member; `menu` and `user` do not change while it is pending.
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [deciding])

  // The screen of one open window. Studio is one window whatever entity it shows.
  function screenOf(open: OpenWindow) {
    if (open.document)
      return (
        <DocumentWindowScope windowKey={open.key} acts={documents}>
          <DocumentScreen opening={open.document.opening} openItem={openItem} />
        </DocumentWindowScope>
      )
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

  const pick = (picked: OpenWindow) => (picked.document ? go(placeOf(picked)) : open(picked.sectionId, picked.itemId))

  return (
    <CompanyFormatProvider tenantId={user?.tenantId ?? undefined}>
    <DocumentsContext.Provider value={documents}>
    <ScreenLinkContext.Provider value={screenLink}>
      <div className="app-shell">
        <TopBar
          user={user}
          themeChoice={themeChoice}
          onChooseTheme={chooseTheme}
          onHome={() => open(null, null)}
          menuTree={menu.sections}
          onOpenRecord={openItem}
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
                  current={current}
                  home={shownSectionId === null}
                  onHome={() => {
                    close()
                    open(null, null)
                  }}
                  onPick={(picked) => {
                    close()
                    pick(picked)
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
          current={current}
          home={shownSectionId === null}
          onHome={() => open(null, null)}
          onPick={pick}
          onClose={closeWindow}
          onCloseOthers={() => closeMany(false)}
          onCloseAll={() => closeMany(true)}
        />
        {current !== undefined && shownWindows.find((window) => window.key === current)?.fromStart && (
          <StartListBar
            userId={user?.userId}
            tenantId={user?.tenantId ?? undefined}
            items={menu.items}
            windowKey={current}
            onBack={() => open(null, null)}
          />
        )}
        <div className={shownSectionId ? 'app-columns' : 'app-columns app-columns-single'}>
          {shownSectionId && <SideNav sectionId={shownSectionId} itemId={shownItemId} onNavigate={navigate} />}
          <main>
            {leaving && (
              // Keyed by the window asked about, so the next question starts afresh, with Stay focused.
              <LeaveDialog key={leaving.window} onLeave={leaving.proceed} onStay={() => setLeaving(null)} />
            )}
            {bulk && bulkUnsaved.length > 0 && (
              <UnsavedWindowsDialog
                names={bulkUnsaved.map((unsaved) =>
                  titledDocuments(intl, windows).get(unsaved.key)?.title ??
                  intl.formatMessage(message(menu.items.find((entry) => entry.id === unsaved.itemId)!.label)),
                )}
                onCloseRest={
                  bulkUnsaved.length < bulk.keys.length
                    ? () => drop(bulk.keys.filter((key) => !hasUnsavedChanges(key)), bulk.all)
                    : undefined
                }
                onCloseAll={() => {
                  bulk.keys.forEach((key) => discardKept(key))
                  drop(bulk.keys, bulk.all)
                }}
                onCancel={() => setBulk(null)}
              />
            )}
            {held !== null && (
              <ConfirmDialog
                title={intl.formatMessage(message('dialog.error'))}
                message={intl.formatMessage(message('nav.document.held'), { document: held })}
                cancelLabel={intl.formatMessage(message('dialog.ok'))}
                onCancel={() => setHeld(null)}
              />
            )}
            {shownWindows.map((open) => (
              <WindowPane key={open.key} windowKey={open.key} shown={open.key === current}>
                {screenOf(open)}
              </WindowPane>
            ))}
            {!item &&
              (deciding ? (
                <Skeleton />
              ) : (
                <HomePage
                  userId={user?.userId}
                  tenantId={user?.tenantId ?? undefined}
                  onOpen={openItem}
                  onStep={openStep}
                />
              ))}
          </main>
        </div>
        <StatusBar email={user?.email} />
      </div>
      <UpdateBanner />
      <SessionNotice />
    </ScreenLinkContext.Provider>
    </DocumentsContext.Provider>
    </CompanyFormatProvider>
  )
}

/** Lets the form in a document's window close that window and name its tab. */
function DocumentWindowScope({ windowKey, acts, children }: { windowKey: string; acts: DocumentActs; children: ReactNode }) {
  const value = useMemo<ThisDocumentWindow>(
    () => ({
      open: acts.open,
      close: () => acts.close(windowKey),
      named: (id, name) => acts.named(windowKey, id, name),
    }),
    [windowKey, acts],
  )
  return <DocumentWindowContext.Provider value={value}>{children}</DocumentWindowContext.Provider>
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
  const linked = readListLink(record?.id)
  switch (dest.view) {
    case 'dashboard':
      return <DashboardPage key={id} onOpen={onOpen} />
    case 'reports':
      return (
        <ReportsPage
          key={openedKey ?? id}
          initialTab={dest.tab}
          initial={linked}
          userId={userId}
          tenantId={tenantId}
          onOpenCustomer={(customerId) => onOpen('sales', 'sales.customers', customerId)}
          onOpenMonthEnd={() => onOpen('reports', 'reports.monthEnd')}
        />
      )
    case 'incomeByProduct':
      return <IncomeByProductPage key={id} />
    case 'salesByProduct':
      return <SalesByProductPage key={id} />
    case 'stockLookup':
      return <StockLookup key={id} />
    case 'monthEnd':
      return <MonthEnd key={openedKey ?? id} onOpen={onOpen} initialMonth={linked?.to?.slice(0, 7)} />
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
      return <SalesDocuments key={openedKey ?? id} kind="invoice" userId={userId} initial={linked} />
    case 'returns':
      return <SalesDocuments key={openedKey ?? id} kind="credit_note" userId={userId} initial={linked} />
    case 'orders':
      return <SalesOrders key={id} userId={userId} />
    case 'oldPriceSales':
      return <OldPriceSales key={id} />
    case 'payments':
      return (
        <PaymentsJournal
          key={openedKey ?? id}
          userId={userId}
          openItem={onOpen}
          initialShop={linked ? undefined : record?.id}
          initial={linked}
        />
      )
    case 'dayTotal':
      return <PaymentsJournal key={id} userId={userId} openItem={onOpen} dayTotal />
    case 'movements':
      return <MovementsJournal key={id} />
    case 'warehouses':
      return <Warehouses key={openedKey ?? id} startNew={record?.id === 'new'} />
    case 'goodsReceipt':
      return <StockDocuments key={openedKey ?? id} kind="receipt" initial={linked} />
    case 'goodsIssue':
      return <StockDocuments key={id} kind="issue" />
    case 'goodsTransfer':
      return <StockDocuments key={openedKey ?? id} kind="transfer" initial={linked} />
    case 'orderShipments':
      return <OrderShipments key={id} />
    case 'goodsOnTheWay':
      return <GoodsOnTheWay key={id} />
    case 'transferDifferences':
      return <TransferDifferences key={id} />
    case 'openingStock':
      return <StockDocuments key={id} kind="opening" />
    case 'stocktaking':
      return <StockCounts key={openedKey ?? id} initial={linked} />
    case 'units':
      return <UnitsJournal key={id} />
    case 'vatRates':
      return <VatRatesJournal key={id} />
    case 'priceLists':
      return <PriceListsJournal key={id} />
    case 'priceSetting':
      return <PriceSetting key={id} />
    case 'studio':
      return null
    case 'audit':
      return <AuditLog key={id} />
    case 'expenses':
      return (
        <ExpensesJournal
          key={openedKey ?? id}
          userId={userId}
          initialDate={linked ? undefined : record?.id}
          initialPeriod={linkedPeriod(linked)}
        />
      )
    case 'shopExpenses':
      return <ShopExpenses key={id} />
    case 'tills':
      return <Tills key={openedKey ?? id} initialDate={linked ? undefined : record?.id} lastMonth={linked?.lastMonth} />
    case 'openingMoney':
      return <OpeningMoney key={openedKey ?? id} atDebts={record?.id === 'debts'} />
    case 'payables':
      return <Payables key={id} />
    case 'supplierPayments':
      return (
        <SupplierPayments
          key={openedKey ?? id}
          initialDate={linked ? undefined : record?.id}
          initialPeriod={linkedPeriod(linked)}
          openItem={onOpen}
        />
      )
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
      return <SettingsPage key={openedKey ?? id} initialTab={(record?.id as SettingsTab | undefined) ?? dest.settingsTab} onOpen={onOpen} />
    default:
      return <EntityPage key={openedKey ?? dest.entity} entity={dest.entity ?? 'customer'} />
  }
}
