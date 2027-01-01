import { cleanup, fireEvent, render as renderPlain, screen, waitFor } from '@testing-library/react'
import type { ReactElement, ReactNode } from 'react'
import { IntlProvider } from 'react-intl'
import { afterEach, describe, expect, it, vi } from 'vitest'
import az from '../locales/az.json'
import en from '../locales/en.json'
import pl from '../locales/pl.json'
import uk from '../locales/uk.json'
import type { EntityDefinition, FieldDefinition, RecordView } from '../metadata/types'
import { hasUnsavedChanges, resetUnsavedChanges } from '../unsaved'
import { MetadataForm } from './MetadataForm'

function render(ui: ReactElement, locale: 'en' | 'az' = 'en') {
  const messages = locale === 'az' ? az : en
  const wrapper = ({ children }: { children: ReactNode }) => (
    <IntlProvider locale={locale} messages={messages}>
      {children}
    </IntlProvider>
  )
  return renderPlain(ui, { wrapper })
}

function definition(fields: FieldDefinition[]): EntityDefinition {
  return { name: 'widget', label: { en: 'Widget' }, fields }
}

const creditLimit: FieldDefinition = { name: 'creditLimit', type: 'money', precision: 2, label: { en: 'Credit limit' } }

const discount: FieldDefinition = { name: 'x_discount', type: 'number', precision: 2, label: { en: 'Discount' } }

/** Answers every API call the form (and a reference picker) makes, and hands the fake back for call counts. */
function stubApi(definitions: EntityDefinition[] = [], items: RecordView[] = []) {
  const fake = vi.fn(async (input: RequestInfo | URL) => {
    const url = String(input)
    const found = definitions.find((candidate) => url.includes(`/entities/${candidate.name}`))
    const body = found ?? { items, nextCursor: null }
    return new Response(JSON.stringify(body), {
      status: 200,
      headers: { 'Content-Type': 'application/json' },
    })
  })
  vi.stubGlobal('fetch', fake)
  return fake
}

function submit(container: HTMLElement) {
  const form = container.querySelector('form')
  if (!form) throw new Error('the form did not render')
  fireEvent.submit(form)
}

