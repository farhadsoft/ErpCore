import { useEffect, useLayoutEffect, useRef, useState, type Dispatch, type SetStateAction } from 'react'
import { useIntl } from 'react-intl'
import { useAuth } from '../auth/AuthProvider'
import { can } from '../auth/session'
import { message } from '../i18n/locale'
import { inSentence, type Said } from '../i18n/useProblemTitle'
import { listPriceLists, lookUpPrices, type PriceList } from '../sales/api'
import type { Draft, LineDraft } from './draft'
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
}

export type PriceListState = ReturnType<typeof usePriceList>

/** The price list of a sales order or invoice: which one, the prices it fills in, and what it could not fill. */
export function usePriceList({ draft, setDraft, setSaved, editable, isNew, savedName }: Options) {
  const intl = useIntl()
  const reason = useFailureText()
  const { user } = useAuth()
  // Both price list routes are for people who write sales documents.
  const mayUse = editable && can(user, 'sales.write')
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
  }, [mayUse])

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
    const { patch, ask } = choiceOf(line, productId, listed)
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

  /** The note under a line's price: the selected list has none for its product. */
  function hint(line: LineDraft): string | null {
    if (!mayUse || !line.productId || line.unlisted !== askedOf(listId, on, line.productId)) return null
    const kept = line.unitPrice.trim() !== ''
    return intl.formatMessage(message(kept ? 'priceList.noPriceKept' : 'priceList.noPrice'), { name })
  }

  const priced = draft.lines.some((line) => line.productId && line.unitPrice.trim() !== '')

  const said = failure ?? lineFailure ?? null

  return {
    /** No field for a company with no price list, unless the document already names one. */
    shown: editable ? lists.length > 0 || listId !== '' || said !== null : listId !== '' && name !== '',
    selectable: mayUse && lists.length > 0,
    lists,
    listId,
    name,
    failure: said,
    updating,
    canUpdate: mayUse && listId !== '' && on !== '' && draft.lines.some((line) => line.productId),
    changed: changed && listId !== '' && priced,
    missed,
    choose(id: string) {
      chosen.current = true
      moved()
      setDraft((current) => ({ ...current, priceListId: id }))
    },
    dateChanged: moved,
    /** A saved document starts afresh. */
    settled() {
      setMissed(null)
      setChanged(false)
    },
    productChosen,
    update,
    hint,
  }
}
