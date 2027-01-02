import { readFileSync } from 'node:fs'
import { cleanup, fireEvent, render, screen, within } from '@testing-library/react'
import { useState, type ComponentProps } from 'react'
import { IntlProvider } from 'react-intl'
import { afterEach, describe, expect, it } from 'vitest'
import az from '../locales/az.json'
import { NO_SERIES, takenElsewhere, type ProductSeries, type SeriesValue } from './series'
import { SeriesField } from './SeriesField'
import { SERIES, STOCK } from './testing'

/* The one series field of every document: what the phone round of ERPCO-1133 found in it. */

afterEach(cleanup)

const kept: ProductSeries = { list: SERIES, stock: STOCK, total: null, states: false }

type Props = Partial<Omit<ComponentProps<typeof SeriesField>, 'value' | 'onChange'>> & { start?: SeriesValue }

function Field({ start = NO_SERIES, ...props }: Props) {
  const [value, setValue] = useState(start)
  return (
    <SeriesField
      series={kept}
      mode="pick"
      warehouseId="w-1"
      unit="MTR"
      ariaLabel="Seriya"
      {...props}
      value={value}
      onChange={setValue}
    />
  )
}

function show(props: Props = {}) {
  render(
    <IntlProvider locale="az" messages={az} defaultLocale="en">
      <Field {...props} />
    </IntlProvider>,
  )
  return screen.getByRole<HTMLInputElement>('combobox', { name: 'Seriya' })
}

const type = (box: HTMLElement, value: string) => fireEvent.change(box, { target: { value } })
const options = () => within(screen.getByRole('listbox')).queryAllByRole('option')
const texts = () => options().map((option) => option.textContent?.replaceAll('\u00a0', ' '))
const said = (key: keyof typeof az, values: Record<string, string | number> = {}) =>
  Object.entries(values).reduce((text, [name, value]) => text.replace(`{${name}}`, String(value)), az[key])

const chosen: SeriesValue = { id: 's-2409', name: 'L-2409' }

describe('typing in the series field (point 1)', () => {
  it('says that nothing in the warehouse matches, and does not close the list', () => {
    const box = show()
    fireEvent.focus(box)
    type(box, '999')

    expect(options()).toHaveLength(0)
    expect(screen.getByRole('listbox').textContent).toBe(said('series.notFoundInWarehouse', { typed: '999' }))
  })

  it('says it in the plain words where no warehouse is chosen', () => {
    const box = show({ warehouseId: '' })
    fireEvent.focus(box)
    type(box, '999')

    expect(screen.getByRole('listbox').textContent).toContain(said('select.notFound', { name: '999' }))
  })

  it.each(['l2409', 'l 2409', 'L–2409', ' 24 09 '])('finds L-2409 typed as "%s"', (typed) => {
    const box = show()
    fireEvent.focus(box)
    type(box, typed)

    expect(texts()).toEqual(['L-2409 · qalıq 6 Metr'])
  })
})

describe('one series left by what is typed (ERPCO-1139)', () => {
  const typeInto = (typed: string, props: Props = {}) => {
    const box = show(props)
    fireEvent.focus(box)
    type(box, typed)
    return box
  }

  // `fireEvent` says false where the key was claimed: Tab must still move the focus on.
  it.each([
    ['Enter', false],
    ['Tab', true],
  ])('is marked, and %s takes it', (key, passes) => {
    const box = typeInto('24 09')
    expect(options()[0].getAttribute('aria-selected')).toBe('true')

    expect(fireEvent.keyDown(box, { key })).toBe(passes)
    expect(box.value).toBe('L-2409')
    expect(screen.queryByRole('listbox')).toBeNull()
  })

  it.each(['Enter', 'Tab'])('is not there while two are left: %s takes none', (key) => {
    const box = typeInto('L-2')
    fireEvent.keyDown(box, { key })

    expect(box.value).toBe('L-2')
  })

  it('is not taken from a list nothing was typed into', () => {
    const box = show({ warehouseId: 'w-2' })
    fireEvent.focus(box)
    expect(options()).toHaveLength(1)
    fireEvent.keyDown(box, { key: 'Tab' })

    expect(box.value).toBe('')
  })

  it('leaves a new name as typed where goods come in', () => {
    const box = typeInto('2409', { mode: 'receive' })
    fireEvent.keyDown(box, { key: 'Tab' })

    expect(box.value).toBe('2409')
  })

  it.each(['L-24', 'L24', 'l 24'])('does not stand for a series that is not offered, typed as %s', (typed) => {
    const list = [...SERIES, { id: 's-24', value: 'L-24', isActive: true, version: 1 }]
    const box = typeInto(typed, { series: { ...kept, list } })
    expect(texts()).toEqual(['L-2409 · qalıq 6 Metr'])
    fireEvent.keyDown(box, { key: 'Tab' })

    expect(box.value).toBe(typed)
  })

  it('is taken when named in full, though a series that is not offered differs from it by a dash only', () => {
    const list = [...SERIES, { id: 's-twin', value: 'L2409', isActive: true, version: 1 }]
    const box = typeInto('L-2409', { series: { ...kept, list } })
    fireEvent.keyDown(box, { key: 'Enter' })

    expect(screen.queryByRole('listbox')).toBeNull()
  })

  it('leaves Ctrl+Enter to the document once the series is chosen', () => {
    const box = typeInto('L-2409')

    expect(fireEvent.keyDown(box, { key: 'Enter', ctrlKey: true })).toBe(true)
  })
})

