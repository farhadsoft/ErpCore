import { useRef, useState } from 'react'
import { useIntl } from 'react-intl'
import { ReferenceSelect } from '../documents/ReferenceSelect'
import { message } from '../i18n/locale'

/** A record chosen in a report's parameters: the id the server filters by, and the name shown. */
export interface Picked {
  id: string
  label: string
}

export const NOTHING_PICKED: Picked = { id: '', label: '' }

/**
 * A report filter that is a record of the catalog (a product, a customer), picked the way a document picks it: typing offers quick
 * matches, the "…" button or F4 opens the selection window. Typing again clears the choice, so a name on screen is always the record
 * whose id the report sends, and text that was typed and not chosen sends nothing.
 */
export function ReportReference({
  entity,
  name,
  picked,
  onPick,
}: {
  entity: 'product' | 'customer'
  /** The label of the field. */
  name: string
  picked: Picked
  onPick: (picked: Picked) => void
}) {
  const intl = useIntl()
  return (
    <label>
      {name}
      <ReferenceSelect
        entity={entity}
        ariaLabel={name}
        value={picked.id}
        label={picked.label}
        creatable={false}
        onChange={(id, label) => onPick({ id, label })}
        inputProps={{ placeholder: intl.formatMessage(message('journal.filter.statusAll')) }}
      />
    </label>
  )
}

/**
 * The product filter of the stock report. The server reads it as a part of a product name, so the field holds text: typed freely, or
 * filled with a name chosen from the quick matches or the catalog window. What is typed and not chosen goes through as it was typed.
 */
export function ProductNameField({ name, text, onText }: { name: string; text: string; onText: (text: string) => void }) {
  const intl = useIntl()
  // A name that came with the dialog (the last settings) is shown as a choice; typing replaces it.
  const [chosen, setChosen] = useState(text === '' ? '' : 'remembered')
  const choice = useRef(chosen)
  const typed = useRef(text)

  return (
    <label>
      {name}
      <ReferenceSelect
        entity="product"
        ariaLabel={name}
        value={chosen}
        label={text}
        creatable={false}
        freeText
        onChange={(id, label) => {
          choice.current = id
          setChosen(id)
          // Clearing is what typing does to a choice: the field then holds what was typed.
          onText(id ? label : typed.current)
        }}
        onQueryChange={(query) => {
          typed.current = query
          if (choice.current === '') onText(query)
        }}
        inputProps={{ placeholder: intl.formatMessage(message('journal.filter.statusAll')) }}
      />
    </label>
  )
}
