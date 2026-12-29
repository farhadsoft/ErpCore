import { cleanup, fireEvent, render, screen, waitFor } from '@testing-library/react'
import { IntlProvider } from 'react-intl'
import { afterEach, describe, expect, it, vi } from 'vitest'
import az from '../locales/az.json'
import en from '../locales/en.json'
import uk from '../locales/uk.json'
import type { EntityDefinition } from '../metadata/types'
import { StudioPage } from '../pages/StudioPage'
import { hasUnsavedChanges, resetUnsavedChanges } from '../unsaved'

/** The Studio's "Ask AI" panel, driven through the real page; only the API is mocked. */

const definition: EntityDefinition = {
  name: 'customer',
  label: { en: 'Customer' },
  fields: [{ name: 'name', type: 'string', required: true, label: { en: 'Name' } }],
}

const patch = [{ op: 'add', path: '/customFields/-', value: { name: 'x_loyalty', type: 'string' } }]

const proposed: EntityDefinition = {
  ...definition,
  fields: [...definition.fields, { name: 'x_loyalty', type: 'string', label: { en: 'Loyalty card' } }],
}

const proposal = {
  baseVersion: 1,
  patch,
  rationale: 'Adds a text field for the card number.',
  warnings: [{ code: 'ai.personal_marked', field: 'x_loyalty', message: 'server text' }],
}

const limits = {
  maxInstructionLength: 2000,
  proposalsPerUserPerHour: 20,
  proposalsPerCompanyPerDay: 100,
  maxOperations: 20,
  maxRequestBytes: 16384,
}

function json(status: number, body: unknown, headers: Record<string, string> = {}) {
  return new Response(JSON.stringify(body), { status, headers: { 'Content-Type': 'application/json', ...headers } })
}

interface Api {
  status?: () => Response | Promise<Response>
  propose?: () => Response | Promise<Response>
  preview?: () => Response | Promise<Response>
  /** Answers a read of the overlay; `undefined` leaves the usual answer. */
  overlay?: () => Response | undefined
}

/** The overlay version the server holds; `current` moves when a test says someone else changed the entity. */
function stubApi({ status, propose, preview, overlay }: Api = {}) {
  const server = { current: 1 }
  const fetch = vi.fn(async (input: RequestInfo | URL, init?: RequestInit) => {
    const url = String(input)
    const method = init?.method ?? 'GET'
    if (url === '/api/ai/status') return status ? status() : json(200, { configured: true, limits })
    if (url === '/api/ai/configuration/proposals') return propose ? propose() : json(200, proposal)
    if (url.includes('/overlay/preview')) return preview ? preview() : json(200, { effective: proposed, diff: patch })
    if (url.includes('/overlay') && method === 'POST') return json(201, { version: server.current + 1 })
    if (url.includes('/versions')) return json(200, { activeVersion: server.current, versions: [] })
    if (url.includes('/overlay')) return overlay?.() ?? json(200, { version: server.current, overlay: {} })
    return json(200, definition)
  })
  vi.stubGlobal('fetch', fetch)

  const posts = (path: string) =>
    fetch.mock.calls
      .filter(([input, init]) => String(input).endsWith(path) && init?.method === 'POST')
      .map(([, init]) => JSON.parse(String(init?.body)) as Record<string, unknown>)

  return {
    server,
    proposals: () => posts('/api/ai/configuration/proposals'),
    previews: () => posts('/overlay/preview'),
    applies: () => posts('/customer/overlay'),
  }
}

async function open(locale = 'en', messages: Record<string, string> = en) {
  render(
    <IntlProvider locale={locale} messages={messages} defaultLocale="en">
      <StudioPage entity="customer" />
    </IntlProvider>,
  )
  await screen.findByText(messages['studio.title'].replace('{entity}', 'Customer'))
}

const instruction = () => screen.getByLabelText<HTMLTextAreaElement>(en['studio.ai.instruction'])
const askButton = () => screen.getByRole<HTMLButtonElement>('button', { name: en['studio.ai.ask'] })

