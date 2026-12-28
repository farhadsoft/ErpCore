/**
 * Keeps a signed-in tab on the bundle the server is serving, without ever throwing away work in progress.
 *
 * Why this exists: the service worker precaches `index.html` and the hashed assets, so a tab opened before an upgrade kept running
 * the previous bundle. The generated `sw.js` calls `skipWaiting()` and `clientsClaim()`, but nothing asked the browser for a new
 * worker and nothing reloaded the page when one took control.
 *
 * The rule now: registration happens here (not in the injected `registerSW.js`), the browser checks for a new worker on load, when
 * the tab becomes visible and every five minutes, and the server's build id is compared with the one baked into this bundle so a
 * page served from a stale cache notices too. A new build never reloads by itself: with no unsaved work the reload waits for the
 * next navigation, and with unsaved work the page only shows a banner — a reload there would discard what the user typed.
 */

import { hasUnsavedChanges } from './unsaved'

/** The build id baked in at build time (`APP_BUILD_ID`, see `vite.config.ts`). */
declare const __BUILD_ID__: string

export const RELEASE_CHECK_INTERVAL_MS = 5 * 60_000

export const DEV_BUILD = 'dev'

/**
 * A mismatch only when both sides name a real build. An empty value, or `dev` (the SPA built by `npm run dev` and the API started
 * from source without `APP_BUILD_ID`), is unknown: comparing them would reload a development page forever.
 */
export function isStale(local: string | undefined, remote: string | undefined): boolean {
  const known = (value: string | undefined) => Boolean(value) && value !== DEV_BUILD
  return known(local) && known(remote) && local !== remote
}

/**
 * Reloads at most once per build id. Without the guard a server that keeps answering an older id would reload the page on every
 * later navigation, and the page would never settle.
 */
export function reloadOnce(seen: Set<string>, remote: string, reload: () => void): boolean {
  if (!remote || seen.has(remote)) {
    return false
  }
  seen.add(remote)
  reload()
  return true
}

/**
 * The builds this tab already reloaded for, kept in `sessionStorage` as well as in memory. A reload that lands on the old shell — the
 * worker had nothing newer — would otherwise start a fresh page with an empty set and reload again at the next navigation.
 */
const SEEN_BUILDS_KEY = 'erpcore.build.seen'

function loadSeenBuilds(): string[] {
  try {
    const parsed: unknown = JSON.parse(sessionStorage.getItem(SEEN_BUILDS_KEY) ?? '[]')
    return Array.isArray(parsed) ? parsed.filter((id): id is string => typeof id === 'string') : []
  } catch {
    return []
  }
}

function saveSeenBuilds(ids: Iterable<string>): void {
  try {
    sessionStorage.setItem(SEEN_BUILDS_KEY, JSON.stringify([...ids]))
  } catch {
    // Private mode or a full quota: the in-memory set still stops a second reload within this page.
  }
}

export type BuildFetcher = () => Promise<string | undefined>

/** `GET /api/build`: the id of the image that is answering right now. A failure means "unknown", never "stale". */
export const fetchServerBuild: BuildFetcher = async () => {
  try {
    const response = await fetch('/api/build', { cache: 'no-store' })
    if (!response.ok) {
      return undefined
    }
    const body = (await response.json()) as { id?: string }
    return body.id
  } catch {
    return undefined
  }
}

/**
 * `available`: the server is the same application, one build newer — a reload is enough.
 * `incompatible`: a request failed against a server whose build id differs — the page may be talking to routes it does not know.
 */
export type UpdateKind = 'available' | 'incompatible'

type Live = { compare: (kind: UpdateKind) => Promise<void>; navigate: () => void }

let live: Live | null = null
let comparing = false
let notice: UpdateKind | null = null
const noticeListeners = new Set<() => void>()

/** The banner the page should show right now, or null. */
export function currentNotice(): UpdateKind | null {
  return notice
}

/** Subscribes a component to the banner state; `useSyncExternalStore` in `UpdateBanner` is the only caller. */
export function subscribeNotice(listener: () => void): () => void {
  noticeListeners.add(listener)
  return () => {
    noticeListeners.delete(listener)
  }
}

function setNotice(next: UpdateKind | null): void {
  if (notice === next) return
  notice = next
  for (const listener of noticeListeners) listener()
}

/**
 * A request failed. Any 4xx or 5xx can mean the tab is talking to a newer server that no longer has the route it asked for, so the
 * build ids are compared; a mismatch becomes `incompatible`. Called from `apiFetch` on its own error path, so it never throws.
 */
