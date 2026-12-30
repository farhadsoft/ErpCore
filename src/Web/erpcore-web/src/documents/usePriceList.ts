import { useEffect, useEffectEvent, useLayoutEffect, useRef, useState, type Dispatch, type SetStateAction } from 'react'
import { useIntl } from 'react-intl'
import { useAuth } from '../auth/AuthProvider'
import { can } from '../auth/session'
import { message } from '../i18n/locale'
import { inSentence, type Said } from '../i18n/useProblemTitle'
import { listPriceLists, lookUpPrices, readPriceRule, type PriceList, type PriceRule } from '../sales/api'
import { useDisplayFormat } from '../i18n/displayFormat'
import { normalizeDecimal } from '../metadata/fields'
import { showTyped, type Draft, type LineDraft, type Missing } from './draft'
import { askedOf, choiceOf, withPriceList } from './priceList'
import { useFailureText } from './useFailureText'

type Options = {
  draft: Draft
  setDraft: Dispatch<SetStateAction<Draft>>
  setSaved: Dispatch<SetStateAction<string>>
  /** The document can be changed and takes a price list: not read only, and not a credit note. */
  editable: boolean
  /** A new document takes the company's default list; a stored one and a copy keep their own. */
  isNew: boolean
  /** The list's name as the document came with it. */
  savedName?: string | null
  /** A new document filled from a stored one. */
  isCopy?: boolean
  /** The customer of the stored document; null for a new one. */
  storedCustomer: string | null
  /** The price list of the stored document, while it names one. */
  storedList?: string | null
  /** The company's date, '' until it is read. */
  today: string
}

/** What a member who may not change prices reads above the lines, null while it is not known, and on a press on a price. */
export type PriceLock = { line: string | null; why: string }

/** Why the prices of a member held to the list were read again. */
type Repriced = { why: 'customer' | 'date' | 'line' | 'copy' | 'asked'; from?: string }

export type PriceListState = ReturnType<typeof usePriceList>