describe('MetadataForm', () => {
  // Decision 217: in a money field only; a number may well have three decimals.
  it('refuses an amount that could be a thousand or a fraction, and takes the same text as a number', () => {
    const submitted: Record<string, unknown>[] = []
    const rate: FieldDefinition = { name: 'x_rate', type: 'number', precision: 3, label: { en: 'Rate' } }
    const fields: FieldDefinition[] = [{ ...creditLimit, precision: 3 }, rate]
    const stored = { creditLimit: { amount: '', currency: 'PLN' } }
    const { container } = render(<MetadataForm definition={definition(fields)} initial={stored} onSubmit={(data) => submitted.push(data)} />)

    fireEvent.change(screen.getByLabelText(/^Credit limit/), { target: { value: '1.250' } })
    fireEvent.change(screen.getByLabelText(/^Rate/), { target: { value: '1.250' } })
    submit(container)

    const said = en['record.amountMark'].replace('{typed}', '1.250').replace('{whole}', '1250').replace('{fraction}', '1.25')
    expect(screen.getByRole('alert').textContent).toContain(said)
    expect(screen.getByRole('alert').textContent).not.toContain('Rate')
    expect(submitted).toEqual([])

    fireEvent.change(screen.getByLabelText(/^Credit limit/), { target: { value: '1250' } })
    submit(container)

    expect(submitted).toHaveLength(1)
  })

  afterEach(() => {
    cleanup()
    vi.unstubAllGlobals()
    resetUnsavedChanges()
  })

  it('sends an amount of many digits and a decimal exactly as typed, as text', () => {
    const submitted: Record<string, unknown>[] = []
    const { container } = render(
      <MetadataForm definition={definition([creditLimit, discount])} onSubmit={(data) => submitted.push(data)} />,
    )

    const amount = screen.getByLabelText(/Credit limit/)
    expect(amount.getAttribute('type')).toBe('text')
    expect(amount.getAttribute('inputmode')).toBe('decimal')

    fireEvent.change(amount, { target: { value: '12345678901234567.89' } })
    fireEvent.change(screen.getByLabelText('Currency'), { target: { value: 'PLN' } })
    fireEvent.change(screen.getByLabelText(/Discount/), { target: { value: '0.1' } })
    submit(container)

    expect(submitted).toEqual([
      { creditLimit: { amount: '12345678901234567.89', currency: 'PLN' }, x_discount: '0.1' },
    ])
  })

  it('turns the comma of a local keyboard into a point and still shows the comma', () => {
    const submitted: Record<string, unknown>[] = []
    const { container } = render(
      <MetadataForm definition={definition([discount])} onSubmit={(data) => submitted.push(data)} />,
    )

    const input = screen.getByLabelText<HTMLInputElement>(/Discount/)
    fireEvent.change(input, { target: { value: '12,5' } })
    submit(container)

    expect(submitted).toEqual([{ x_discount: '12.5' }])
    expect(input.value).toBe('12,5')
  })

  it('refuses a decimal the API would refuse, without saving', () => {
    const submitted: Record<string, unknown>[] = []
    const { container } = render(
      <MetadataForm definition={definition([discount])} onSubmit={(data) => submitted.push(data)} />,
    )

    fireEvent.change(screen.getByLabelText(/Discount/), { target: { value: '1.234,5' } })
    submit(container)

    expect(screen.getByText(en['record.decimal'])).toBeTruthy()
    expect(submitted).toEqual([])
  })

  it('names an empty required field in the app language, in its own message, and sends nothing (GH #771)', () => {
    const onSubmit = vi.fn()
    const { container } = render(
      <MetadataForm
        definition={definition([{ name: 'name', type: 'string', required: true, label: { en: 'Name', az: 'Ad' } }])}
        onSubmit={onSubmit}
        locale="az"
      />,
      'az',
    )
    expect(container.querySelector('form')?.hasAttribute('novalidate')).toBe(true)

    submit(container)

    expect(screen.getByRole('alert').textContent).toBe(`${az['validation.summary.notSaved']} Ad: ${az['validation.required']}`)
    expect(document.activeElement).toBe(screen.getByLabelText(/^Ad/))
    expect(onSubmit).not.toHaveBeenCalled()
  })

  it('refuses an empty required reference, which a hidden input cannot enforce on its own', () => {
    stubApi([{ name: 'supplier-form', label: { en: 'Supplier' }, fields: [{ name: 'name', type: 'string', label: { en: 'Name' } }] }])
    const submitted: Record<string, unknown>[] = []
    const fields: FieldDefinition[] = [
      { name: 'owner', type: 'reference', reference: 'supplier-form', required: true, label: { en: 'Owner' } },
    ]
    const { container } = render(
      <MetadataForm definition={definition(fields)} onSubmit={(data) => submitted.push(data)} />,
    )

    submit(container)

    const box = screen.getByRole('alert')
    expect(box.textContent).toBe(`${en['validation.summary.notSaved']} Owner: ${en['validation.required']}`)
    // "Required" is said once, by the box: nothing under the field. The visible box is the one marked and focused.
    expect(container.querySelector('.field-error')).toBeNull()
    const owner = screen.getByRole('combobox', { name: 'Owner' })
    expect(document.activeElement).toBe(owner)
    expect(owner.getAttribute('aria-invalid')).toBe('true')
    expect(owner.getAttribute('aria-describedby')).toBe(box.querySelector('button')!.id)
    expect(submitted).toEqual([])
  })

  it('takes a reference off the box once a record is chosen, and not when its name is only typed (GH #822)', async () => {
    stubApi(
      [{ name: 'supplier-form', label: { en: 'Supplier' }, fields: [{ name: 'name', type: 'string', filterable: true, label: { en: 'Name' } }] }],
      [{ id: 's1', version: 1, data: { name: 'Alfa MMC' } } as unknown as RecordView],
    )
    const fields: FieldDefinition[] = [
      { name: 'owner', type: 'reference', reference: 'supplier-form', required: true, label: { en: 'Owner' } },
    ]
    const { container } = render(<MetadataForm definition={definition(fields)} onSubmit={() => {}} />)
    await screen.findByRole('combobox', { name: 'Owner' })
    submit(container)

    fireEvent.input(screen.getByRole('combobox', { name: 'Owner' }), { target: { value: 'Alfa' } })
    expect(screen.queryByRole('alert')).not.toBeNull()
    fireEvent.click(await screen.findByRole('option', { name: 'Alfa MMC' }))

    expect(screen.queryByRole('alert')).toBeNull()
    expect(screen.getByRole('combobox', { name: 'Owner' }).getAttribute('aria-invalid')).toBeNull()
  })

  it('names every fault of one press at once, in page order, its own checks with the browser’s (GH #822)', () => {
    const onSubmit = vi.fn()
    const { container } = render(
      <MetadataForm
        definition={definition([
          { name: 'name', type: 'string', required: true, label: { en: 'Name' } },
          discount,
          creditLimit,
          { name: 'code', type: 'string', required: true, label: { en: 'Code' } },
        ])}
        onSubmit={onSubmit}
      />,
    )
    fireEvent.change(screen.getByLabelText(/Discount/), { target: { value: '1.234,5' } })
    fireEvent.change(screen.getByLabelText(/Credit limit/), { target: { value: '10' } })

    submit(container)

    const box = screen.getByRole('alert')
    expect([...box.querySelectorAll('button')].map((line) => line.textContent)).toEqual([
      `Name: ${en['validation.required']}`,
      `Discount: ${en['record.decimal']}`,
      `Credit limit (${en['record.currency']}): ${en['validation.required']}`,
      `Code: ${en['validation.required']}`,
    ])
    expect(box.textContent).toContain('Not saved. To fix: 4')
    // Under a field only what says more than "required".
    expect([...container.querySelectorAll('.field-error')].map((under) => under.textContent)).toEqual([en['record.decimal']])
    expect(screen.getByLabelText('Currency').getAttribute('aria-invalid')).toBe('true')
    expect(screen.getByLabelText(/Discount/).getAttribute('aria-invalid')).toBe('true')
    expect(onSubmit).not.toHaveBeenCalled()

    fireEvent.input(screen.getByLabelText(/Discount/), { target: { value: '1.5' } })
    expect(box.textContent).toContain('To fix: 3')
    expect(container.querySelector('.field-error')).toBeNull()
  })

  it('loads a target definition once when two reference fields share it', async () => {
    const fake = stubApi([
      { name: 'shared-target', label: { en: 'Target' }, fields: [{ name: 'name', type: 'string', label: { en: 'Name' } }] },
    ])
    const fields: FieldDefinition[] = [
      { name: 'buyer', type: 'reference', reference: 'shared-target', label: { en: 'Buyer' } },
      { name: 'seller', type: 'reference', reference: 'shared-target', label: { en: 'Seller' } },
    ]
    render(<MetadataForm definition={definition(fields)} onSubmit={() => undefined} />)

    const definitionCalls = () =>
      fake.mock.calls.filter(([input]) => String(input).includes('/entities/shared-target')).length

    await waitFor(() => expect(definitionCalls()).toBeGreaterThan(0))
    expect(definitionCalls()).toBe(1)
  })

  it('renders neither an archived nor a hidden field, and sends neither', () => {
    const fields: FieldDefinition[] = [
      { name: 'name', type: 'string', label: { en: 'Name' } },
      { name: 'x_gone', type: 'string', archived: true, label: { en: 'Gone' } },
      { name: 'x_hidden', type: 'string', hidden: true, label: { en: 'Hidden' } },
    ]
    const submitted: Record<string, unknown>[] = []
    const { container } = render(
      <MetadataForm definition={definition(fields)} onSubmit={(data) => submitted.push(data)} />,
    )

    expect(screen.queryByLabelText('Gone')).toBeNull()
    expect(screen.queryByLabelText('Hidden')).toBeNull()

    fireEvent.change(screen.getByLabelText('Name'), { target: { value: 'Acme' } })
    submit(container)

    expect(submitted).toEqual([{ name: 'Acme' }])
  })

  it('counts as unsaved work from the first edit until a save unmounts it', () => {
    const { unmount } = render(
      <MetadataForm definition={definition([discount])} onSubmit={() => undefined} />,
    )
    expect(hasUnsavedChanges()).toBe(false)

    fireEvent.change(screen.getByLabelText(/Discount/), { target: { value: '1.5' } })
    expect(hasUnsavedChanges()).toBe(true)

    // A successful save replaces the form with the record list; that unmount is what clears the flag. A failed save keeps the
    // form mounted, and with it the risk a reload would throw the typed values away.
    unmount()
    expect(hasUnsavedChanges()).toBe(false)
  })

  it('counts a reference chosen with the mouse as unsaved work', async () => {
    // Choosing in the selection window writes the hidden input through state alone, which fires no `change` the form could see.
    stubApi(
      [{ name: 'supplier-pick', label: { en: 'Supplier' }, fields: [{ name: 'name', type: 'string', label: { en: 'Name' } }] }],
      [{ id: 's1', version: 1, data: { name: 'Acme' } }],
    )
    render(
      <MetadataForm
        definition={definition([{ name: 'owner', type: 'reference', reference: 'supplier-pick', label: { en: 'Owner' } }])}
        onSubmit={() => undefined}
      />,
    )
    expect(hasUnsavedChanges()).toBe(false)

    fireEvent.click(screen.getByRole('button', { name: 'Owner: choose from the list' }))
    fireEvent.doubleClick(await screen.findByRole('cell', { name: 'Acme' }))

    expect(hasUnsavedChanges()).toBe(true)
  })

  it('puts each message beside its field and the rest in one alert', () => {
    render(
      <MetadataForm
        definition={definition([
          { name: 'name', type: 'string', label: { en: 'Name' } },
          creditLimit,
        ])}
        fieldErrors={{
          '/name': ['required'],
          '/creditLimit/amount': ['pattern 1.001 does not match'],
          '/x_unknown': ['this pointer names no field'],
        }}
        onSubmit={() => undefined}
      />,
    )

    expect(screen.getByText('required')).toBeTruthy()
    expect(screen.getByText('pattern 1.001 does not match')).toBeTruthy()
    // Two alerts: the box of the refused fields, and apart from it what names no field.
    const [box, rest] = [document.querySelector('.form-errors')!, screen.getAllByRole('alert').find((one) => one.className === 'error')!]
    expect([...box.querySelectorAll('button')].map((line) => line.textContent)).toEqual([
      'Name: required',
      'Credit limit: pattern 1.001 does not match',
    ])
    expect(rest.textContent).toBe('this pointer names no field')
    // The field points at the text under it, which says more than the box's line.
    const name = screen.getByLabelText(/^Name/)
    expect(name.getAttribute('aria-invalid')).toBe('true')
    expect(document.getElementById(name.getAttribute('aria-describedby')!)?.textContent).toBe('required')
  })

  it('starts a required choice blank instead of picking its first option', () => {
    const country: FieldDefinition = {
      name: 'country',
      type: 'enum',
      required: true,
      label: { en: 'Country' },
      options: [
        { value: 'PL', label: { en: 'Poland' } },
        { value: 'AZ', label: { en: 'Azerbaijan' } },
      ],
    }
    const onSubmit = vi.fn()
    render(<MetadataForm definition={definition([country])} initial={{ isActive: true }} onSubmit={onSubmit} />)

    const select = screen.getByLabelText(/Country/) as HTMLSelectElement
    expect(select.value).toBe('')

    // A stored value still shows.
    cleanup()
    render(<MetadataForm definition={definition([country])} initial={{ country: 'AZ' }} onSubmit={onSubmit} />)
    expect((screen.getByLabelText(/Country/) as HTMLSelectElement).value).toBe('AZ')
  })

  it('shows no English label in az, errors and reference picker included', async () => {
    const supplier: EntityDefinition = {
      name: 'supplier',
      label: { en: 'Supplier', az: 'Təchizatçı' },
      fields: [{ name: 'name', type: 'string', filterable: true, label: { en: 'Name', az: 'Ad' } }],
    }
    stubApi([supplier], [{ id: 's1', version: 1, data: { name: 'Alfa MMC' } } as unknown as RecordView])
    const form: EntityDefinition = {
      name: 'widget',
      label: { en: 'Widget', az: 'Vidcet' },
      fields: [
        { name: 'price', type: 'money', label: { en: 'Price', az: 'Qiymət' } },
        { name: 'supplier', type: 'reference', reference: 'supplier', required: true, label: { en: 'Supplier', az: 'Təchizatçı' } },
      ],
      form: { layout: [{ title: { en: 'General', az: 'Əsas' }, fields: ['price', 'supplier'] }] },
    }
    const { container } = render(<MetadataForm definition={form} locale="az" onSubmit={() => {}} />, 'az')

    // Everything a reader or a screen reader can meet: text, names, hints and tooltips.
    const strings = () =>
      [
        ...[...container.querySelectorAll('legend, label, button, .field-error')].map((node) => node.textContent),
        ...['aria-label', 'placeholder', 'title'].flatMap((name) =>
          [...container.querySelectorAll(`[${name}]`)].map((node) => node.getAttribute(name)),
        ),
      ].join('\n')

    fireEvent.change(screen.getByLabelText(/^Qiymət/, { selector: '#price' }), { target: { value: '1.2.3' } })
    submit(container)
    // A money field has a line for each of its two boxes: a bad amount, and no currency.
    expect([...screen.getByRole('alert').querySelectorAll('button')].map((line) => line.textContent)).toEqual([
      `Qiymət: ${az['record.decimal']}`,
      `Qiymət (${az['record.currency']}): ${az['validation.required']}`,
      `Təchizatçı: ${az['validation.required']}`,
    ])

    fireEvent.change(screen.getByRole('combobox', { name: 'Təchizatçı' }), { target: { value: 'Alfa' } })
    fireEvent.click(await screen.findByRole('option', { name: 'Alfa MMC' }))

    expect(container.querySelector('legend')?.textContent).toBe('Əsas')
    expect(screen.getByRole('button', { name: 'Yadda saxla' })).toBeTruthy()
    expect(screen.getByRole('button', { name: 'Təmizlə' })).toBeTruthy()
    expect(screen.getByLabelText('Valyuta')).toBeTruthy()
    expect(screen.getByRole('combobox', { name: 'Təchizatçı' }).getAttribute('placeholder')).toBe('Təchizatçı')
    expect(strings()).not.toMatch(/Save|Clear|Currency|required|digits|General|[Ss]upplier/)
  })
})

