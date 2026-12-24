import { useState, type FormEvent } from 'react'
import { useIntl } from 'react-intl'
import { DocumentDialog } from '../../documents/DocumentDialog'
import { showTyped } from '../../documents/draft'
import { useDisplayFormat } from '../../i18n/displayFormat'
import { message, type MessageKey } from '../../i18n/locale'
import { percentCells, type Current, type PercentCell, type PriceRow } from './grid'
import { METHODS, percentUnits, STEPS, type Method, type Step } from './percent'

const METHOD_NAMES: Record<Method, MessageKey> = {
  arithmetic: 'priceSetting.percent.method.arithmetic',
  up: 'priceSetting.percent.method.up',
  down: 'priceSetting.percent.method.down',
}

const SAMPLE = 3

/**
 * Changes the new prices of the chosen price types by a percent, rounded to a step. Nothing is written while one result would be
 * refused; the sample shows the first rows before anything changes.
 */
export function PercentDialog({
  rows,
  current,
  listIds,
  listName,
  preferred,
  onApply,
  onClose,
}: {
  rows: PriceRow[]
  current: Current
  listIds: string[]
  listName: (id: string) => string
  /** The price type the sample shows when it is chosen: the company's default. */
  preferred: string | undefined
  onApply: (cells: PercentCell[]) => void
  onClose: () => void
}) {
  const intl = useIntl()
  const t = (key: MessageKey, values?: Record<string, string | number>) => intl.formatMessage(message(key), values)
  const format = useDisplayFormat()
  const [chosen, setChosen] = useState<ReadonlySet<string>>(() => new Set(listIds))
  const [percent, setPercent] = useState('')
  const [step, setStep] = useState<Step>('0.01')
  const [method, setMethod] = useState<Method>('arithmetic')

  const targets = listIds.filter((id) => chosen.has(id))
  const cells = percentCells(rows, current, { listIds: targets, percent, step, method })
  const negative = cells.filter((cell) => cell.refused === 'negative').length
  const tooLarge = cells.filter((cell) => cell.refused === 'tooLarge').length
  const notNumber = percent.trim() !== '' && percentUnits(percent) === null
  const sampled = preferred !== undefined && chosen.has(preferred) ? preferred : targets[0]
  const sample = cells.filter((cell) => cell.listId === sampled).slice(0, SAMPLE)
  const ready = cells.length > 0 && negative === 0 && tooLarge === 0

  function submit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    if (ready) onApply(cells)
  }

  return (
    <DocumentDialog title={t('priceSetting.percent.title')} onClose={onClose}>
      <form className="dialog-fields" onSubmit={submit}>
        <fieldset>
          <legend>{t('priceSetting.priceTypes')}</legend>
          {listIds.map((id) => (
            <label key={id} className="check">
              <input
                type="checkbox"
                checked={chosen.has(id)}
                onChange={(event) =>
                  setChosen((now) => {
                    const next = new Set(now)
                    if (event.target.checked) next.add(id)
                    else next.delete(id)
                    return next
                  })
                }
              />
              {listName(id)}
            </label>
          ))}
        </fieldset>
        <label>
          {t('priceSetting.percent.value')}
          <input
            type="text"
            inputMode="decimal"
            autoFocus
            autoComplete="off"
            aria-invalid={notNumber || undefined}
            value={percent}
            onChange={(event) => setPercent(event.target.value)}
          />
        </label>
        <label>
          {t('priceSetting.percent.step')}
          <select value={step} onChange={(event) => setStep(event.target.value as Step)}>
            {STEPS.map((value) => (
              <option key={value} value={value}>
                {showTyped(value, format)}
              </option>
            ))}
          </select>
        </label>
        <label>
          {t('priceSetting.percent.method')}
          <select value={method} onChange={(event) => setMethod(event.target.value as Method)}>
            {METHODS.map((value) => (
              <option key={value} value={value}>
                {t(METHOD_NAMES[value])}
              </option>
            ))}
          </select>
        </label>
        <p className="muted">{t('priceSetting.percent.note')}</p>
        {sample.length > 0 && (
          <table className="journal-table">
            <caption>{t('priceSetting.percent.sample', { list: listName(sampled) })}</caption>
            <thead>
              <tr>
                <th>{t('form.line.product')}</th>
                <th className="amount">{t('priceSetting.percent.now')}</th>
                <th className="amount">{t('priceSetting.percent.result')}</th>
              </tr>
            </thead>
            <tbody>
              {sample.map((cell) => (
                <tr key={`${cell.key}:${cell.listId}`}>
                  <td>{cell.name}</td>
                  <td className="amount">{showTyped(cell.now, format)}</td>
                  <td className={cell.refused ? 'amount error' : 'amount'}>
                    {cell.result === '' ? '—' : showTyped(cell.result, format)}
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        )}
        {negative > 0 && (
          <p role="alert" className="error">
            {t('priceSetting.percent.negative', { n: negative })}
          </p>
        )}
        {tooLarge > 0 && (
          <p role="alert" className="error">
            {t('priceSetting.percent.tooLarge', { n: tooLarge })}
          </p>
        )}
        <div className="modal-actions">
          <button type="submit" className="journal-button primary" disabled={!ready}>
            {t('priceSetting.percent.apply')}
            <kbd aria-hidden="true">Enter</kbd>
          </button>
          <button type="button" className="journal-button" onClick={onClose}>
            {t('journal.confirm.cancel')}
            <kbd aria-hidden="true">Esc</kbd>
          </button>
        </div>
      </form>
    </DocumentDialog>
  )
}
