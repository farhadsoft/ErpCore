import { renderHook } from '@testing-library/react'
import type { ReactNode } from 'react'
import { IntlProvider } from 'react-intl'
import { describe, expect, it } from 'vitest'
import { ForbiddenError } from '../auth/apiFetch'
import az from '../locales/az.json'
import { ProblemError, readProblem } from './api'
import { useRecordRefusal } from './useRecordRefusal'

const inAz = ({ children }: { children: ReactNode }) => (
  <IntlProvider locale="az" messages={az}>
    {children}
  </IntlProvider>
)

describe('useRecordRefusal', () => {
  it('words a coded 403 in the app language (GH #356)', () => {
    const { result } = renderHook(() => useRecordRefusal(), { wrapper: inAz })

    expect(result.current.text(new ForbiddenError("You do not have the permission 'metadata.records.write'.", 'metadata.forbidden'))).toBe(
      az['record.refusal.metadata.forbidden'],
    )
    expect(result.current.text(new ForbiddenError('Company access denied', 'tenancy.membership_inactive'))).toBe(
      az['record.refusal.tenancy.membership_inactive'],
    )
  })

  it('keeps the host’s words for a 403 without a code', () => {
    const { result } = renderHook(() => useRecordRefusal(), { wrapper: inAz })

    expect(result.current.text(new ForbiddenError('Access denied'))).toBe('Access denied')
  })

  it.each([
    ['numbering.code_series_disabled', 422],
    ['numbering.series_busy', 409],
    ['catalog.code_series_exhausted', 409],
  ] as const)('words the automatic code refusal %s above the form and under the code box (GH #771)', (code, status) => {
    const { result } = renderHook(() => useRecordRefusal(), { wrapper: inAz })
    const said = 'The server’s English words.'
    const problem = new ProblemError(status, said, code, { '/code': [said] })
    const words = (az as Record<string, string>)[`record.refusal.${code}`]

    expect(words).toBeTruthy()
    expect(result.current.text(problem)).toBe(words)
    expect(result.current.fields(problem)).toEqual({ '/code': [words] })
  })

  it.each([
    [
      'catalog.code_taken',
      { holder: { id: 'p-2', code: 'A-1', name: 'Armud', markedForDeletion: true } },
      'A-1 kodu artıq “Armud” məhsulundadır (silinməyə işarələnib). Başqa kod yazın.',
    ],
    [
      'parties.tax_id_taken',
      { party: 'Alma MMC', partyActive: false, taxId: '1234567891' },
      '1234567891 VÖEN-i artıq “Alma MMC” tərəfdaşındadır (aktiv deyil). Nömrəni yoxlayın; eyni şirkətdirsə, onun kartını açın və çatışmayan rolu orada əlavə edin.',
    ],
  ])('names who has what %s refuses, over the form and beside the field (decision 174)', async (code, facts, words) => {
    const { result } = renderHook(() => useRecordRefusal(), { wrapper: inAz })
    const pointer = code === 'catalog.code_taken' ? '/code' : '/taxId'
    const body = JSON.stringify({ title: 'Server.', code, errors: { [pointer]: ['Server.'] }, ...facts })
    const problem = await readProblem(new Response(body, { status: 409, headers: { 'Content-Type': 'application/problem+json' } }))

    expect(result.current.text(problem)).toBe(words)
    expect(result.current.fields(problem)).toEqual({ [pointer]: [words] })
  })

  it('words a refused article with the products that have it (decision 188)', () => {
    const { result } = renderHook(() => useRecordRefusal(), { wrapper: inAz })
    const said = 'The server’s English words.'
    const facts = { article: 'AB-1', total: 4, products: [{ id: 'p-2', code: 'A-2', name: 'Armud', markedForDeletion: true }] }
    const problem = new ProblemError(409, said, 'catalog.article_taken', { '/article': [said] })
    Object.defineProperty(problem, 'sameArticle', { value: facts })
    const words = az['record.refusal.catalog.article_taken']
      .replace('{article}', 'AB-1')
      .replace('{products}', 'A-2, Armud (silinməyə işarələnib); və daha 3')

    expect(result.current.text(problem)).toBe(words)
    expect(result.current.fields(problem)).toEqual({ '/article': [words] })
  })

  it.each([
    ['catalog.article_taken', '/article', { article: 'AB-1', total: 1 }, az['product.article.takenUnnamed']],
    ['parties.tax_id_taken', '/taxId', {}, az['record.refusal.parties.tax_id_taken']],
    ['catalog.code_taken', '/code', {}, az['record.refusal.catalog.code_taken']],
  ])('words %s without a name when the server names nobody', async (code, pointer, facts, words) => {
    const { result } = renderHook(() => useRecordRefusal(), { wrapper: inAz })
    const body = JSON.stringify({ title: 'Server.', code, errors: { [pointer]: ['Server.'] }, ...facts })
    const problem = await readProblem(new Response(body, { status: 409, headers: { 'Content-Type': 'application/problem+json' } }))

    expect(result.current.text(problem)).toBe(words)
    expect(result.current.fields(problem)).toEqual({ [pointer]: [words] })
  })

  it('names every document that keeps a product’s unit, and what to do (decision 174)', async () => {
    const { result } = renderHook(() => useRecordRefusal(), { wrapper: inAz })
    const uses = [
      { kind: 'count_draft', documents: [{ date: '2026-12-30', warehouse: 'Mərkəz' }], more: false },
      { kind: 'order', documents: [{ number: 'SO/2026/0001' }, { number: 'SO/2026/0002' }], more: true },
    ]
    const body = JSON.stringify({ title: 'Server.', code: 'catalog.unit_in_use', errors: { '/unit': ['Server.'] }, uses })
    const problem = await readProblem(new Response(body, { status: 400, headers: { 'Content-Type': 'application/problem+json' } }))
    const list = `${az['unitUse.count_draft']}: 30.12.2026 (Mərkəz); ${az['unitUse.order']}: SO/2026/0001, SO/2026/0002 ${az['unitUse.more']}`
    const words = `${az['unitUse.lead'].replace('{list}', list)} ${az['unitUse.removeThere']}`

    expect(result.current.text(problem)).toBe(words)
    expect(result.current.fields(problem)).toEqual({ '/unit': [words] })
  })

  it('says which of the named documents are marked for deletion', async () => {
    const { result } = renderHook(() => useRecordRefusal(), { wrapper: inAz })
    const uses = [
      { kind: 'receipt_draft', documents: [{ date: '2026-12-30', warehouse: 'Mərkəz', marked: true }, { date: '2026-12-31', warehouse: 'Mərkəz', marked: false }], more: false, unseen: false },
      { kind: 'order', documents: [{ number: 'SO/2026/0001', marked: true }], more: false, unseen: false },
    ]
    const body = JSON.stringify({ title: 'Server.', code: 'catalog.unit_in_use', errors: { '/unit': ['Server.'] }, uses })
    const problem = await readProblem(new Response(body, { status: 400, headers: { 'Content-Type': 'application/problem+json' } }))
    const marked = az['journal.legend.marked']
    const list = `${az['unitUse.receipt_draft']}: 30.12.2026 (Mərkəz, ${marked}), 31.12.2026 (Mərkəz); ${az['unitUse.order']}: SO/2026/0001 (${marked})`

    expect(result.current.text(problem)).toBe(`${az['unitUse.lead'].replace('{list}', list)} ${az['unitUse.removeThere']}`)
  })

  it('tells a member who sees one draft that there are others to ask about', async () => {
    const { result } = renderHook(() => useRecordRefusal(), { wrapper: inAz })
    const uses = [{ kind: 'receipt_draft', documents: [{ date: '2026-12-30', warehouse: 'Mərkəz', marked: false }], more: false, unseen: true }]
    const body = JSON.stringify({ title: 'Server.', code: 'catalog.unit_in_use', errors: { '/unit': ['Server.'] }, uses })
    const problem = await readProblem(new Response(body, { status: 400, headers: { 'Content-Type': 'application/problem+json' } }))
    const lead = az['unitUse.lead'].replace('{list}', `${az['unitUse.receipt_draft']}: 30.12.2026 (Mərkəz)`)

    expect(result.current.text(problem)).toBe(`${lead} ${az['unitUse.removeUnseen']}`)
  })

  it('does not send a member to documents it names none of', async () => {
    const { result } = renderHook(() => useRecordRefusal(), { wrapper: inAz })
    const uses = [{ kind: 'transfer_draft', documents: [], more: false }]
    const body = JSON.stringify({ title: 'Server.', code: 'catalog.unit_in_use', errors: { '/unit': ['Server.'] }, uses })
    const problem = await readProblem(new Response(body, { status: 400, headers: { 'Content-Type': 'application/problem+json' } }))
    const lead = az['unitUse.lead'].replace('{list}', az['unitUse.transfer_draft'])

    expect(result.current.text(problem)).toBe(`${lead} ${az['unitUse.removeUnseen']}`)
  })

  it.each([
    'parties.tax_id_taken_customer',
    'parties.tax_id_taken_inactive_customer',
    'parties.tax_id_taken_supplier',
    'parties.tax_id_taken_inactive_supplier',
  ])('names who has the tax ID in %s, and keeps the server’s words without a name (ERPCO-787)', (code) => {
    const { result } = renderHook(() => useRecordRefusal(), { wrapper: inAz })
    const said = 'The server’s English words.'
    const refused = (party?: string) =>
      {
      const problem = new ProblemError(409, said, code, { '/taxId': [said] })
      Object.assign(problem, { party })
      return problem
    }

    const words = (az as Record<string, string>)[`record.refusal.${code}`].replace('{party}', 'Alma MMC')
    expect(result.current.text(refused('Alma MMC'))).toBe(words)
    expect(result.current.fields(refused('Alma MMC'))).toEqual({ '/taxId': [words] })
    expect(result.current.text(refused())).toBe(said)
    expect(result.current.fields(refused())).toEqual({ '/taxId': [said] })
  })
})
