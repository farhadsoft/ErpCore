import { cleanup, fireEvent, screen, waitFor } from '@testing-library/react'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { OffToolbar } from '../components/OffToolbar'
import { SoonButton } from '../components/Soon'
import az from '../locales/az.json'
import { resetUnsavedChanges } from '../unsaved'
import { InvoiceForm } from './InvoiceForm'
import { json, posted, stored, stubApi, wrap } from './testing'

// An admin is signed in: what each right offers is rights.test.tsx.
vi.mock('../auth/AuthProvider', () => ({ useAuth: () => ({ user: { userId: 'u-1', tenantId: 't-a', permissions: ['*'] } }) }))
vi.mock('./ReferenceSelect', async () => await import('./testingSelect'))
vi.mock('../metadata/useRecordNames', () => ({ useRecordNames: () => ({ 'p-1': 'Süd 1 L' }) }))

beforeEach(() => resetUnsavedChanges())
afterEach(() => {
  cleanup()
  vi.unstubAllGlobals()
})

const button = (name: string | RegExp) => screen.getByRole('button', { name })
/** The line under the toolbar: what is printed there, sentence by sentence. */
const lines = () => Array.from(document.querySelectorAll('.off-reasons > span'), (line) => line.textContent)
const bubble = () => document.querySelector('.off-bubble')?.textContent ?? null
const sentence = (reason: string, ...names: string[]) => `${reason.replace(/\.$/, '')}: ${names.join(', ')}.`

describe('why a button is off (GH #820)', () => {
  it('says it in words under the toolbar of a new invoice, one sentence for each thing to do', () => {
    stubApi()
    wrap(<InvoiceForm id={null} onClose={() => undefined} />)

    expect(lines()).toEqual([
      sentence(az['journal.reason.postFirst'], 'Çap: Qaimə', 'Əsasında yarat', 'Hərəkətlər'),
      sentence(az['structure.saveFirst'], 'Önizləmə (PDF)', 'Silinməyə işarələ', 'Sənəd strukturu'),
    ])
  })

  it('answers a tap beside the button, and Esc or a press outside takes the answer away', () => {
    stubApi()
    const onClose = vi.fn()
    wrap(<InvoiceForm id={null} onClose={onClose} />)
    expect(bubble()).toBeNull()

    fireEvent.click(button('Sənəd strukturu'))
    expect(bubble()).toBe(az['structure.saveFirst'])
    fireEvent.keyDown(button('Sənəd strukturu'), { key: 'Escape' })
    expect(bubble()).toBeNull()
    // The first Esc closed the bubble only.
    expect(onClose).not.toHaveBeenCalled()

    // One bubble at a time: a key clicks the button, with no press elsewhere and no blur.
    fireEvent.click(button('Sənəd strukturu'))
    fireEvent.click(button('Çap: Qaimə'))
    expect(Array.from(document.querySelectorAll('.off-bubble'), (node) => node.textContent)).toEqual([az['journal.reason.postFirst']])
    fireEvent.pointerDown(document.body)
    expect(bubble()).toBeNull()

    fireEvent.click(button('Sənəd strukturu'))
    fireEvent.pointerDown(document.body)
    expect(bubble()).toBeNull()

    fireEvent.click(button('Sənəd strukturu'))
    fireEvent.blur(button('Sənəd strukturu'))
    expect(bubble()).toBeNull()
  })

  it('answers Ctrl+S and Ctrl+Enter on a posted invoice with the same words', async () => {
    const api = stubApi({
      'GET /api/sales/invoices/i-1': () => json(200, posted()),
      'GET /api/ledger/entries': () => json(403, { title: 'Forbidden' }),
    })
    wrap(<InvoiceForm id="i-1" onClose={() => undefined} />)
    await screen.findByRole('toolbar')
    await waitFor(() => expect(lines()).toEqual([sentence(az['journal.reason.onlyDraft'], 'Təsdiqlə və bağla', 'Yadda saxla', 'Təsdiqlə', 'Silinməyə işarələ')]))

    fireEvent.keyDown(window, { key: 's', code: 'KeyS', ctrlKey: true })
    expect(bubble()).toBe(az['journal.reason.onlyDraft'])
    fireEvent.pointerDown(document.body)
    fireEvent.keyDown(window, { key: 'Enter', ctrlKey: true })
    expect(bubble()).toBe(az['journal.reason.onlyDraft'])
    expect(api.sent('POST', '/api/sales/invoices/i-1/post')).toHaveLength(0)
  })

  it('takes a name off the line when its button comes on', async () => {
    stubApi({ 'GET /api/sales/invoices/i-1': () => json(200, stored()) })
    wrap(<InvoiceForm id="i-1" onClose={() => undefined} />)

    await waitFor(() => expect(lines()).toEqual([sentence(az['journal.reason.postFirst'], 'Çap: Qaimə', 'Əsasında yarat', 'Hərəkətlər')]))
  })

  it('says nothing while the app is busy, and keeps the line’s place', () => {
    const bar = (busy: boolean) => (
      <OffToolbar busy={busy}>
        <SoonButton reason={az['structure.saveFirst']}>{az['journal.action.print']}</SoonButton>
      </OffToolbar>
    )
    const view = wrap(bar(false))
    expect(lines()).toEqual([sentence(az['structure.saveFirst'], az['journal.action.print'])])
    view.rerender(bar(true))
    expect(lines()).toEqual([])
    expect(document.querySelector('.off-reasons')).toBeTruthy()
  })
})
