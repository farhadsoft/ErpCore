import { apiFetch } from '../auth/apiFetch'
import { jsonRequest, readJson } from '../metadata/api'

/** One folder of a list's tree; `parentId` is null on the top level. */
export interface Group {
  id: string
  parentId: string | null
  name: string
  version: number
}

/** The tree routes of each entity whose list is browsed by groups. */
// Customers and suppliers share one tree.
const parties = { path: '/api/parties/groups', members: 'partyIds', write: 'parties.write' }
const TREES: Record<string, { path: string; members: string; write: string }> = {
  product: { path: '/api/catalog/product-groups', members: 'productIds', write: 'catalog.write' },
  customer: parties,
  supplier: parties,
}

/** The permission every write to a tree needs: its routes ask the module's write permission, the assign route included. */
export function groupWritePermission(path: string): string | undefined {
  return Object.values(TREES).find((tree) => tree.path === path)?.write
}

/** Where the entity's tree lives, or undefined for a list without one. */
export function groupPath(entity: string): string | undefined {
  return Object.hasOwn(TREES, entity) ? TREES[entity].path : undefined
}

export async function listGroups(path: string, signal?: AbortSignal): Promise<Group[]> {
  const groups = await readJson<Group[]>(await apiFetch(path, { signal }))
  return Array.isArray(groups) ? groups : []
}

export async function createGroup(path: string, name: string, parentId: string | null): Promise<Group> {
  return readJson<Group>(await apiFetch(path, jsonRequest({ name, parentId }, 'POST')))
}

export async function renameGroup(path: string, group: Group, name: string): Promise<Group> {
  return readJson<Group>(await apiFetch(`${path}/${group.id}`, jsonRequest({ name, version: group.version }, 'PUT')))
}

export async function moveGroup(path: string, group: Group, parentId: string | null): Promise<Group> {
  return readJson<Group>(
    await apiFetch(`${path}/${group.id}/move`, jsonRequest({ parentId, version: group.version }, 'POST')),
  )
}

export async function deleteGroup(path: string, group: Group): Promise<void> {
  const response = await apiFetch(`${path}/${group.id}`, { method: 'DELETE' })
  // A 204 has no body; anything else refused is a problem, which readJson throws.
  if (!response.ok) await readJson(response)
}

/** Takes a record out of every group: the record form cannot send a null group. */
export async function clearGroup(entity: string, id: string): Promise<void> {
  const { path, members } = TREES[entity]
  await readJson(await apiFetch(`${path}/assign`, jsonRequest({ [members]: [id], groupId: null }, 'POST')))
}
