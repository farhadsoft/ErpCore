import { describe, expect, it } from 'vitest'
import { ProblemError } from '../metadata/api'
import type { Draft } from './draft'
import { refusedAt, refusedLine, stillRefused } from './refusedAt'

const draft = { issueDate: '2026-11-28', saleDate: '2027-01-28', exemptionBasis: 'x', priceListId: 'a', lines: [] } as unknown as Draft
const refusal = (pointer: string) => new ProblemError(409, 'title', 'code', { [pointer]: ['message'] })

describe('a refusal that points at a field above or beside the lines', () => {
  it.each([
    ['/saleDate', 'saleDate', 'saleDate'],
    ['/exemptionBasis', 'exemptionBasis', 'exemptionBasis'],
    ['/priceListId', 'priceList', 'priceListId'],
  ] as const)('marks %s until its value changes', (pointer, field, value) => {
    const at = refusedAt(refusal(pointer), draft)

    expect(at).toEqual({ field })
    expect(refusedLine(at)).toBeUndefined()
    expect(stillRefused([at!], draft, { ...draft, issueDate: '2026-11-29' })).toHaveLength(1)
    expect(stillRefused([at!], draft, { ...draft, [value]: 'other' })).toHaveLength(0)
  })
})
