import { useEffect, useState } from 'react'
import { useIntl } from 'react-intl'
import { useAuth } from '../auth/AuthProvider'
import { can } from '../auth/session'
import { useWindowState } from '../components/windowContext'
import { useDisplayFormat } from '../i18n/displayFormat'
import { formatQuantity } from '../i18n/format'
import { message, type MessageKey } from '../i18n/locale'
import type { Warehouse } from '../journal/api'
import { useVatWords } from '../sales/useVatWords'
import { countOpeningGoods, type FilledTemplate, type OpeningGoodsCount } from './openingFileApi'

/** How many goods a filled template would have, read again with `attempt`; null while unread, or when it cannot be read. */
function useGoodsCount(attempt: number) {
  const [count, setCount] = useState<OpeningGoodsCount | null>(null)
  const { visit } = useWindowState()
  useEffect(() => {
    const abort = new AbortController()
    countOpeningGoods(abort.signal).then(
      (read) => !abort.signal.aborted && setCount(read),
      // Unread, the empty template is still offered.
      () => {},
    )
    return () => abort.abort()
  }, [visit, attempt])
  return count
}

/**
 * The template to fill in: with the goods already written in it (ERPCO-959) where there are goods and a warehouse, and always
 * the empty one.
 */
export function OpeningTemplate({
  warehouses,
  attempt,
  bySeries,
  onDownload,
}: {
  /** Null until they are read. */
  warehouses: Warehouse[] | null
  attempt: number
  bySeries: boolean
  onDownload: (filled?: FilledTemplate) => void
}) {
  const intl = useIntl()
  const format = useDisplayFormat()
  const { user } = useAuth()
  const words = useVatWords()
  const goods = useGoodsCount(attempt)
  const [chosen, setChosen] = useState('')
  const active = warehouses?.filter((warehouse) => warehouse.isActive) ?? []
  const warehouse = active.find((one) => one.id === chosen) ?? active[0]
  const filled = warehouse && goods && goods.goods > 0 ? { ...goods, warehouseId: warehouse.id } : null
  const text = (id: MessageKey, values?: Record<string, string | number>) => intl.formatMessage(message(words(id)), values)
  const count = (value: number) => formatQuantity(String(value), format)
  const empty = (
    <button type="button" className="journal-button" onClick={() => onDownload()}>
      {text(filled ? 'openingFile.template.empty' : 'openingFile.template')}
    </button>
  )

  if (!filled) return <p>{empty}</p>

  return (
    <>
      {active.length > 1 && (
        <p>
          <label>
            {text('openingFile.filled.warehouse')}{' '}
            <select value={warehouse.id} onChange={(event) => setChosen(event.target.value)}>
              {active.map((one) => (
                <option key={one.id} value={one.id}>
                  {one.code} · {one.name}
                </option>
              ))}
            </select>
          </label>
        </p>
      )}
      {filled.files > 1 && (
        <p>
          {text('openingFile.filled.parts', {
            count: count(filled.goods),
            rows: count(filled.rowsPerFile),
            files: count(filled.files),
          })}
        </p>
      )}
      <p className="opening-templates">
        {filled.files === 1 ? (
          <button
            type="button"
            className="journal-button primary"
            onClick={() => onDownload({ warehouseId: filled.warehouseId, part: 1 })}
          >
            {text('openingFile.filled.download', { count: count(filled.goods) })}
          </button>
        ) : (
          Array.from({ length: filled.files }, (_, index) => index + 1).map((part) => (
            <button
              key={part}
              type="button"
              className="journal-button primary"
              onClick={() => onDownload({ warehouseId: filled.warehouseId, part })}
            >
              {text('openingFile.filled.part', { part: count(part), files: count(filled.files) })}
            </button>
          ))
        )}
        {empty}
      </p>
      {/* A cost is filled in only for who may see costs, and only where it is known: nothing more is promised. */}
      <p className="muted">
        {text(can(user, 'inventory.cost.read') ? 'openingFile.filled.hint' : 'openingFile.filled.hint.noCost')}
        {bySeries && ` ${text('openingFile.filled.series')}`}
      </p>
    </>
  )
}
