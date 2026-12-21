import { readFileSync, readdirSync, statSync } from 'node:fs'
import { join, relative } from 'node:path'
import { describe, expect, it } from 'vitest'

/**
 * Self-hosting (ADR-0013): the shell, the stylesheets, the public assets and the app code never reference another host. A
 * CDN font, a Google Fonts `@import`, a remote stylesheet or a script fetching from another origin would leak every visitor's
 * IP address to a third party and break offline use. Licence texts and the fonts README may cite upstream URLs as prose, so
 * `.txt` and `.md` files are not scanned; binary files have no URLs to scan. Test files (the jsdom origin) and the dev
 * server's API proxy in `vite.config.ts` never ship, so they may name `http://localhost` and nothing else.
 * A protocol-relative reference (a quote, `(` or `=` followed by two slashes and a host) counts as a URL too. Comments in
 * shipped code are scanned like the code: cite an upstream URL in a `.md` file instead.
 */
const root = process.cwd()
const scanned = /\.(html|css|js|mjs|ts|tsx|json|webmanifest|svg|xml)$/
const localOnly = /(\.(?:test|spec)\.tsx?|\/vite\.config\.ts)$/
const localhost = /^(?:http:)?\/\/localhost(?::\d+)?(?:\/|$)/

function walk(dir: string): string[] {
  return readdirSync(dir).flatMap((name) => {
    const path = join(dir, name)
    return statSync(path).isDirectory() ? walk(path) : [path]
  })
}

const files = [`${root}/index.html`, `${root}/vite.config.ts`, ...walk(`${root}/src`), ...walk(`${root}/public`)].filter((path) =>
  scanned.test(path),
)

const absolute = /https?:\/\/[^\s'"`)]+/g
const protocolRelative = /["'`(=]\s*(\/\/[^/\s"'`][^\s"'`)]*)/g

const namespaces = /\sxmlns(?::\w+)?="[^"]*"/g

function urlsIn(text: string): string[] {
  return [...(text.match(absolute) ?? []), ...[...text.matchAll(protocolRelative)].map((match) => match[1])]
}

function externalUrls(path: string): string[] {
  // An XML namespace is a name, not a load: a standalone SVG needs one.
  const urls = urlsIn(readFileSync(path, 'utf8').replace(namespaces, ''))
  return localOnly.test(path) ? urls.filter((url) => !localhost.test(url)) : urls
}

describe('no external hosts', () => {
  it('scans the shell, the stylesheets, the public assets and the app code', () => {
    const names = files.map((path) => relative(root, path))
    expect(names).toContain('index.html')
    expect(names).toContain('src/index.css')
    expect(names).toContain('src/styles/fonts.css')
    expect(names).toContain('src/styles/tokens.css')
    expect(names).toContain('vite.config.ts')
    expect(names).toContain('src/main.tsx')
    expect(names.filter((name) => /\.tsx?$/.test(name)).length).toBeGreaterThan(20)
  })

  it('lets tests and the dev proxy name localhost and nothing else', () => {
    expect(localhost.test('http://localhost/pdf-1')).toBe(true)
    expect(localhost.test('http://localhost:5173')).toBe(true)
    expect(localhost.test('//localhost:5173')).toBe(true)
    // Built from parts, so the scan of this very file does not see them as URLs.
    expect(localhost.test(['http:', '', 'localhost.evil.example', 'x'].join('/'))).toBe(false)
    expect(localhost.test(['https:', '', 'localhost', 'x'].join('/'))).toBe(false)
  })

  it('sees a protocol-relative reference and not a comment or a division', () => {
    const scan = urlsIn
    const slashes = '/'.repeat(2)
    expect(scan(`const s = "${slashes}cdn.example.com/x.js"`)).toEqual([`${slashes}cdn.example.com/x.js`])
    expect(scan(`<script src="${slashes}cdn.example.com/a.js">`)).toEqual([`${slashes}cdn.example.com/a.js`])
    expect(scan(`@import url(${slashes}fonts.example.com/css)`)).toEqual([`${slashes}fonts.example.com/css`])
    expect(scan(`const r = x / y ${slashes} ratio`)).toEqual([])
    expect(scan(`${slashes}${slashes} a comment`)).toEqual([])
  })

  for (const path of files) {
    it(`${relative(root, path)} references no external host`, () => {
      expect(externalUrls(path)).toEqual([])
    })
  }
})
