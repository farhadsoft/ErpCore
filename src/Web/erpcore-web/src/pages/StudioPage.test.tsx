import { cleanup, fireEvent, render, screen, waitFor } from '@testing-library/react'
import { IntlProvider } from 'react-intl'
import { afterEach, describe, expect, it, vi } from 'vitest'
import en from '../locales/en.json'
import type { EntityDefinition } from '../metadata/types'
import { hasUnsavedChanges, resetUnsavedChanges } from '../unsaved'
import { StudioPage } from './StudioPage'

const STALE = 'Someone changed this entity; reload'

const definition: EntityDefinition = {
  name: 'customer',
  label: { en: 'Customer' },
  fields: [
    { name: 'name', type: 'string', required: true, label: { en: 'Name' } },
    { name: 'country', type: 'enum', label: { en: 'Country' } },
    { name: 'x_a', type: 'string', personal: true, label: { en: 'A' } },
  ],
}

const overlay = {
  version: 1,
  overlay: { customFields: [{ name: 'x_a', type: 'string', label: { en: 'A' }, personal: true }] },
}

const versions = {
  activeVersion: 1,
  versions: [{ version: 1, basedOn: 0, createdAt: '2026-01-01T00:00:00Z', createdBy: null, active: true }],
}

/** Answers the Studio's three reads and its preview; the writes answer with whatever the test hands in. */
function stubApi(applyResponse: { status: number; body: unknown }) {
  const fetch = vi.fn(async (input: RequestInfo | URL, init?: RequestInit) => {
    const url = String(input)
    const method = init?.method ?? 'GET'
    const ok = (status: number, body: unknown) =>
      new Response(JSON.stringify(body), { status, headers: { 'Content-Type': 'application/json' } })

    if (url === '/api/ai/status') return ok(200, { configured: false })
    if (url.includes('/overlay/preview')) return ok(200, { effective: definition, diff: [] })
    if (url.includes('/overlay') && method === 'POST') return ok(applyResponse.status, applyResponse.body)
    if (url.includes('/versions')) return ok(200, versions)
    if (url.includes('/overlay')) return ok(200, overlay)
    return ok(200, definition)
  })
  vi.stubGlobal('fetch', fetch)
  return fetch
}

function hideNameAndApply() {
  fireEvent.click(screen.getByLabelText('Hide name'))
}

async function renderStudio() {
  render(<IntlProvider locale="en" messages={en} defaultLocale="en"><StudioPage entity="customer" /></IntlProvider>)
  await screen.findByText('Studio — Customer')
}

function type(label: string | RegExp, value: string) {
  fireEvent.change(screen.getByLabelText(label), { target: { value } })
}

/** The patches the page sent to the preview endpoint. */
function previews(fetch: ReturnType<typeof stubApi>) {
  return fetch.mock.calls
    .filter(([input]) => String(input).includes('/overlay/preview'))
    .map(([, init]) => (JSON.parse(String(init?.body)) as { patch: { value: unknown }[] }).patch)
}