export function reportApiFailure(status: number): void {
  // One comparison at a time: a page whose polling endpoint 500s would otherwise fetch /api/build on every failed request.
  if (status < 400 || !live || comparing) return
  comparing = true
  void live
    .compare('incompatible')
    .catch(() => undefined)
    .finally(() => {
      comparing = false
    })
}

/** The shell calls this when it switches view or entity: the moment a pending reload may run. */
export function notifyNavigation(): void {
  live?.navigate()
}

/** Tests only: the module outlives a test file in the module registry. */
export function resetUpdateState(): void {
  live = null
  comparing = false
  setNotice(null)
  noticeListeners.clear()
}

export type UpdateWatcherOptions = {
  buildId?: string
  fetchBuild?: BuildFetcher
  reload?: () => void
  checkIntervalMs?: number
}

/**
 * Wires the checks and returns a disposer. It is safe to call in a browser without service-worker support (a plain dev server):
 * the build-id comparison still runs, and registration is skipped.
 */
export function startUpdateWatcher(options: UpdateWatcherOptions = {}): () => void {
  const buildId = options.buildId ?? (typeof __BUILD_ID__ === 'string' ? __BUILD_ID__ : '')
  const fetchBuild = options.fetchBuild ?? fetchServerBuild
  const reload = options.reload ?? (() => window.location.reload())
  const interval = options.checkIntervalMs ?? RELEASE_CHECK_INTERVAL_MS
  const seen = new Set<string>(loadSeenBuilds())
  let registration: ServiceWorkerRegistration | undefined
  let disposed = false
  let pending: { kind: UpdateKind; key: string } | null = null

  const onUpdate = (kind: UpdateKind, key: string) => {
    // Unsaved work: a reload would discard it, so the page offers the reload instead of taking it.
    if (hasUnsavedChanges()) {
      setNotice(kind)
      return
    }

    pending = { kind, key }
  }

  const navigate = () => {
    if (!pending) return

    // The work may have been typed after the update was noticed: check again at the one moment a reload would run.
    if (hasUnsavedChanges()) {
      setNotice(pending.kind)
      return
    }

    const key = pending.key

    if (
      reloadOnce(seen, key, () => {
        // Written before the reload: the next page load must know this build was already tried. The `controller` sentinel is not a
        // build id — persisting it would suppress the next worker-driven reload in this tab until the five-minute check re-armed.
        if (key !== 'controller') {
          saveSeenBuilds(seen)
        }
        reload()
      })
    ) {
      pending = null
    }
  }

  const compare = async (kind: UpdateKind) => {
    const remote = await fetchBuild()
    if (remote && isStale(buildId, remote)) {
      onUpdate(kind, remote)
    }
  }

  const check = async () => {
    if (disposed) {
      return
    }
    await registration?.update().catch(() => undefined)
    await compare('available')
  }

  const onVisibility = () => {
    if (document.visibilityState === 'visible') {
      void check()
    }
  }

  // Whether a worker already served this page. A first visit has none until the one just registered claims it.
  let controlled = false

  const onControllerChange = () => {
    // A new worker took over from an old one: the running bundle is the previous one. The first worker of a first visit
    // replaces nothing, and a reload for it only loses the user's first menu press.
    const upgraded = controlled
    controlled = true
    if (!disposed && upgraded) {
      onUpdate('available', 'controller')
    }
  }

  live = { compare, navigate }

  void (async () => {
    // `npm run dev` serves no /sw.js: registering there only produces a 404 on every load.
    if (typeof navigator !== 'undefined' && 'serviceWorker' in navigator && import.meta.env.PROD) {
      // Read before registering: the new worker claims the page as soon as it is active.
      controlled = Boolean(navigator.serviceWorker.controller)
      registration = await navigator.serviceWorker.register('/sw.js', { scope: '/' }).catch(() => undefined)
      // The page can be torn down while the registration is in flight; adding the listener then would outlive the disposer.
      if (disposed) return
      navigator.serviceWorker.addEventListener('controllerchange', onControllerChange)
      await check()
    } else {
      await compare('available')
    }
  })()

  const timer = setInterval(() => void check(), interval)
  document.addEventListener('visibilitychange', onVisibility)

  return () => {
    disposed = true
    clearInterval(timer)
    document.removeEventListener('visibilitychange', onVisibility)
    if (typeof navigator !== 'undefined' && 'serviceWorker' in navigator) {
      navigator.serviceWorker.removeEventListener('controllerchange', onControllerChange)
    }
    if (live?.navigate === navigate) live = null
  }
}