describe('the open series list (point 2)', () => {
  it('is placed in the room the window has, as the product list is', () => {
    fireEvent.focus(show())

    expect(screen.getByRole('listbox').style.getPropertyValue('--list-room')).not.toBe('')
  })
})

describe('a series another line takes (point 3)', () => {
  const taken = [{ seriesId: 's-2409', line: 1, quantity: '6' }]

  it('names that line in the list and under the chosen field', () => {
    const box = show({ taken })
    fireEvent.focus(box)

    expect(options()[1].querySelector('.series-taken')!.textContent).toBe(said('series.taken', { line: 1 }))
    expect(options()[0].querySelector('.series-taken')).toBeNull()

    fireEvent.click(options()[1])
    expect(screen.getByText(said('series.taken', { line: 1 }))).toBeTruthy()
  })

  it('is counted from the other lines of the same product only, numbered as on screen', () => {
    const line = (productId: string, seriesId: string | undefined, quantity = '1') => ({ productId, seriesId, quantity })

    expect(takenElsewhere([line('p', 's'), line('q', 's'), line('p', ''), line('p', 's', '2'), line('p', undefined)], 0)).toEqual([
      { seriesId: 's', line: 4, quantity: '2' },
    ])
  })
})

describe('the series list opened again (point 4)', () => {
  it('shows every series, with the chosen one marked', () => {
    const box = show({ start: chosen })
    fireEvent.focus(box)

    expect(texts()).toEqual(['L-2301 · qalıq 4 Metr', 'L-2409 · qalıq 6 Metr'])
    expect(options().map((option) => option.getAttribute('aria-selected'))).toEqual(['false', 'true'])
    expect(box.getAttribute('aria-activedescendant')).toBe(options()[1].id)
  })

  it('stays narrowed once the full name is typed', () => {
    const box = show()
    fireEvent.focus(box)
    type(box, 'L-2409')

    expect(texts()).toEqual(['L-2409 · qalıq 6 Metr'])
    expect(options()[0].getAttribute('aria-selected')).toBe('true')
  })

  it('moves the mark from the chosen series with the arrows', () => {
    const box = show({ start: chosen })
    fireEvent.focus(box)
    fireEvent.keyDown(box, { key: 'ArrowUp' })

    expect(options().map((option) => option.getAttribute('aria-selected'))).toEqual(['true', 'false'])
  })
})

describe('the series list with no warehouse chosen (point 5)', () => {
  it('says why no quantity is shown', () => {
    fireEvent.focus(show({ warehouseId: '', mode: 'receive' }))

    expect(screen.getByRole('listbox').textContent).toContain(az['series.chooseWarehouse'])
    expect(options().length).toBeGreaterThan(0)
  })

  it('says nothing of it in a count, which shows no quantity at all', () => {
    fireEvent.focus(show({ warehouseId: '', mode: 'count' }))

    expect(screen.queryByText(az['series.chooseWarehouse'])).toBeNull()
  })
})

describe('a series with less than the line asks for (point 6)', () => {
  const short = () => options().map((option) => option.hasAttribute('data-short'))

  it('is dimmed where it stands, and can still be chosen', () => {
    const box = show({ needed: '5' })
    fireEvent.focus(box)

    // The order by name stays.
    expect(texts()).toEqual(['L-2301 · qalıq 4 Metr', 'L-2409 · qalıq 6 Metr'])
    expect(short()).toEqual([true, false])
    fireEvent.click(options()[0])
    expect(box.value).toBe('L-2301')
  })

  it('counts what the other lines take of it', () => {
    fireEvent.focus(show({ needed: '2,5', taken: [{ seriesId: 's-2409', line: 1, quantity: '4' }] }))

    expect(short()).toEqual([false, true])
  })

  it.each(['', '0', 'abc'])('dims none while the line asks for "%s"', (needed) => {
    fireEvent.focus(show({ needed }))

    expect(short()).toEqual([false, false])
  })

  it('has a colour of its own in the sheet', () => {
    const sheet = readFileSync(`${process.cwd()}/src/styles/components.css`, 'utf8')

    expect(sheet.split("\n.series-field [role='option'][data-short] {")[1].split('\n}')[0]).toContain('color: var(--ink-3)')
  })
})

describe('what is left of the chosen series (first nit)', () => {
  const left = () => document.querySelector('.series-left')?.textContent?.replaceAll('\u00a0', ' ')

  it('stays under the field after the choice', () => {
    const box = show()
    fireEvent.focus(box)
    fireEvent.click(options()[1])

    expect(screen.queryByRole('listbox')).toBeNull()
    expect(left()).toBe('Qalıq: 6 Metr')
  })

  it.each<[string, Props]>([
    ['in a count, which is blind', { mode: 'count' }],
    ['on a document in the books', { leftHidden: true }],
    ['with no warehouse chosen', { warehouseId: '' }],
  ])('is not said %s', (_, props) => {
    show({ start: chosen, ...props })

    expect(left()).toBeUndefined()
  })
})