describe('StudioPage', () => {
  afterEach(() => {
    cleanup()
    vi.unstubAllGlobals()
    resetUnsavedChanges()
  })

  it('reports a lost race with a reload button, and reloading re-reads the entity', async () => {
    const fetch = stubApi({
      status: 409,
      body: {
        title: 'The definition changed since it was loaded; reload and apply the change again.',
        code: 'metadata.overlay_stale',
      },
    })
    render(<IntlProvider locale="en" messages={en} defaultLocale="en"><StudioPage entity="customer" /></IntlProvider>)
    await screen.findByText('Studio — Customer')

    hideNameAndApply()
    const apply = await screen.findByRole('button', { name: 'Apply change' })
    fireEvent.click(apply)

    await screen.findByText(STALE)
    const reload = screen.getByRole('button', { name: 'Reload' })

    const overlayReads = () =>
      fetch.mock.calls.filter(([input, init]) => String(input).endsWith('/overlay') && (init?.method ?? 'GET') === 'GET')
        .length
    expect(overlayReads()).toBe(1)

    fireEvent.click(reload)
    await waitFor(() => expect(overlayReads()).toBe(2))
  })

  it('shows the permanence refusal in the alert instead of a generic failure', async () => {
    stubApi({
      status: 400,
      body: {
        title:
          "'x_a' was declared as 'string' earlier and records may hold values under that name; number is not a widening of it.",
        code: 'metadata.field_name_reused',
      },
    })
    render(<IntlProvider locale="en" messages={en} defaultLocale="en"><StudioPage entity="customer" /></IntlProvider>)
    await screen.findByText('Studio — Customer')

    hideNameAndApply()
    fireEvent.click(await screen.findByRole('button', { name: 'Apply change' }))

    const alert = await screen.findByRole('alert')
    expect(alert.textContent).toContain('records may hold values under that name')
    expect(alert.textContent).not.toContain(STALE)
  })

  it('locks the personal flag of a field that already holds personal data', async () => {
    stubApi({ status: 201, body: { version: 2 } })
    render(<IntlProvider locale="en" messages={en} defaultLocale="en"><StudioPage entity="customer" /></IntlProvider>)
    await screen.findByText('Studio — Customer')

    const toggle = screen.getByLabelText<HTMLInputElement>('Personal data of x_a')
    expect(toggle.disabled).toBe(true)
    expect(toggle.checked).toBe(true)
    expect(toggle.title).toContain('GDPR')
  })

  it('counts a half-entered new field as unsaved work before any preview exists', async () => {
    stubApi({ status: 201, body: { version: 2 } })
    render(<IntlProvider locale="en" messages={en} defaultLocale="en"><StudioPage entity="customer" /></IntlProvider>)
    await screen.findByText('Studio — Customer')
    expect(hasUnsavedChanges()).toBe(false)

    fireEvent.change(screen.getByLabelText(/Field name/), { target: { value: 'discount' } })

    expect(hasUnsavedChanges()).toBe(true)
  })

  it('previews a new enum field with its options', async () => {
    const fetch = stubApi({ status: 201, body: { version: 2 } })
    await renderStudio()

    type(/Field name/, 'segment')
    type('Type', 'enum')
    type('Value of option 1', 'retail')
    type('Label of option 1', 'Retail')
    fireEvent.click(screen.getByRole('button', { name: 'Add option' }))
    type('Value of option 2', 'b2b')
    fireEvent.click(screen.getByRole('button', { name: 'Preview change' }))

    await screen.findByRole('button', { name: 'Apply change' })
    expect(previews(fetch)[0][0].value).toEqual({
      name: 'x_segment',
      type: 'enum',
      label: { en: 'segment' },
      options: [
        { value: 'retail', label: { en: 'Retail' } },
        { value: 'b2b', label: { en: 'b2b' } },
      ],
    })
  })

  it('refuses an enum field with no option or a repeated value before asking the server', async () => {
    const fetch = stubApi({ status: 201, body: { version: 2 } })
    await renderStudio()

    type(/Field name/, 'segment')
    type('Type', 'enum')
    fireEvent.click(screen.getByRole('button', { name: 'Preview change' }))
    screen.getByText('Add at least one option.')

    type('Value of option 1', 'retail')
    fireEvent.click(screen.getByRole('button', { name: 'Add option' }))
    type('Value of option 2', 'retail')
    fireEvent.click(screen.getByRole('button', { name: 'Preview change' }))
    screen.getByText('The value "retail" is listed twice; each option needs its own value.')

    expect(previews(fetch)).toEqual([])
  })

  it('lists the entities for a reference field, names the target display field and previews the target', async () => {
    const supplier = { name: 'supplier', label: { en: 'Supplier' }, fields: [{ name: 'name', type: 'string', label: { en: 'Company name' } }] }
    const fetch = stubApi({ status: 201, body: { version: 2 } })
    const answer = fetch.getMockImplementation()!
    fetch.mockImplementation(async (input: RequestInfo | URL, init?: RequestInit) => {
      const url = String(input)
      if (url === '/api/metadata/entities') {
        return new Response(JSON.stringify([{ name: 'supplier', label: { en: 'Supplier' }, custom: false }]))
      }
      if (url === '/api/metadata/entities/supplier') return new Response(JSON.stringify(supplier))
      return answer(input, init)
    })
    await renderStudio()

    type(/Field name/, 'agent')
    type('Type', 'reference')
    fireEvent.click(screen.getByRole('button', { name: 'Preview change' }))
    screen.getByText('Choose the entity the field points to.')
    expect(previews(fetch)).toEqual([])

    await screen.findByRole('option', { name: 'Supplier' })
    type('Points to', 'supplier')
    await screen.findByText('Records are shown by their “Company name” field.')
    fireEvent.click(screen.getByRole('button', { name: 'Preview change' }))

    await screen.findByRole('button', { name: 'Apply change' })
    expect(previews(fetch)[0][0].value).toEqual({
      name: 'x_agent',
      type: 'reference',
      label: { en: 'agent' },
      reference: 'supplier',
    })
  })

  const fieldInput = (label: RegExp) => screen.getByLabelText<HTMLInputElement>(label)

  async function previewNewField() {
    type(/Field name/, 'discount')
    type(/^Label$/, 'Discount')
    fireEvent.click(screen.getByRole('button', { name: 'Preview change' }))
    return screen.findByRole('button', { name: 'Apply change' })
  }

  it('empties the add form once the new field is applied, so leaving asks nothing', async () => {
    stubApi({ status: 201, body: { version: 2 } })
    await renderStudio()

    fireEvent.click(await previewNewField())

    await waitFor(() => expect(fieldInput(/Field name/).value).toBe(''))
    expect(fieldInput(/^Label$/).value).toBe('')
    await waitFor(() => expect(hasUnsavedChanges()).toBe(false))
  })

  it('keeps a draft changed after the preview when the previewed field is applied (GH #496)', async () => {
    stubApi({ status: 201, body: { version: 2 } })
    await renderStudio()

    const apply = await previewNewField()
    type(/^Label$/, 'Rebate')
    fireEvent.click(apply)

    await waitFor(() => expect(screen.queryByRole('button', { name: 'Apply change' })).toBeNull())
    expect(fieldInput(/Field name/).value).toBe('discount')
    expect(fieldInput(/^Label$/).value).toBe('Rebate')
    expect(hasUnsavedChanges()).toBe(true)
  })

  it('keeps the add form when the new field is refused', async () => {
    stubApi({
      status: 400,
      body: {
        title: 'That name is taken.',
        code: 'metadata.field_name_reused',
        refusedField: { name: 'x_discount', type: 'string', earlierType: 'number' },
      },
    })
    await renderStudio()

    fireEvent.click(await previewNewField())

    await screen.findByText(
      'The name x_discount belonged to a “Number” field before, and records may still hold its values, so it cannot be a “Text” field now. Give the new field another name, or choose the type “Number”.',
    )
    expect(fieldInput(/Field name/).value).toBe('discount')
    expect(fieldInput(/^Label$/).value).toBe('Discount')
    expect(hasUnsavedChanges()).toBe(true)
  })

  it('says a name that is too long, or too many decimal places, in the form and sends nothing', async () => {
    const fetch = stubApi({ status: 201, body: { version: 2 } })
    await renderStudio()

    type(/Field name/, 'a'.repeat(49))
    fireEvent.click(screen.getByRole('button', { name: 'Preview change' }))
    await screen.findByText('The field name is too long: 51 characters with “x_”, and at most 50 fit. Shorten it.')

    type(/Field name/, 'a'.repeat(48))
    fireEvent.change(screen.getByRole('combobox', { name: 'Type' }), { target: { value: 'number' } })
    type('Decimal places', '19')
    fireEvent.click(screen.getByRole('button', { name: 'Preview change' }))
    await screen.findByText('Precision is a whole number of decimal places, from 0 to 18.')
    expect(previews(fetch)).toHaveLength(0)

    type('Decimal places', '18')
    fireEvent.click(screen.getByRole('button', { name: 'Preview change' }))
    await waitFor(() => expect(previews(fetch)).toHaveLength(1))
  })

  it('keeps a half-entered new field when another change is applied', async () => {
    const fetch = stubApi({ status: 201, body: { version: 2 } })
    await renderStudio()
    type(/Field name/, 'discount')

    hideNameAndApply()
    fireEvent.click(await screen.findByRole('button', { name: 'Apply change' }))

    await waitFor(() => expect(screen.queryByRole('button', { name: 'Apply change' })).toBeNull())
    expect(fetch.mock.calls.some(([, init]) => init?.method === 'POST')).toBe(true)
    expect(fieldInput(/Field name/).value).toBe('discount')
    expect(hasUnsavedChanges()).toBe(true)
  })

  it('holds unsaved work from the first preview until the change is applied', async () => {
    stubApi({ status: 201, body: { version: 2 } })
    render(<IntlProvider locale="en" messages={en} defaultLocale="en"><StudioPage entity="customer" /></IntlProvider>)
    await screen.findByText('Studio — Customer')
    expect(hasUnsavedChanges()).toBe(false)

    hideNameAndApply()
    const apply = await screen.findByRole('button', { name: 'Apply change' })
    // The flag is set by an effect, which can run after the button is already on screen.
    await waitFor(() => expect(hasUnsavedChanges()).toBe(true))

    fireEvent.click(apply)
    await waitFor(() => expect(hasUnsavedChanges()).toBe(false))
  })
})

