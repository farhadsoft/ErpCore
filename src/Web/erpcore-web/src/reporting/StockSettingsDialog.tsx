import { useState, type FormEvent } from 'react'
import { Button } from 'react-aria-components'
import { useIntl } from 'react-intl'
import { DocumentDialog } from '../documents/DocumentDialog'
import type { Warehouse } from '../journal/api'
import { message, type MessageKey } from '../i18n/locale'
import type { StockGrouping } from './api'
import type { StockSettings } from './stockSettings'
import { useWindowState } from '../components/windowContext'
import { ProductNameField } from './ReportPickers'

/** "Settings…" of the stock report: nothing changes until "Generate". */
export function StockSettingsDialog({
  settings,
  asOf,
  today,
  warehouses,
  seesCost,
  offersSplit,
  onApply,
  onCancel,
}: {
  settings: StockSettings
  asOf: string
  today: string
  warehouses: Warehouse[]
  /** Without it the report has no value to switch on or off. */
  seesCost: boolean
  /** The company has series or states to show, or they are switched off here. */
  offersSplit: boolean
  onApply: (settings: StockSettings, asOf: string) => void
  onCancel: () => void
}) {
  const intl = useIntl()
  const { shown: onScreen } = useWindowState()
  const t = (key: MessageKey) => intl.formatMessage(message(key))
  const [draft, setDraft] = useState(settings)
  const [date, setDate] = useState(asOf)
  const set = (changed: Partial<StockSettings>) => setDraft((current) => ({ ...current, ...changed }))

  function submit(event: FormEvent) {
    event.preventDefault()
    onApply(draft, date || today)
  }

  const check = (name: 'quantity' | 'value' | 'grandTotals' | 'detailRows' | 'negativeRed' | 'split', label: MessageKey, disabled = false) => (
    <label className="check">
      <input type="checkbox" checked={draft[name]} disabled={disabled} onChange={(event) => set({ [name]: event.target.checked })} />
      {t(label)}
    </label>
  )

  // In a window that is not on screen the dialog waits (GH #477).
  if (!onScreen) return null

  return (
    <DocumentDialog title={t('reports.stock.settingsTitle')} onClose={onCancel} className="stock-settings">
      <form onSubmit={submit}>
        <div className="dialog-fields">
          <label>
            {t('reports.asOf')}
            <input type="date" autoFocus value={date} onChange={(event) => setDate(event.target.value)} />
          </label>
          <label>
            {t('reports.stock.grouping')}
            <select value={draft.groupBy} onChange={(event) => set({ groupBy: event.target.value as StockGrouping })}>
              <option value="warehouse">{t('reports.stock.byWarehouse')}</option>
              <option value="product">{t('reports.stock.byProduct')}</option>
            </select>
          </label>
          <label>
            {t('reports.stock.warehouse')}
            <select value={draft.warehouseId} onChange={(event) => set({ warehouseId: event.target.value })}>
              <option value="">{t('reports.stock.allWarehouses')}</option>
              {warehouses.map((warehouse) => (
                <option key={warehouse.id} value={warehouse.id}>
                  {warehouse.name}
                </option>
              ))}
              {/* A remembered warehouse the list does not have: it stays the choice until another one is picked. */}
              {draft.warehouseId && !warehouses.some((warehouse) => warehouse.id === draft.warehouseId) && (
                <option value={draft.warehouseId}>{draft.warehouseId}</option>
              )}
            </select>
          </label>
          <ProductNameField name={t('reports.stock.product')} text={draft.product} onText={(product) => set({ product })} />
        </div>
        {seesCost && (
          <fieldset>
            <legend>{t('reports.stock.indicators')}</legend>
            {/* The last indicator cannot be switched off: a report with no figures says nothing. */}
            {check('quantity', 'reports.column.quantity', !draft.value)}
            {check('value', 'reports.column.value', !draft.quantity)}
          </fieldset>
        )}
        <fieldset>
          <legend>{t('reports.stock.show')}</legend>
          {check('detailRows', 'reports.stock.detailRows')}
          {offersSplit && check('split', 'reports.stock.seriesRows')}
          {check('grandTotals', 'reports.stock.grandTotals')}
          {check('negativeRed', 'reports.stock.negativeRed')}
        </fieldset>
        <div className="modal-actions">
          <button type="submit" className="journal-button">
            {t('reports.stock.generate')}
            <kbd aria-hidden="true">Enter</kbd>
          </button>
          <Button className="journal-button" onPress={onCancel}>
            {t('journal.confirm.cancel')}
            <kbd aria-hidden="true">Esc</kbd>
          </Button>
        </div>
      </form>
    </DocumentDialog>
  )
}
