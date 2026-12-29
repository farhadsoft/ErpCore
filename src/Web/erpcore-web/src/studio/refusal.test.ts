import { describe, expect, it } from 'vitest'
import { readProblem, type RefusedField } from '../metadata/api'
import type { FieldDefinition } from '../metadata/types'
import { addField, changeOptions } from './patch'
import { studioRefusal } from './refusal'

const colour: FieldDefinition = {
  name: 'x_colour',
  type: 'enum',
  label: { en: 'Colour', az: 'Rəng' },
  options: ['red', 'blue', 'pink'].map((value) => ({ value, label: { en: value } })),
}
const old: FieldDefinition = { name: 'x_old', type: 'string', label: { en: 'Old' }, archived: true }
const custom = [old, colour]
const fields: FieldDefinition[] = [{ name: 'name', type: 'string', label: { en: 'Name' } }, ...custom]

/** What the Studio says of a refusal as the server sends it. */
const refusal = async (
  code: string,
  refusedField: RefusedField | undefined,
  change: Parameters<typeof studioRefusal>[1] = adds('x_size'),
  locale = 'en',
) => {
  const body = JSON.stringify({ title: 'English title', code, refusedField })
  return studioRefusal(await readProblem(new Response(body, { status: 400, headers: { 'Content-Type': 'application/json' } })), change, fields, custom, locale)
}
const adds = (name: string) => addField({ name, type: 'number', label: { en: 'New' } })

describe('studioRefusal', () => {
  it('names the field that has the name, and whether it is archived', async () => {
    expect(await refusal('metadata.duplicate_field', { name: 'x_colour' }, adds('x_colour'), 'az')).toEqual({
      id: 'studio.refusal.duplicate',
      values: { field: 'x_colour', label: 'Rəng', archived: 'no' },
    })
    expect((await refusal('metadata.duplicate_field', { name: 'x_old' }))?.values).toEqual({
      field: 'x_old',
      label: 'Old',
      archived: 'yes',
    })
  })

  it('names the type a name had before, also in a change of several operations', async () => {
    const facts = { name: 'x_b', type: 'number', earlierType: 'date' }
    expect(await refusal('metadata.field_name_reused', facts, [...adds('x_a'), ...adds('x_b')])).toEqual({
      id: 'studio.refusal.nameReused',
      values: { field: 'x_b' },
      types: { type: 'number', earlier: 'date' },
    })
  })

  it('tells a new field from one that lost its personal mark in a rollback', async () => {
    expect(await refusal('metadata.personal_downgrade_refused', { name: 'x_size' })).toEqual({
      id: 'studio.refusal.personal',
      values: { field: 'x_size', existing: 'no' },
    })
    expect((await refusal('metadata.personal_downgrade_refused', { name: 'x_old' }))?.values).toEqual({
      field: 'x_old',
      existing: 'yes',
    })
  })

  it('names the option records hold, and knows where it went missing', async () => {
    const during = async (change: Parameters<typeof studioRefusal>[1]) =>
      (await refusal('metadata.option_in_use', { name: 'x_colour', option: 'pink' }, change))?.values
    const edit = changeOptions(1, colour.options!.slice(0, 1))
    expect(await during(edit)).toEqual({ field: 'x_colour', option: 'pink', during: 'edit' })
    expect((await during('rollback'))?.during).toBe('rollback')
    expect((await during(adds('x_colour')))?.during).toBe('other')
    expect((await during([...edit, ...adds('x_b')]))?.during).toBe('other')
    expect((await during(changeOptions(0, [])))?.during).toBe('other')
  })

  it('leaves the server its own words where a fact is missing', async () => {
    expect(await refusal('metadata.duplicate_field', undefined)).toBeNull()
    expect(await refusal('metadata.duplicate_field', { name: 'x_twice' })).toBeNull()
    expect(await refusal('metadata.field_name_reused', { name: 'x_size', type: 'number' })).toBeNull()
    expect(await refusal('metadata.option_in_use', { name: 'x_colour' })).toBeNull()
    expect(await refusal('metadata.limit_exceeded', { name: 'x_size' })).toBeNull()
  })
})
