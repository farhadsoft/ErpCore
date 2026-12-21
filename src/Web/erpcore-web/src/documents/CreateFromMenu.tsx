import { Button, Menu, MenuItem, MenuTrigger, Popover } from 'react-aria-components'
import { useIntl } from 'react-intl'
import { SoonButton } from '../components/Soon'
import { message, type MessageKey } from '../i18n/locale'

export type CreateItem = {
  id: string
  label: MessageKey
  /** Absent for a document that cannot be made yet: it is listed, disabled, as "Tezliklə". */
  onChoose?: () => void
}

/** "Əsasında yarat ▾": the documents that can be made from the one on screen. */
export function CreateFromMenu({ items, offReason }: { items: CreateItem[]; offReason: string | null }) {
  const intl = useIntl()
  const label = `${intl.formatMessage(message('form.action.basedOn'))} ▾`

  if (offReason !== null) {
    return (
      <SoonButton className="journal-button" reason={offReason}>
        {label}
      </SoonButton>
    )
  }

  return (
    <MenuTrigger>
      <Button className="journal-button">{label}</Button>
      <Popover className="menu-popover" placement="bottom end">
        <Menu
          className="menu"
          disabledKeys={items.filter((item) => !item.onChoose).map((item) => item.id)}
          onAction={(key) => items.find((item) => item.id === key)?.onChoose?.()}
        >
          {items.map((item) => {
            const name = intl.formatMessage(message(item.label))
            const text = item.onChoose ? name : intl.formatMessage(message('form.basedOn.soon'), { name })
            return (
              <MenuItem key={item.id} id={item.id} className="menu-item" textValue={text}>
                {text}
              </MenuItem>
            )
          })}
        </Menu>
      </Popover>
    </MenuTrigger>
  )
}
