import { useState } from 'react'
import { useIntl } from 'react-intl'
import { message, type MessageKey } from '../i18n/locale'
import { ProblemError } from '../metadata/api'
import { answerLost, type ActionKeys } from '../sales/actionKeys'
import { getStockDocument, type StockDocument } from './api'
import { transitChanged } from './transit'
import { useInventoryFailure } from './useInventoryFailure'

/** What the screen says once an action is recorded or refused as out of date; the warehouses' names are filled in there. */
export type Received = { said: (from: string, to: string) => string }

/** Refusals that mean the quantities on screen are no longer the document's. */
const STALE = new Set(['inventory.transfer_closed', 'inventory.transfer_more_than_open'])

export const quantitiesOf = (document: StockDocument) => document.lines.map((line) => `${line.open}/${line.goingBack}`).join()

export type Outcome = {
  onDone: (document: StockDocument, done: Received) => void
  /** Someone else acted meanwhile: the document as it is now, and nothing was recorded. */
  onStale: (document: StockDocument, stale: Received) => void
}

/**
 * Sends one action on a transfer. The keys belong to the open document, not to a form or a question: closing one and
 * trying again replays the same request instead of recording it twice.
 */
export function useTransferAction(document: StockDocument, keys: ActionKeys, { onDone, onStale }: Outcome, unknown: MessageKey) {
  const intl = useIntl()
  const reasonText = useInventoryFailure()
  const [busy, setBusy] = useState(false)
  const [failure, setFailure] = useState<string | null>(null)
  const text = (key: MessageKey, values?: Record<string, string | number>) => intl.formatMessage(message(key), values)

  async function run(input: unknown, call: (key: string) => Promise<StockDocument>, done: Received) {
    if (busy) return
    setFailure(null)
    setBusy(true)
    try {
      const next = await keys.run(JSON.stringify([document.id, input]), call)
      transitChanged()
      onDone(next, done)
    } catch (cause) {
      if (cause instanceof ProblemError && cause.code && STALE.has(cause.code)) {
        const now = await getStockDocument(document.id, new AbortController().signal).catch(() => null)
        if (now && quantitiesOf(now) !== quantitiesOf(document)) {
          const last = (now.receipts?.length ?? 0) > (document.receipts?.length ?? 0) ? now.receipts?.at(-1)?.kind : undefined
          // A receipt is what usually moved the quantities; a return or a write-off says itself.
          const key =
            last === 'returned' ? 'transit.stale.returned' : last === 'written_off' ? 'transit.stale.other' : 'transit.stale.received'
          transitChanged()
          onStale(now, { said: () => text(key) })
          return
        }
      }
      const { text: why } = reasonText(cause)
      setFailure(text(answerLost(cause) ? unknown : 'transit.receiveFailed', { reason: why }))
    } finally {
      setBusy(false)
    }
  }

  return { busy, failure, clearFailure: () => setFailure(null), run }
}