/** GH #957: a new product without a kind said "Goods: is required", the first button's label and no word about a choice. */
describe('MetadataForm, a choice of two left unmade', () => {
  afterEach(cleanup)

  const kind: FieldDefinition = {
    name: 'kind',
    type: 'enum',
    required: true,
    label: { en: 'Kind', az: 'Növ', uk: 'Тип', pl: 'Rodzaj' },
    options: [
      { value: 'goods', label: { en: 'Goods', az: 'Mal', uk: 'Товар', pl: 'Towar' } },
      { value: 'service', label: { en: 'Service', az: 'Xidmət', uk: 'Послуга', pl: 'Usługa' } },
    ],
  }

  const catalogs = { en, az, uk, pl }

  it.each([
    ['en', 'Kind: choose Goods or Service'],
    ['az', 'Növ: Mal və ya Xidmət seçin'],
    ['uk', 'Тип: виберіть: Товар або Послуга'],
    ['pl', 'Rodzaj: wybierz: Towar lub Usługa'],
  ] as const)('names the field and both choices in %s, as buttons and as a drop-down', (locale, expected) => {
    for (const radios of [['kind'], []]) {
      const { container } = renderPlain(
        <IntlProvider locale={locale} messages={catalogs[locale]}>
          <MetadataForm definition={definition([kind])} radios={radios} locale={locale} onSubmit={() => {}} />
        </IntlProvider>,
      )
      submit(container)
      expect(screen.getByRole('alert').querySelector('button')?.textContent).toBe(expected)
      cleanup()
    }
  })

  it.each(['Goods', 'Service'])('drops the message once %s is chosen', (choice) => {
    const submitted: Record<string, unknown>[] = []
    const { container } = render(
      <MetadataForm definition={definition([kind])} radios={['kind']} onSubmit={(data) => submitted.push(data)} />,
    )
    submit(container)
    expect(screen.queryByRole('alert')).not.toBeNull()

    fireEvent.click(screen.getByRole('radio', { name: choice }))

    expect(screen.queryByRole('alert')).toBeNull()
    expect(screen.getAllByRole('radio').map((radio) => radio.getAttribute('aria-invalid'))).toEqual([null, null])
    submit(container)
    expect(submitted).toEqual([{ kind: choice.toLowerCase() }])
  })
})

