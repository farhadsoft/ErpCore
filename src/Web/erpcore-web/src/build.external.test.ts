// @vitest-environment node
import { mkdtempSync, readFileSync, readdirSync, rmSync, statSync } from 'node:fs'
import { tmpdir } from 'node:os'
import { join, relative } from 'node:path'
import { build } from 'vite'
import { afterAll, beforeAll, describe, expect, it } from 'vitest'

/**
 * No phone-home (GH #756, Security's phone-home check N-1). `styles/external.test.ts` keeps our own source free of other hosts;
 * this test builds the app as it ships and scans the output, so code bundled from a dependency is read too. Every origin that may
 * appear is listed with the files it may appear in and why it is text, not a request. A new origin fails the test: read what
 * the dependency does with it before adding an entry. CI runs the tests before `npm run build`, so the test builds by itself
 * into a temporary folder.
 */
// Built from parts, so styles/external.test.ts, which scans this file too, does not read them as URLs.
const at = (scheme: string, host: string) => [scheme, host].join(':' + '/'.repeat(2))

const allowed: { origin: string; files: RegExp; why: string }[] = [
  { origin: at('http', 'www.w3.org'), files: /^(assets\/index-[\w-]+\.js|favicon\.svg)$/, why: 'SVG, MathML, XLink and XML namespace names (React DOM, the icon); never loaded' },
  { origin: at('http', 'c2pa.org'), files: /^favicon\.svg$/, why: 'metadata namespace name inside the icon file; never loaded' },
  { origin: at('https', 'formatjs.github.io'), files: /^assets\/index-[\w-]+\.js$/, why: 'documentation links inside react-intl error messages; text only' },
  { origin: at('https', 'react.dev'), files: /^assets\/index-[\w-]+\.js$/, why: 'link to the React error decoder inside error messages; text only' },
  { origin: at('https', 'bit.ly'), files: /^workbox-[\w-]+\.js$/, why: 'documentation link inside a workbox error message; text only' },
  { origin: at('http', 'scripts.sil.org'), files: /^fonts\/OFL\.txt$/, why: 'the SIL Open Font License text shipped next to Inter' },
  { origin: at('https', 'github.com'), files: /^fonts\/OFL\.txt$/, why: "Inter's project page in its licence text" },
]

const absolute = /https?:\/\/[^\s"'`<>(){}[\]\\,;]+/g
const binary = /\.(png|jpe?g|gif|ico|webp|woff2?|ttf|otf|eot)$/

let outDir = ''

function walk(dir: string): string[] {
  return readdirSync(dir).flatMap((name) => {
    const path = join(dir, name)
    return statSync(path).isDirectory() ? walk(path) : [path]
  })
}

function found(): { file: string; origin: string }[] {
  return walk(outDir)
    .filter((path) => !binary.test(path))
    .flatMap((path) => {
      const file = relative(outDir, path).split('\\').join('/')
      return (readFileSync(path, 'utf8').match(absolute) ?? []).map((url) => ({ file, origin: URL.canParse(url) ? new URL(url).origin : url }))
    })
}

beforeAll(async () => {
  outDir = mkdtempSync(join(tmpdir(), 'erpcore-web-build-'))
  // Vitest runs with NODE_ENV=test, which would build React's and workbox's development bundles; the scan reads what ships.
  const nodeEnv = process.env.NODE_ENV
  process.env.NODE_ENV = 'production'
  try {
    await build({
      configFile: join(process.cwd(), 'vite.config.ts'),
      mode: 'production',
      logLevel: 'silent',
      build: { outDir, emptyOutDir: true },
    })
  } finally {
    process.env.NODE_ENV = nodeEnv
  }
}, 180_000)

afterAll(() => {
  if (outDir) rmSync(outDir, { recursive: true, force: true })
})

describe('the built app names no host outside the allow-list', () => {
  it('builds the shell, the bundle and the service worker', () => {
    const files = walk(outDir).map((path) => relative(outDir, path).split('\\').join('/'))
    expect(files).toContain('index.html')
    expect(files).toContain('sw.js')
    expect(files.some((file) => /^assets\/index-[\w-]+\.js$/.test(file))).toBe(true)
  })

  it('has every origin on the allow-list, in a file it is allowed in', () => {
    const unexpected = found()
      .filter(({ file, origin }) => !allowed.some((entry) => entry.origin === origin && entry.files.test(file)))
      .map(({ file, origin }) => `${file}: ${origin}`)
    expect([...new Set(unexpected)].sort()).toEqual([])
  })

  it('keeps no allow-list entry that matches nothing', () => {
    const seen = found()
    const stale = allowed
      .filter((entry) => !seen.some(({ file, origin }) => entry.origin === origin && entry.files.test(file)))
      .map((entry) => entry.origin)
    expect(stale).toEqual([])
  })
})
