import { Button, Menu, MenuItem, MenuTrigger, Popover } from 'react-aria-components'
import { useIntl } from 'react-intl'
import { SoonButton } from '../components/Soon'
import { message, type MessageKey } from '../i18n/locale'

export type CreateItem = {
  id: string
  label: MessageKey
  onChoose: () => void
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
        <Menu className="menu" onAction={(key) => items.find((item) => item.id === key)?.onChoose()}>
          {items.map((item) => {
            const name = intl.formatMessage(message(item.label))
            return (
              <MenuItem key={item.id} id={item.id} className="menu-item" textValue={name}>
                {name}
              </MenuItem>
            )
          })}
        </Menu>
      </Popover>
    </MenuTrigger>
  )
}
