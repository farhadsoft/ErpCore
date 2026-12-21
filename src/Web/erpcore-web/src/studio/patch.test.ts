import { describe, expect, it } from 'vitest'
import {
  addField,
  archiveCustomField,
  changeOptions,
  enumOptions,
  optionDrafts,
  fieldName,
  hideBaseField,
  hideCustomField,
  markPersonal,
  relabelBaseField,
  relabelCustomField,
  reorder,
} from './patch'
import type { OptionProblem } from './patch'
import type { FieldOption } from '../metadata/types'

describe('overlay patch builder', () => {
  it('turns what the admin typed into an x_-prefixed name', () => {
    expect(fieldName('Discount %')).toBe('x_discount')
    expect(fieldName('x_discount')).toBe('x_discount')
    expect(fieldName('  Due   date ')).toBe('x_due_date')
    expect(fieldName('')).toBe('x_')
  })

  it('appends a custom field with only the values it carries', () => {
    expect(
      addField({ name: 'x_discount', type: 'number', label: { en: 'Discount %' }, precision: 2, required: true }),
    ).toEqual([
      {
        op: 'add',
        path: '/customFields/-',
        value: { name: 'x_discount', type: 'number', label: { en: 'Discount %' }, precision: 2, required: true },
      },
    ])
  })

  it('carries the options of an enum field and the target of a reference field', () => {
    const options = [{ value: 'retail', label: { en: 'Retail' } }]
    expect(addField({ name: 'x_segment', type: 'enum', label: { en: 'Segment' }, options })[0].value).toEqual({
      name: 'x_segment',
      type: 'enum',
      label: { en: 'Segment' },
      options,
    })
    expect(
      addField({ name: 'x_agent', type: 'reference', label: { en: 'Agent' }, reference: 'supplier' })[0].value,
    ).toEqual({ name: 'x_agent', type: 'reference', label: { en: 'Agent' }, reference: 'supplier' })
  })

  // The Studio words each problem in the user's language; the helper only says which problem it found.
  const named = (problem: OptionProblem) => JSON.stringify(problem)

  it('trims option rows, drops empty ones and labels an unlabelled value with itself', () => {
    expect(
      enumOptions([
        { value: ' retail ', label: ' Retail ' },
        { value: '', label: '' },
        { value: 'b2b', label: '' },
      ], 'en', named),
    ).toEqual({
      options: [
        { value: 'retail', label: { en: 'Retail' } },
        { value: 'b2b', label: { en: 'b2b' } },
      ],
    })
  })

  it('refuses an empty option set, a label without a value and a value listed twice', () => {
    expect(enumOptions([], 'en', named)).toEqual({ problem: '{"kind":"none"}' })
    expect(enumOptions([{ value: ' ', label: '' }], 'en', named)).toEqual({ problem: '{"kind":"none"}' })
    expect(enumOptions([{ value: '', label: 'Retail' }], 'en', named)).toEqual({
      problem: '{"kind":"noValue","label":"Retail"}',
    })
    expect(
      enumOptions(
        [
          { value: 'retail', label: 'Retail' },
          { value: 'retail ', label: 'Shops' },
        ],
        'en',
        named,
      ),
    ).toEqual({ problem: '{"kind":"twice","value":"retail"}' })
  })

  it('keeps the value of an existing option as stored and its label in every language', () => {
    const stored: FieldOption[] = [
      { value: ' red ', label: { en: 'Red', az: 'Qırmızı' } },
      { value: 'blue', label: { en: 'Blue' } },
    ]

    expect(enumOptions(optionDrafts(stored, 'en'), 'en', named)).toEqual({ options: stored })

    const [red, blue] = optionDrafts(stored, 'az')
    expect(enumOptions([{ ...red, label: 'Al' }, { ...blue, label: '' }], 'az', named)).toEqual({
      options: [
        { value: ' red ', label: { en: 'Red', az: 'Al' } },
        { value: 'blue', label: { en: 'blue' } },
      ],
    })
  })

  it('replaces the options of a custom field by its overlay index', () => {
    const options = [{ value: 'red', label: { en: 'Red' } }]
    expect(changeOptions(2, options)).toEqual([{ op: 'add', path: '/customFields/2/options', value: options }])
  })

  it('relabels a base field and a custom field by its overlay index', () => {
    expect(relabelBaseField('name', { en: 'Customer name' })).toEqual([
      { op: 'add', path: '/baseFields/name/label', value: { en: 'Customer name' } },
    ])
    expect(relabelCustomField(0, { en: 'Discount %' })).toEqual([
      { op: 'add', path: '/customFields/0/label', value: { en: 'Discount %' } },
    ])
  })

  it('hides a base field and a custom field', () => {
    expect(hideBaseField('taxId', true)).toEqual([{ op: 'add', path: '/baseFields/taxId/hidden', value: true }])
    expect(hideCustomField(2, false)).toEqual([{ op: 'add', path: '/customFields/2/hidden', value: false }])
  })

  it('archives a custom field instead of removing it', () => {
    expect(archiveCustomField(1, true)).toEqual([{ op: 'add', path: '/customFields/1/archived', value: true }])
  })

  it('marks a field personal but never takes the flag back', () => {
    expect(markPersonal(3)).toEqual([{ op: 'add', path: '/customFields/3/personal', value: true }])
  })

  it('sends the whole display order', () => {
    expect(reorder(['country', 'name'])).toEqual([{ op: 'add', path: '/order', value: ['country', 'name'] }])
  })
})
