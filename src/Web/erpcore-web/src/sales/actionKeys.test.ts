import { describe, expect, it } from 'vitest'
import { ProblemError } from '../metadata/api'
import { ActionKeys } from './actionKeys'

async function keyOf(keys: ActionKeys, action: string, failure?: Error): Promise<string> {
  let used = ''
  await keys
    .run(action, async (key) => {
      used = key
      if (failure) throw failure
    })
    .catch(() => undefined)
  return used
}

describe('ActionKeys', () => {
  it('reuses the key while the answer is unknown', async () => {
    const keys = new ActionKeys()
    const first = await keyOf(keys, 'create', new TypeError('network'))
    const second = await keyOf(keys, 'create', new ProblemError(502, 'bad gateway', undefined, {}))
    const third = await keyOf(keys, 'create', new ProblemError(409, 'running', 'idempotency.in_progress', {}))
    expect(second).toBe(first)
    expect(third).toBe(first)
    expect(await keyOf(keys, 'create')).toBe(first)
  })

  it('hands over a key before its request goes, and takes it back after a reload', async () => {
    let told: [string, string][] = []
    const keys: ActionKeys = new ActionKeys([], () => (told = keys.entries()))
    const sent = await keys.run('create', async (key) => {
      expect(told).toEqual([['create', key]])
      return key
    })
    expect(keys.entries()).toEqual([])
    expect(await keyOf(new ActionKeys([['create', sent]]), 'create')).toBe(sent)
  })

  it('takes a new key after a success, after a refusal and for another action', async () => {
    const keys = new ActionKeys()
    const done = await keyOf(keys, 'create')
    const refused = await keyOf(keys, 'create', new ProblemError(409, 'no stock', 'sales.stock', {}))
    expect(refused).not.toBe(done)
    const next = await keyOf(keys, 'create', new TypeError('network'))
    expect(next).not.toBe(refused)
    expect(await keyOf(keys, 'post')).not.toBe(next)
  })
})