async function ask(text = 'Add a loyalty card number') {
  await waitFor(() => expect(instruction().disabled).toBe(false))
  fireEvent.change(instruction(), { target: { value: text } })
  fireEvent.click(askButton())
}

describe('Ask AI panel', () => {
  afterEach(() => {
    cleanup()
    vi.unstubAllGlobals()
    resetUnsavedChanges()
  })

  it('is disabled with a hint when the assistant is not configured', async () => {
    const api = stubApi({ status: () => json(200, { configured: false, limits }) })
    await open()

    await screen.findByText(en['studio.ai.notConfigured'])
    expect(instruction().disabled).toBe(true)
    expect(askButton().disabled).toBe(true)
    expect(api.proposals()).toHaveLength(0)
  })

  it('is disabled, and manual editing works, when the status cannot be read', async () => {
    const api = stubApi({ status: () => Promise.reject(new TypeError('offline')) })
    await open()

    await screen.findByText(en['studio.ai.statusUnknown'])
    expect(instruction().disabled).toBe(true)

    fireEvent.click(screen.getByLabelText('Hide name'))
    await screen.findByRole('button', { name: 'Apply change' })
    expect(api.previews()).toHaveLength(1)
  })

  it('tells the admin not to paste customer data', async () => {
    stubApi()
    await open()

    expect(screen.getByText(en['studio.ai.privacy'])).toBeDefined()
  })

  it('shows a busy state while the assistant works, and leaves manual editing alone', async () => {
    let answer: (response: Response) => void = () => {}
    stubApi({ propose: () => new Promise<Response>((resolve) => (answer = resolve)) })
    await open()
    await ask()

    await screen.findByText(en['studio.ai.busy'])
    expect(askButton().disabled).toBe(true)
    expect(screen.getByLabelText<HTMLInputElement>('Hide name').disabled).toBe(false)

    answer(json(200, proposal))
    await screen.findByText(proposal.rationale)
    expect(screen.queryByText(en['studio.ai.busy'])).toBeNull()
  })

  it('previews the proposal and says it is not applied', async () => {
    const api = stubApi()
    await open()
    expect(screen.queryByRole('button', { name: 'Apply change' })).toBeNull()
    expect(hasUnsavedChanges()).toBe(false)

    await ask('  Add a loyalty card number  ')

    await screen.findByText(proposal.rationale)
    expect(screen.getByText(en['studio.ai.notApplied'])).toBeDefined()
    expect(screen.getByText(/x_loyalty.*looks like personal data/)).toBeDefined()
    expect(screen.getByText(/x_loyalty — Loyalty card/)).toBeDefined()
    expect(screen.getByRole('button', { name: 'Apply change' })).toBeDefined()
    await waitFor(() => expect(hasUnsavedChanges()).toBe(true))
    expect(api.proposals()).toEqual([
      { entity: 'customer', instruction: 'Add a loyalty card number', baseVersion: 1, language: 'en' },
    ])
    expect(api.previews()).toEqual([{ baseVersion: 1, patch }])
  })

  it('applies only when the admin presses Apply', async () => {
    const api = stubApi()
    await open()
    await ask()
    const apply = await screen.findByRole('button', { name: 'Apply change' })
    expect(api.applies()).toHaveLength(0)

    fireEvent.click(apply)

    await waitFor(() => expect(api.applies()).toEqual([{ baseVersion: 1, patch }]))
    await waitFor(() => expect(screen.queryByText(proposal.rationale)).toBeNull())
  })

  it('drops the AI notice when the admin discards or previews a change of their own', async () => {
    stubApi()
    await open()
    await ask()
    await screen.findByText(proposal.rationale)

    fireEvent.click(screen.getByLabelText('Hide name'))

    await waitFor(() => expect(screen.queryByText(proposal.rationale)).toBeNull())
    expect(screen.queryByText(en['studio.ai.notApplied'])).toBeNull()
  })

  it('does not replace a change the admin made while waiting', async () => {
    let answer: (response: Response) => void = () => {}
    const api = stubApi({ propose: () => new Promise<Response>((resolve) => (answer = resolve)) })
    await open()
    await ask()
    await screen.findByText(en['studio.ai.busy'])

    fireEvent.click(screen.getByLabelText('Hide name'))
    await screen.findByRole('button', { name: 'Apply change' })
    answer(json(200, proposal))

    await screen.findByText(en['studio.ai.superseded'])
    expect(api.previews()).toHaveLength(1)
    expect(screen.queryByText(proposal.rationale)).toBeNull()
  })

  /** Holds the proposal's preview, lets the admin preview a change of their own, then answers the held one. */
  async function overtakeTheProposalPreview(late: () => Response) {
    let release: () => void = () => {}
    let previews = 0
    const api = stubApi({
      preview: () => {
        previews += 1
        if (previews > 1) return json(200, { effective: definition, diff: [] })
        return new Promise<Response>((resolve) => (release = () => resolve(late())))
      },
    })
    await open()
    await ask()
    await waitFor(() => expect(api.previews()).toHaveLength(1))

    fireEvent.click(screen.getByLabelText('Hide name'))
    await screen.findByRole('button', { name: 'Apply change' })
    release()

    await screen.findByText(en['studio.ai.superseded'])
    return api
  }

  it('keeps a change the admin previewed while the proposal’s own preview was loading', async () => {
    const api = await overtakeTheProposalPreview(() => json(200, { effective: proposed, diff: patch }))

    expect(screen.queryByText(proposal.rationale)).toBeNull()
    expect(screen.queryByText(/x_loyalty — Loyalty card/)).toBeNull()
    fireEvent.click(screen.getByRole('button', { name: 'Apply change' }))
    await waitFor(() => expect(api.applies()).toEqual([{ baseVersion: 1, patch: api.previews()[1].patch }]))
  })

  it('ignores a late refusal of the proposal’s preview after a newer change', async () => {
    await overtakeTheProposalPreview(() => json(409, { title: 'why', code: 'metadata.overlay_stale' }))

    expect(screen.queryByText('Someone changed this entity; reload')).toBeNull()
    expect(screen.queryByRole('button', { name: en['studio.ai.askAgain'] })).toBeNull()
    expect(screen.getByRole('button', { name: 'Apply change' })).toBeDefined()
  })

  it('says the reload failed, not the network, when “Reload and ask again” cannot read the entity', async () => {
    let broken = false
    const api = stubApi({
      propose: () => {
        broken = true
        return json(409, { title: 'why', code: 'metadata.overlay_stale' })
      },
      overlay: () => (broken ? json(500, { title: 'The store is down.', code: 'store.down' }) : undefined),
    })
    await open()
    await ask()
    fireEvent.click(await screen.findByRole('button', { name: en['studio.ai.askAgain'] }))

    const expected = en['studio.ai.error.reload'].replace('{reason}', 'The store is down. (store.down)')
    await screen.findByText(expected)
    expect(screen.queryByText(en['studio.ai.error.network'])).toBeNull()
    expect(api.proposals()).toHaveLength(1)
    expect(screen.getByRole('button', { name: en['studio.ai.askAgain'] })).toBeDefined()
  })

  it('shows the stale message on a 409, then reloads and asks again with the new version', async () => {
    let calls = 0
    const api = stubApi({
      propose: () => {
        calls += 1
        if (calls > 1) return json(200, { ...proposal, baseVersion: 2 })
        api.server.current = 2
        return json(409, { title: 'The definition changed.', code: 'metadata.overlay_stale' })
      },
    })
    await open()
    await ask()

    await screen.findByText('Someone changed this entity; reload')
    fireEvent.click(screen.getByRole('button', { name: en['studio.ai.askAgain'] }))

    await screen.findByText(proposal.rationale)
    expect(api.proposals().map((body) => body.baseVersion)).toEqual([1, 2])
    expect(api.previews()).toEqual([{ baseVersion: 2, patch }])
    expect(screen.queryByText('Someone changed this entity; reload')).toBeNull()
  })

  it('offers to ask again when the preview of a proposal is the one that lost the race', async () => {
    stubApi({ preview: () => json(409, { title: 'why', code: 'metadata.overlay_stale' }) })
    await open()
    await ask()

    await screen.findByText('Someone changed this entity; reload')
    expect(screen.getByRole('button', { name: en['studio.ai.askAgain'] })).toBeDefined()
    expect(screen.queryByText(proposal.rationale)).toBeNull()
  })

  it('shows the Studio’s refusal when the preview of a proposal fails, without the AI notice', async () => {
    const refusedField = { name: 'x_loyalty', type: 'string', earlierType: 'date' }
    stubApi({ preview: () => json(400, { title: 'That field name is taken.', code: 'metadata.field_name_reused', refusedField }) })
    await open()
    await ask()

    await screen.findByText(/^The name x_loyalty belonged to a “Date” field before/)
    expect(screen.queryByText(proposal.rationale)).toBeNull()
  })

  it.each([
    ['ai.instruction_invalid', 422, 'studio.ai.error.instructionInvalid'],
    ['ai.proposal_rejected', 422, 'studio.ai.error.rejected'],
    ['ai.provider_unavailable', 502, 'studio.ai.error.provider'],
    ['ai.rate_limited', 429, 'studio.ai.error.rateLimited'],
    ['ai.request_too_large', 413, 'studio.ai.error.tooLarge'],
    ['ai.request_invalid', 400, 'studio.ai.error.requestInvalid'],
    ['ai.forbidden', 403, 'studio.ai.error.forbidden'],
    ['metadata.entity_not_found', 404, 'studio.ai.error.notFound'],
    ['ai.something_new', 400, 'studio.ai.error.other'],
  ] as const)('maps %s to a message and keeps the instruction', async (code, status, key) => {
    stubApi({ propose: () => json(status, { title: 'why', code }) })
    await open()
    await ask()

    const expected = en[key].replace('{max, number}', '2,000').replace('{reason}', 'why')
    expect((await screen.findByRole('alert')).textContent).toBe(expected)
    expect(instruction().value).toBe('Add a loyalty card number')
    expect(askButton().disabled).toBe(false)
  })

  it('says how long to wait when the limit answer carries Retry-After', async () => {
    stubApi({ propose: () => json(429, { title: 'why', code: 'ai.rate_limited' }, { 'Retry-After': '61' }) })
    await open()
    await ask()

    expect((await screen.findByRole('alert')).textContent).toContain('2 min')
  })

  it('switches the panel off when the server says it is not configured', async () => {
    stubApi({ propose: () => json(409, { title: 'why', code: 'ai.not_configured' }) })
    await open()
    await ask()

    await screen.findByText(en['studio.ai.notConfigured'])
    expect(instruction().disabled).toBe(true)
  })

  it('reports a request that never reached the server', async () => {
    stubApi({ propose: () => Promise.reject(new TypeError('offline')) })
    await open()
    await ask()

    expect((await screen.findByRole('alert')).textContent).toBe(en['studio.ai.error.network'])
  })

  it('counts a typed, unanswered instruction as unsaved work', async () => {
    stubApi()
    await open()
    await waitFor(() => expect(instruction().disabled).toBe(false))

    fireEvent.change(instruction(), { target: { value: 'Add a field' } })

    await waitFor(() => expect(hasUnsavedChanges()).toBe(true))
  })

  it.each([
    ['az', az],
    ['uk', uk],
  ])('speaks %s and sends that language', async (locale, messages: Record<string, string>) => {
    const api = stubApi()
    await open(locale, messages)
    const box = screen.getByLabelText<HTMLTextAreaElement>(messages['studio.ai.instruction'])
    await waitFor(() => expect(box.disabled).toBe(false))
    expect(screen.getByText(messages['studio.ai.privacy'])).toBeDefined()

    fireEvent.change(box, { target: { value: 'x' } })
    fireEvent.click(screen.getByRole('button', { name: messages['studio.ai.ask'] }))

    await screen.findByText(messages['studio.ai.notApplied'])
    expect(api.proposals()[0].language).toBe(locale)
  })
})