const colours = [
  { value: 'red', label: { en: 'Red', az: 'Qırmızı' } },
  { value: 'blue', label: { en: 'Blue' } },
]

/** A customer with one custom enum field; `stored` is what the next overlay read answers. */
function stubColours(applyResponse: { status: number; body: unknown }) {
  const stored = { version: 1, options: colours }
  const fetch = stubApi(applyResponse)
  const answer = fetch.getMockImplementation()!
  fetch.mockImplementation(async (input: RequestInfo | URL, init?: RequestInit) => {
    const url = String(input)
    const field = { name: 'x_colour', type: 'enum', label: { en: 'Colour' }, options: stored.options }
    if ((init?.method ?? 'GET') === 'GET' && url.endsWith('/overlay')) {
      return new Response(JSON.stringify({ version: stored.version, overlay: { customFields: [field] } }))
    }
    if (url === '/api/metadata/entities/customer') {
      return new Response(JSON.stringify({ ...definition, fields: [definition.fields[0], field] }))
    }
    return answer(input, init)
  })
  return { fetch, stored }
}

async function editColours() {
  await renderStudio()
  fireEvent.click(screen.getByRole('button', { name: 'Edit options of x_colour' }))
}

const click = (name: string) => fireEvent.click(screen.getByRole('button', { name }))

