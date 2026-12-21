import { apiFetch } from '../auth/apiFetch'
import { jsonRequest, ProblemError, readJson } from '../metadata/api'
import type { EntityDefinition, FieldOption, FieldType, LocalizedText } from '../metadata/types'
import type { PatchOperation } from './patch'

/** The four properties an overlay may set on a field the base definition ships. */
export interface OverlayBaseField {
  label?: LocalizedText
  hidden?: boolean
  filterable?: boolean
  sortable?: boolean
}

/** A field the company added: the definition's shape, plus the archived flag that keeps its stored values readable. */
export interface OverlayCustomField {
  name: string
  type: FieldType
  label?: LocalizedText
  required?: boolean
  maxLength?: number
  precision?: number
  reference?: string
  options?: FieldOption[]
  hidden?: boolean
  archived?: boolean
  filterable?: boolean
  sortable?: boolean
  personal?: boolean
}

/** One company's changes to an entity definition, as the Studio edits them. */
export interface Overlay {
  label?: LocalizedText
  order?: string[]
  form?: unknown
  baseFields?: Record<string, OverlayBaseField>
  customFields?: OverlayCustomField[]
}

export interface OverlayView {
  version: number
  overlay: Overlay
}

export interface OverlayVersionRow {
  version: number
  basedOn: number
  createdAt: string
  createdBy: string | null
  active: boolean
}

export interface OverlayVersions {
  activeVersion: number
  versions: OverlayVersionRow[]
}

/** What the preview endpoint answered: the definition a company would get, and the patch that produces it. */
export interface OverlayPreview {
  effective: EntityDefinition
  diff: PatchOperation[]
}

/** One entity the company has: a shipped one or its own. */
export interface EntitySummary {
  name: string
  label: LocalizedText
}

export async function listEntities(signal?: AbortSignal): Promise<EntitySummary[]> {
  return readJson<EntitySummary[]>(await apiFetch('/api/metadata/entities', { signal }))
}

export async function getOverlay(entity: string, signal?: AbortSignal): Promise<OverlayView> {
  return readJson<OverlayView>(await apiFetch(`/api/metadata/entities/${entity}/overlay`, { signal }))
}

export async function getVersions(entity: string, signal?: AbortSignal): Promise<OverlayVersions> {
  return readJson<OverlayVersions>(await apiFetch(`/api/metadata/entities/${entity}/versions`, { signal }))
}

/** Applies the patch without storing it: the only way the Studio learns a change would be refused before it is written. */
export async function previewOverlay(
  entity: string,
  baseVersion: number,
  patch: PatchOperation[],
  signal?: AbortSignal,
): Promise<OverlayPreview> {
  return readJson<OverlayPreview>(
    await apiFetch(
      `/api/metadata/entities/${entity}/overlay/preview`,
      jsonRequest({ baseVersion, patch }, 'POST', signal),
    ),
  )
}

/** Writes the change as the next version; the version the caller edited from must still be the active one. */
export async function applyOverlay(
  entity: string,
  baseVersion: number,
  patch: PatchOperation[],
): Promise<number> {
  const body = await readJson<{ version: number }>(
    await apiFetch(`/api/metadata/entities/${entity}/overlay`, jsonRequest({ baseVersion, patch }, 'POST')),
  )
  return body.version
}

/** Activates an earlier version (or `0`, the base definition); nothing is deleted. */
export async function rollbackOverlay(entity: string, baseVersion: number, toVersion: number): Promise<number> {
  const body = await readJson<{ activeVersion: number }>(
    await apiFetch(
      `/api/metadata/entities/${entity}/overlay/rollback`,
      jsonRequest({ baseVersion, toVersion }, 'POST'),
    ),
  )
  return body.activeVersion
}

/** Whether an assistant is configured, and the instruction length it takes. */
export interface AiStatus {
  configured: boolean
  limits?: { maxInstructionLength: number }
}

export interface AiWarning {
  code: string
  field: string
  message: string
}

/** A change the assistant proposes. Nothing is applied: the patch goes to the overlay preview with `baseVersion`. */
export interface AiProposal {
  baseVersion: number
  patch: PatchOperation[]
  rationale: string
  warnings: AiWarning[]
}

export interface AiRequest {
  entity: string
  instruction: string
  baseVersion: number
  /** The admin's UI language tag; labels are written in it and in English. */
  language: string
}

/** A refused proposal; `retryAfterSeconds` is set when a limit answer said when to ask again. */
export class ProposalRefused extends Error {
  readonly problem: ProblemError
  readonly retryAfterSeconds: number | undefined

  constructor(problem: ProblemError, retryAfterSeconds: number | undefined) {
    super(problem.message)
    this.name = 'ProposalRefused'
    this.problem = problem
    this.retryAfterSeconds = retryAfterSeconds
  }
}

export async function getAiStatus(signal?: AbortSignal): Promise<AiStatus> {
  return readJson<AiStatus>(await apiFetch('/api/ai/status', { signal }))
}

export async function proposeChange(request: AiRequest, signal?: AbortSignal): Promise<AiProposal> {
  const response = await apiFetch('/api/ai/configuration/proposals', jsonRequest(request, 'POST', signal))
  try {
    return await readJson<AiProposal>(response)
  } catch (cause) {
    if (!(cause instanceof ProblemError)) throw cause
    throw new ProposalRefused(cause, Number(response.headers.get('Retry-After')) || undefined)
  }
}