describe('a code the company\'s rule gives', () => {
  const code: FieldDefinition = { name: 'code', type: 'string', required: false, autoCode: true, label: { en: 'Code' } }

  afterEach(() => {
    cleanup()
    resetUnsavedChanges()
  })

  it('can be left out of a new record', () => {
    const submitted: Record<string, unknown>[] = []
    const { container } = render(<MetadataForm definition={definition([code])} onSubmit={(data) => submitted.push(data)} />)

    expect(screen.getByLabelText('Code').hasAttribute('required')).toBe(false)
    expect(screen.getByLabelText('Code').getAttribute('placeholder')).toBe('the program gives the number')
    submit(container)

    expect(submitted).toEqual([{}])
  })

  it('cannot be cleared on a record that has one', () => {
    const submitted: Record<string, unknown>[] = []
    const { container } = render(
      <MetadataForm definition={definition([code])} initial={{ code: 'P-00001' }} onSubmit={(data) => submitted.push(data)} />,
    )

    expect(screen.getByLabelText('Code *').hasAttribute('placeholder')).toBe(false)
    fireEvent.change(screen.getByLabelText('Code *'), { target: { value: '' } })
    submit(container)

    expect(submitted).toEqual([])
    expect(screen.getByRole('alert').textContent).toContain('Code')
  })
})