describe('StudioPage: the options of an existing enum field', () => {
  afterEach(() => {
    cleanup()
    vi.unstubAllGlobals()
    resetUnsavedChanges()
  })

  it('keeps stored values read-only and sends the changed set, then closes once applied', async () => {
    const { fetch } = stubColours({ status: 201, body: { version: 2 } })
    await editColours()
    expect(screen.getByLabelText<HTMLInputElement>('Value of option 1').readOnly).toBe(true)

    type('Label of option 1', 'Crimson')
    click('Remove option 2')
    click('Add option')
    expect(screen.getByLabelText<HTMLInputElement>('Value of option 2').readOnly).toBe(false)
    type('Value of option 2', 'green')
    expect(hasUnsavedChanges()).toBe(true)
    click('Preview options')

    const apply = await screen.findByRole('button', { name: 'Apply change' })
    expect(previews(fetch)[0]).toEqual([
      {
        op: 'add',
        path: '/customFields/0/options',
        value: [
          { value: 'red', label: { en: 'Crimson', az: 'Qırmızı' } },
          { value: 'green', label: { en: 'green' } },
        ],
      },
    ])

    fireEvent.click(apply)
    await waitFor(() => expect(screen.queryByLabelText('Value of option 1')).toBeNull())
    await waitFor(() => expect(hasUnsavedChanges()).toBe(false))
  })

  it('keeps the edit open and shows the server refusal for an option records hold', async () => {
    const title = "Records hold the option 'blue' of 'x_colour', so it cannot be removed."
    stubColours({ status: 400, body: { title, code: 'metadata.option_in_use', refusedField: { name: 'x_colour', option: 'blue' } } })
    await editColours()
    click('Remove option 2')
    click('Preview options')
    fireEvent.click(await screen.findByRole('button', { name: 'Apply change' }))

    expect((await screen.findByRole('alert')).textContent).toBe(
      'Records hold the option “blue” of x_colour, so it cannot be removed. Change those records first, or keep the option: press “Cancel” under the options and open them again.',
    )
    expect(screen.queryByLabelText('Value of option 2')).toBeNull()
    expect(screen.getByLabelText<HTMLInputElement>('Value of option 1').value).toBe('red')
  })

  it('says what to do when a rollback would take an option records hold', async () => {
    const { fetch } = stubColours({
      status: 400,
      body: { title: 'English', code: 'metadata.option_in_use', refusedField: { name: 'x_colour', option: 'blue' } },
    })
    const answer = fetch.getMockImplementation()!
    const older = { version: 1, basedOn: 0, createdAt: '2026-01-01T00:00:00Z', createdBy: null, active: false }
    fetch.mockImplementation(async (input, init) =>
      String(input).includes('/versions')
        ? new Response(JSON.stringify({ activeVersion: 2, versions: [{ ...older, version: 2, basedOn: 1, active: true }, older] }))
        : answer(input, init),
    )
    await renderStudio()
    fireEvent.click((await screen.findAllByRole('button', { name: 'Roll back' }))[0])

    expect((await screen.findByRole('alert')).textContent).toBe(
      'Records hold the option “blue” of x_colour, so it cannot be removed. To go back to that version, change those records first.',
    )
  })

  it('does not overwrite options that changed since the editor was opened', async () => {
    const { fetch, stored } = stubColours({ status: 201, body: { version: 2 } })
    await editColours()
    stored.version = 2
    stored.options = [...colours, { value: 'pink', label: { en: 'Pink' } }]
    hideNameAndApply()
    fireEvent.click(await screen.findByRole('button', { name: 'Apply change' }))
    await screen.findByText('version 2')

    click('Preview options')

    screen.getByText('These options changed since you opened them. Cancel and open them again.')
    expect(previews(fetch)).toHaveLength(1)
    click('Cancel')
    click('Edit options of x_colour')
    expect(screen.getByLabelText<HTMLInputElement>('Value of option 3').value).toBe('pink')
  })
})
