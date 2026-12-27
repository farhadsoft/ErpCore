import { useState } from 'react'
import type { StockGrouping } from './api'

/** What the stock report's settings dialog holds, apart from the date: that always starts at today. */
export interface StockSettings {
  groupBy: StockGrouping
  quantity: boolean
  value: boolean
  grandTotals: boolean
  detailRows: boolean
  negativeRed: boolean
  /** Series rows, and the states of what is in stock. */
  split: boolean
  /** Empty for all warehouses. */
  warehouseId: string
  /** Part of a product name; empty for every product. */
  product: string
}

export const DEFAULT_STOCK_SETTINGS: StockSettings = {
  groupBy: 'warehouse',
  quantity: true,
  value: true,
  grandTotals: true,
  detailRows: true,
  negativeRed: true,
  split: true,
  warehouseId: '',
  product: '',
}

/** The query of the report and of its downloads. */
export function stockQuery(settings: StockSettings, asOf: string): URLSearchParams {
  const query = new URLSearchParams({ groupBy: settings.groupBy })
  if (asOf) query.set('asOf', asOf)
  if (settings.warehouseId) query.set('warehouseId', settings.warehouseId)
  if (settings.product.trim()) query.set('product', settings.product.trim())
  // Ignored for a member who may not read stock.
  if (settings.split) query.set('split', 'true')
  return query
}

/** Anything stored that is not the expected kind of value falls back to its default. */
function load(key: string): StockSettings {
  let stored: Record<string, unknown> = {}
  try {
    stored = Object(JSON.parse(localStorage.getItem(key) ?? '{}')) as Record<string, unknown>
  } catch {
    // Unreadable or blocked storage: the defaults.
  }

  const flag = (name: 'quantity' | 'value' | 'grandTotals' | 'detailRows' | 'negativeRed' | 'split') => {
    const found = stored[name]
    return typeof found === 'boolean' ? found : DEFAULT_STOCK_SETTINGS[name]
  }
  const text = (name: 'warehouseId' | 'product') => {
    const found = stored[name]
    return typeof found === 'string' ? found : DEFAULT_STOCK_SETTINGS[name]
  }

  return {
    groupBy: stored.groupBy === 'product' ? 'product' : 'warehouse',
    quantity: flag('quantity'),
    value: flag('value'),
    grandTotals: flag('grandTotals'),
    detailRows: flag('detailRows'),
    negativeRed: flag('negativeRed'),
    split: flag('split'),
    warehouseId: text('warehouseId'),
    product: text('product'),
  }
}

/** The settings of one user in one company, in this browser: a warehouse or product filter means nothing in another company. */
export function useStockSettings(userId = '', tenantId = ''): [StockSettings, (settings: StockSettings) => void] {
  const key = `erpcore.reports.stock.${tenantId}.${userId}`
  const [stored, setStored] = useState(() => ({ key, settings: load(key) }))
  if (stored.key !== key) setStored({ key, settings: load(key) })

  function save(settings: StockSettings) {
    setStored({ key, settings })
    try {
      localStorage.setItem(key, JSON.stringify(settings))
    } catch {
      // Blocked storage: the settings last for this visit.
    }
  }

  return [stored.settings, save]
}
