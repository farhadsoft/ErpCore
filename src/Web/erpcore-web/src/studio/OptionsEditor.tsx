import { useIntl } from 'react-intl'
import { message, type MessageKey } from '../i18n/locale'
import type { OptionDraft } from './patch'

/** The choices of an `enum` field. Records store the value; the label is what people see. */
export function OptionsEditor({
  options,
  onChange,
}: {
  options: OptionDraft[]
  onChange: (options: OptionDraft[]) => void
}) {
  const intl = useIntl()
  const text = (id: MessageKey, values?: Record<string, number>) => intl.formatMessage(message(id), values)

  function edit(index: number, change: Partial<OptionDraft>) {
    onChange(options.map((option, at) => (at === index ? { ...option, ...change } : option)))
  }

  return (
    <fieldset>
      <legend>{text('studio.options')}</legend>
      <small>{text('studio.options.hint')}</small>
      {options.map((option, index) => (
        <div key={index}>
          <input
            type="text"
            aria-label={text('studio.options.valueOf', { number: index + 1 })}
            placeholder={text('studio.options.value')}
            value={option.value}
            readOnly={option.kept !== undefined}
            onChange={(event) => edit(index, { value: event.target.value })}
          />{' '}
          <input
            type="text"
            aria-label={text('studio.options.labelOf', { number: index + 1 })}
            placeholder={text('studio.options.label')}
            value={option.label}
            onChange={(event) => edit(index, { label: event.target.value })}
          />{' '}
          <button
            type="button"
            className="journal-button"
            aria-label={text('studio.options.removeNumber', { number: index + 1 })}
            disabled={options.length === 1}
            onClick={() => onChange(options.filter((_, at) => at !== index))}
          >
            {text('studio.options.remove')}
          </button>
        </div>
      ))}
      <button type="button" className="journal-button" onClick={() => onChange([...options, { value: '', label: '' }])}>
        {text('studio.options.add')}
      </button>
    </fieldset>
  )
}
