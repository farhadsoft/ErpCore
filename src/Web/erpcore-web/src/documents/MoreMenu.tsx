import { Fragment } from 'react'
import { Button, Menu, MenuItem, MenuTrigger, Popover, Separator, Text } from 'react-aria-components'
import { useIntl } from 'react-intl'
import { message, type MessageKey } from '../i18n/locale'

export type MoreItem = {
  id: string
  label: MessageKey
  /** Why it cannot be chosen now; shown under its name. */
  offReason?: string | null
  onChoose: () => void
  /** Set apart from the items before it. */
  apart?: boolean
}

/** "Daha çox ▾": on a phone, the form's buttons that do not fit beside each other (GH #820). */
export function MoreMenu({ items, busy }: { items: MoreItem[]; busy: boolean }) {
  const intl = useIntl()

  return (
    <MenuTrigger>
      <Button className="journal-button">{`${intl.formatMessage(message('form.action.overflow'))} ▾`}</Button>
      <Popover className="menu-popover more-popover" placement="bottom start">
        <Menu
          className="menu"
          disabledKeys={items.filter((item) => busy || item.offReason).map((item) => item.id)}
          onAction={(key) => items.find((item) => item.id === key)?.onChoose()}
        >
          {items.map((item) => {
            const name = intl.formatMessage(message(item.label))
            return (
              <Fragment key={item.id}>
                {item.apart && <Separator className="menu-separator" />}
                <MenuItem id={item.id} className="menu-item" textValue={name}>
                  <Text slot="label">{name}</Text>
                  {item.offReason && <Text slot="description">{item.offReason}</Text>}
                </MenuItem>
              </Fragment>
            )
          })}
        </Menu>
      </Popover>
    </MenuTrigger>
  )
}