/** The price list of a sales order or invoice: which one, the prices it fills in, and what it could not fill. */
export function usePriceList({ draft, setDraft, setSaved, editable, isNew, savedName, isCopy = false, storedCustomer, storedList, today }: Options) {
  const intl = useIntl()
  const format = useDisplayFormat()
  const reason = useFailureText()
  const { user } = useAuth()
  // Both price list routes are for people who write sales documents.
  const mayUse = editable && can(user, 'sales.write')
  // Whoever may change prices is never held to the list. Others ask: a member with a selling limit types prices too.
  const asksRule = mayUse && !can(user, 'sales.price.edit') && !can(user, 'sales.price.override')
  const [rule, setRule] = useState<PriceRule | null>(null)
  const [ownList, setOwnList] = useState('')
  const [ruleFailed, setRuleFailed] = useState(false)
  const locked = asksRule && (rule === null || rule === 'list')
  const held = asksRule && rule === 'list'
  const [attempt, setAttempt] = useState(0)
  const [listsRead, setListsRead] = useState(false)
  const [lists, setLists] = useState<PriceList[]>([])
  /** The lists, or "Update prices", could not be read. */
  const [failure, setFailure] = useState<Said | null>(null)
  /** Lines whose own lookup failed, each with what was asked. */
  const [lineFailures, setLineFailures] = useState<{ key: string; asked: string; said: Said }[]>([])
  const [changed, setChanged] = useState(false)
  const [updating, setUpdating] = useState(false)
  /** After "Update prices": the lines the list had no price for. */
  const [missed, setMissed] = useState<number | null>(null)
  // Once a list was chosen by hand (none included), the default is not put in its place.
  const chosen = useRef(false)

  const listId = draft.priceListId
  const on = draft.issueDate
  // What the form holds now, for an answer that arrives after it moved on: a saved document takes no default, and an
  // update asked about another list or date is dropped.
  const latest = useRef({ isNew, listId, on })
  useLayoutEffect(() => {
    latest.current = { isNew, listId, on }
  })
  const name = lists.find((list) => list.id === listId)?.name ?? savedName ?? ''

  const readFailed = (cause: unknown) =>
    setFailure(inSentence(reason(cause), (said) => intl.formatMessage(message('priceList.readFailed'), { reason: said })))
  const lookupSaid = (cause: unknown) =>
    inSentence(reason(cause), (said) => intl.formatMessage(message('priceList.failed'), { reason: said }))
  // A line's failure is said for as long as the line asks the same and still has no price: another line's answer does not
  // clear it, and a late failure for an old list, date or product is never shown (GH #1064).
  const lineFailure = lineFailures.find(({ key, asked }) =>
    draft.lines.some(
      (line) => line.key === key && askedOf(listId, on, line.productId) === asked && line.unitPrice.trim() === '',
    ),
  )?.said

  useEffect(() => {
    if (!mayUse) return
    const abort = new AbortController()
    listPriceLists(abort.signal).then(
      (answer) => {
        if (abort.signal.aborted || !Array.isArray(answer)) return
        setLists(answer)
        setListsRead(true)
        const preferred = answer.find((list) => list.isDefault)
        if (!latest.current.isNew || chosen.current || !preferred) return
        // In the draft and in the saved text together: an untouched form stays unchanged.
        setDraft((current) => ({ ...current, priceListId: preferred.id }))
        setSaved((current) => withPriceList(current, preferred.id))
      },
      (cause: unknown) => !abort.signal.aborted && readFailed(cause),
    )
    return () => abort.abort()
    // Read once per document; a language change must not read the lists again.
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [mayUse, attempt])

  useEffect(() => {
    if (!asksRule) return
    const abort = new AbortController()
    readPriceRule(abort.signal).then(
      (answer) => {
        if (abort.signal.aborted) return
        setRule(answer.rule)
        setOwnList(answer.ownList)
        setRuleFailed(false)
      },
      () => !abort.signal.aborted && setRuleFailed(true),
    )
    return () => abort.abort()
  }, [asksRule, attempt])

  /*
   * A member held to the list types no price: a line without one asks the list by itself, so whatever makes the old prices
   * wrong only has to empty them.
   */
  const standard = lists.find((list) => list.isDefault)
  const [repriced, setRepriced] = useState<Repriced | null>(null)
  const goods = draft.lines.filter((line) => line.productId)

  /** Empties every price and discount; `date` and `list` go into the document with them. */
  function reprice(why: Repriced, { date, list }: { date?: string; list?: string } = {}) {
    setRepriced(why)
    setLineFailures([])
    setDraft((current) => ({
      ...current,
      issueDate: date ?? current.issueDate,
      priceListId: list ?? (current.priceListId || (standard?.id ?? '')),
      lines: current.lines.map((line) => ({ ...line, unitPrice: '', discountPercent: '0', unlisted: undefined })),
    }))
  }

  const open = held && listId !== '' && on !== '' ? goods.filter((line) => line.unitPrice.trim() === '') : []
  const wanted = open.filter((line) => {
    const asked = askedOf(listId, on, line.productId)
    return line.unlisted !== asked && !lineFailures.some((one) => one.key === line.key && one.asked === asked)
  })
  // By line, not by product: a second line of the same product, added before the answer, asks again.
  const wantedText = JSON.stringify([listId, on, wanted.map((line) => [line.key, line.productId])])
  const askList = useEffectEvent((live: () => boolean) => {
    const rows = wanted.map((line) => ({ key: line.key, asked: askedOf(listId, on, line.productId) }))
    lookUpPrices(listId, on, [...new Set(wanted.map((line) => line.productId))]).then(
      (prices) =>
        live() &&
        setDraft((current) => ({
          ...current,
          lines: current.lines.map((line) => {
            const asked = askedOf(current.priceListId, current.issueDate, line.productId)
            if (line.unitPrice.trim() !== '' || !rows.some((row) => row.key === line.key && row.asked === asked)) return line
            const price = prices.get(line.productId)
            return price === undefined ? { ...line, unlisted: asked } : { ...line, unitPrice: price }
          }),
        })),
      (cause: unknown) => {
        if (!live()) return
        const said = lookupSaid(cause)
        setLineFailures((failures) => [...failures, ...rows.map((row) => ({ ...row, said }))])
      },
    )
  })
  const asking = wanted.length > 0
  useEffect(() => {
    if (!asking) return
    let live = true
    askList(() => live)
    return () => {
      live = false
    }
  }, [asking, wantedText])

  // What a stored document of this member would cost today: its saved prices stand until something on it changes.
  const storedPrices = held && !isNew && !isCopy && repriced === null && goods.length > 0
  const todaysList = listId || (standard?.id ?? '')
  const compare = storedPrices && todaysList && today ? JSON.stringify([todaysList, today, [...new Set(goods.map((line) => line.productId))]]) : ''
  const [compared, setCompared] = useState<{ of: string; prices: Map<string, string> } | null>(null)
  useEffect(() => {
    if (!compare) return
    let live = true
    const [list, day, products] = JSON.parse(compare) as [string, string, string[]]
    lookUpPrices(list, day, products).then(
      (prices) => live && setCompared({ of: compare, prices }),
      () => undefined, // only a hint: the saved prices stand, and the server says what is wrong
    )
    return () => {
      live = false
    }
  }, [compare])
  const priceNow = (line: LineDraft): string | null => {
    const price = compare && compared?.of === compare ? compared.prices.get(line.productId) : undefined
    const mine = normalizeDecimal(line.unitPrice.trim())
    return price === undefined || mine === '' || Number(price) === Number(mine) ? null : price
  }
  const wrongDay = held && today !== '' && on !== '' && on !== today
  const old =
    storedPrices && (wrongDay || listId === '' || goods.some((line) => Number(normalizeDecimal(line.discountPercent.trim())) > 0 || priceNow(line) !== null))

  // A copy takes the default list and today's prices, once.
  const [copied, setCopied] = useState(false)
  const copying = isCopy && !copied && held && listsRead && on !== ''
  // The buyer changed on a stored document: only the default list may price it now.
  const [pricedFor, setPricedFor] = useState('')
  const buyer = draft.customerId
  const buyerMoved = held && listsRead && storedCustomer !== null && buyer !== '' && buyer !== storedCustomer && buyer !== pricedFor
  // A line without a price on a stored document that names no list: the document takes the default one, with all its lines.
  const listless = held && !isNew && !isCopy && listId === '' && standard !== undefined && goods.some((line) => line.unitPrice.trim() === '')
  // A member with a selling limit names their own list, the default one, or the one the document has for the same buyer.
  const stays = storedCustomer !== null && buyer === storedCustomer ? storedList : null
  const offered =
    asksRule && rule === 'limit' ? lists.filter((list) => list.isDefault || list.id === ownList || list.id === stays) : lists

  // The list of a copy, or of a document whose buyer changed, may be none of these: their own takes its place, and the
  // prices stay. A buyer field emptied on the way to another choice changes nothing yet.
  const instead = offered.find((list) => list.id === ownList) ?? standard
  const strayed =
    asksRule && rule === 'limit' && listsRead && instead !== undefined && listId !== '' && listId !== stays &&
    (buyer !== '' || storedCustomer === null) && !offered.some((list) => list.id === listId)
  const follow = useEffectEvent(() => {
    if (copying) {
      setCopied(true)
      reprice({ why: 'copy' }, { list: standard?.id ?? '' })
    } else if (buyerMoved) {
      setPricedFor(buyer)
      reprice({ why: 'customer', from: name }, { list: standard?.id ?? '' })
    } else if (listless) reprice({ why: 'line' })
    else if (strayed) choose(instead.id)
  })
  useEffect(() => {
    if (!copying && !buyerMoved && !listless && !strayed) return
    let live = true
    // After this draw, so that the draft changes once.
    void Promise.resolve().then(() => live && follow())
    return () => {
      live = false
    }
  }, [copying, buyerMoved, listless, strayed])

  /** Fills one line's empty price, unless its product, the list or the date have moved on meanwhile. */
  async function fill(key: string, productId: string) {
    const asked = askedOf(listId, on, productId)
    const others = (failures: typeof lineFailures) => failures.filter((one) => one.key !== key || one.asked !== asked)
    try {
      const price = (await lookUpPrices(listId, on, [productId])).get(productId)
      setLineFailures(others)
      setDraft((current) => ({
        ...current,
        lines: current.lines.map((line) => {
          const same = line.key === key && askedOf(current.priceListId, current.issueDate, line.productId) === asked
          if (!same || line.unitPrice.trim() !== '') return line
          return price === undefined ? { ...line, unlisted: asked } : { ...line, unitPrice: price }
        }),
      }))
    } catch (cause) {
      const said = lookupSaid(cause)
      setLineFailures((failures) => [...others(failures), { key, asked, said }])
    }
  }

  /** What to add to the line's change when a product is chosen on it. */
  function productChosen(line: LineDraft, productId: string): Partial<LineDraft> {
    const listed = mayUse && listId !== '' && on !== ''
    const { patch, ask } = choiceOf(line, productId, listed || locked)
    if (held) return ask ? { ...patch, unitPrice: '', discountPercent: '0' } : patch
    if (ask) void fill(line.key, productId)
    return patch
  }

  /** Replaces the price on every line that has one in the list; the others keep theirs. */
  async function update() {
    const asked = new Map(draft.lines.flatMap((line) => (line.productId ? [[line.key, line.productId] as const] : [])))
    const products = [...new Set(asked.values())]
    setFailure(null)
    setLineFailures([])
    setMissed(null)
    setUpdating(true)
    try {
      const prices = await lookUpPrices(listId, on, products)
      if (latest.current.listId !== listId || latest.current.on !== on) return
      setDraft((current) => ({
        ...current,
        lines: current.lines.map((line) => {
          if (asked.get(line.key) !== line.productId) return line
          const price = prices.get(line.productId)
          return price === undefined
            ? { ...line, unlisted: askedOf(listId, on, line.productId) }
            : { ...line, unitPrice: price }
        }),
      }))
      setMissed([...asked.values()].filter((productId) => !prices.has(productId)).length)
      setChanged(false)
    } catch (cause) {
      if (latest.current.listId === listId && latest.current.on === on) setFailure(lookupSaid(cause))
    } finally {
      setUpdating(false)
    }
  }

  /** Forgets what was said about the old list or date; the lines keep their prices. */
  function moved() {
    setMissed(null)
    setFailure(null)
    setLineFailures([])
    setChanged(true)
  }

  function choose(id: string) {
    chosen.current = true
    moved()
    setDraft((current) => ({ ...current, priceListId: id }))
  }

  const noList = held && listsRead && listId === '' && standard === undefined
  /** Why a line of a member held to the list has no price; null when it has one. */
  function gapOf(line: LineDraft): 'noList' | 'noPrice' | 'failed' | 'asking' | null {
    if (!held || !line.productId || line.unitPrice.trim() !== '') return null
    if (noList) return 'noList'
    const asked = askedOf(listId, on, line.productId)
    if (line.unlisted === asked) return 'noPrice'
    return failure || lineFailures.some((one) => one.key === line.key && one.asked === asked) ? 'failed' : 'asking'
  }

  /** The lines a gap stops, with what to do about it: one sentence for each kind. */
  function gapsSaid(only?: number[]): { text: string; line: number }[] {
    const rows = draft.lines.flatMap((line, index) => {
      const gap = gapOf(line)
      return gap && (!only || only.includes(index + 1)) ? [{ gap, number: index + 1, line: line.productLabel ? `${index + 1} (${line.productLabel})` : `${index + 1}` }] : []
    })
    const of = (...kinds: string[]) => rows.filter((row) => kinds.includes(row.gap))
    const said = (key: 'noPrice' | 'noList' | 'notRead', stopped: typeof rows) =>
      stopped.length === 0
        ? []
        : [{ text: intl.formatMessage(message(`priceList.held.${key}.lines`), { lines: stopped.map((row) => row.line).join(', '), name }), line: stopped[0].number }]
    return [
      ...said('noList', of('noList')),
      ...said('noPrice', of('noPrice')),
      // Said on a save only: the notice above the lines already offers to try again.
      ...(only ? said('notRead', of('failed', 'asking')) : []),
    ]
  }

  /** What to say about the gaps of an incomplete document: those the member cannot fill are not asked for as fields. */
  function explained<T extends Missing>(gaps: T[]): { fields: T[]; said: { text: string; line: number }[] } {
    const mine = gaps.filter(({ field, line }) => field === 'price' && line !== undefined && gapOf(draft.lines[line - 1]) !== null)
    return { fields: gaps.filter((gap) => !mine.includes(gap)), said: gapsSaid(mine.map((gap) => gap.line!)) }
  }

  /** The grey note after the prices were read again. */
  function repricedSaid(): string | null {
    if (!repriced || wrongDay || goods.length === 0) return null
    const list = name || (standard?.name ?? '')
    if (repriced.why === 'customer' && repriced.from && repriced.from !== list) {
      return intl.formatMessage(message('priceList.held.customer'), { from: repriced.from, to: list })
    }
    if (repriced.why === 'line' || repriced.why === 'copy') {
      return noList ? null : intl.formatMessage(message(`priceList.held.${repriced.why}`), { name: list })
    }
    return intl.formatMessage(message('priceList.updated'))
  }

  const failedRead = locked && (ruleFailed || failure !== null || lineFailure !== undefined)
  function readAgain() {
    setFailure(null)
    setLineFailures([])
    setAttempt((previous) => previous + 1)
  }
  /** Puts the document on the company's today, at today's prices. */
  const toToday = () => reprice({ why: 'asked' }, { date: today || on })

  /** The note under a line's price: the selected list has none for its product. */
  function hint(line: LineDraft): string | null {
    if (held && line.productId) {
      const now = priceNow(line)
      if (now !== null) {
        return intl.formatMessage(message('priceList.held.now'), { name: name || standard?.name, price: showTyped(now, format) })
      }
      const gap = gapOf(line)
      if (gap === 'noList') return intl.formatMessage(message('priceList.held.noPrice'))
      if (gap === 'failed') return intl.formatMessage(message('priceList.held.unread'))
    }
    if (!mayUse || !line.productId || line.unlisted !== askedOf(listId, on, line.productId)) return null
    const kept = line.unitPrice.trim() !== ''
    return intl.formatMessage(message(kept ? 'priceList.noPriceKept' : 'priceList.noPrice'), { name })
  }

  const priced = draft.lines.some((line) => line.productId && line.unitPrice.trim() !== '')

  const said = failure ?? lineFailure ?? null

  return {
    /** No field for a company with no price list, unless the document already names one. */
    shown: locked ? listId !== '' : editable ? lists.length > 0 || listId !== '' || said !== null : listId !== '' && name !== '',
    selectable: mayUse && !locked && lists.length > 0,
    lists: offered,
    listId,
    name,
    failure: locked ? null : said,
    updating,
    // Where a notice above the lines offers it, the field does not repeat it.
    canUpdate: mayUse && (!locked || (held && !old && !wrongDay)) && listId !== '' && on !== '' && goods.length > 0,
    changed: changed && listId !== '' && priced,
    missed,
    choose,
    dateChanged: () => (held ? reprice({ why: 'date' }) : moved()),
    /** A saved document starts afresh. */
    settled() {
      setMissed(null)
      setChanged(false)
      setRepriced(null)
      setPricedFor('')
    },
    productChosen,
    update: () => (held ? Promise.resolve(toToday()) : update()),
    lock: locked
      ? {
          line: held ? intl.formatMessage(message(listId ? 'priceList.held.lock' : 'priceList.held.lock.noList')) : null,
          why: intl.formatMessage(message('priceList.held.why')),
        }
      : null,
    explained,
    /** What stands above the lines of a member held to the list. */
    notes: {
      failed: failedRead ? { retry: readAgain } : null,
      old: old ? { update: todaysList ? toToday : null } : null,
      day: wrongDay && !old ? { moved: repriced?.why === 'date' && goods.length > 0, toToday } : null,
      repriced: repricedSaid(),
      gaps: gapsSaid().map((gap) => gap.text),
    },
    hint,
  }
}
