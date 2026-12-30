import { cleanup, fireEvent, render, screen, waitFor } from '@testing-library/react'
import { Button, Dialog, DialogTrigger, Popover } from 'react-aria-components'
import { afterEach, describe, expect, it } from 'vitest'
import { LocaleProvider, useLocaleChoice } from './LocaleProvider'
import { loadMessages, type Locale } from './locale'

const OPEN = 'open'

/** A popover as the app's menus open one: the UI library adds its own hidden button, labelled by the library, at both ends. */
function Screen() {
  const { choose } = useLocaleChoice()
  return (
    <>
      {(['az', 'en', 'pl', 'uk'] as const).map((locale) => (
        <button key={locale} type="button" onClick={() => void choose(locale)}>
          {locale}
        </button>
      ))}
      <DialogTrigger>
        <Button>{OPEN}</Button>
        <Popover>
          <Dialog aria-label={OPEN}>{OPEN}</Dialog>
        </Popover>
      </DialogTrigger>
    </>
  )
}

async function renderIn(locale: Locale) {
  render(
    <LocaleProvider initialLocale={locale} initialMessages={await loadMessages(locale)} storage={localStorage}>
      <Screen />
    </LocaleProvider>,
  )
}

function openPopover() {
  fireEvent.click(screen.getByRole('button', { name: OPEN }))
  return screen.findByRole('dialog')
}

describe('the labels the UI library writes itself (GH #1693)', () => {
  afterEach(cleanup)

  // The test browser is English, so a label that followed the browser and not the app would read "Dismiss" in all of these.
  it.each([
    ['az', 'Bağla'],
    ['pl', 'Zignoruj'],
    ['uk', 'Скасувати'],
    ['en', 'Dismiss'],
  ] as const)('are in the language of the app: %s', async (locale, label) => {
    await renderIn(locale)
    await openPopover()

    expect(screen.getAllByRole('button', { name: label }).length).toBeGreaterThan(0)
    if (locale !== 'en') expect(screen.queryByRole('button', { name: 'Dismiss' })).toBeNull()
  })

  it('follow a language switched without a reload', async () => {
    await renderIn('en')

    fireEvent.click(screen.getByRole('button', { name: 'az' }))
    await waitFor(() => expect(document.documentElement.lang).toBe('az'))
    await openPopover()

    expect(screen.getAllByRole('button', { name: 'Bağla' }).length).toBeGreaterThan(0)
    expect(screen.queryByRole('button', { name: 'Dismiss' })).toBeNull()
  })
})
