import { createHash } from 'node:crypto'
import { existsSync, readFileSync, readdirSync } from 'node:fs'
import { brotliDecompressSync } from 'node:zlib'
import { describe, expect, it } from 'vitest'

/**
 * The self-hosted fonts (ADR-0013): every declared file exists, is WOFF2, is licensed and checksummed, stays inside the size
 * budget, and the stacks actually draw the characters the product prints. Coverage is read from each file's own `cmap`, walking
 * the stack the way a browser does (family by family; within a family, the faces whose `unicode-range` holds the character), so a
 * face that claims a character it lacks is caught here rather than as a tofu box or a system-font glyph in a screenshot.
 */
const root = process.cwd()
const fontsDir = `${root}/public/fonts`
const css = readFileSync(`${root}/src/styles/fonts.css`, 'utf8')
const readme = readFileSync(`${fontsDir}/README.md`, 'utf8')

type Face = { family: string; file: string; weights: [number, number]; ranges: [number, number][] }

const faces: Face[] = [...css.matchAll(/@font-face\s*{([^}]*)}/g)].map(([, body]) => {
  const family = /font-family:\s*'([^']+)'/.exec(body)![1]
  const file = /url\('\/fonts\/([^']+)'\)/.exec(body)![1]
  const [low, high = low] = /font-weight:\s*([\d ]+);/.exec(body)![1].trim().split(/\s+/).map(Number)
  const ranges = /unicode-range:\s*([^;]+);/
    .exec(body)![1]
    .split(',')
    .map((range) => {
      const [start, end = start] = range.trim().replace(/^U\+/, '').split('-').map((hex) => parseInt(hex, 16))
      return [start, end] as [number, number]
    })
  return { family, file, weights: [low, high], ranges }
})

const LICENCE: Record<string, string> = {
  Inter: 'OFL.txt',
}

function stack(name: string): string[] {
  const value = new RegExp(`--${name}:\\s*([^;]+);`).exec(css)![1]
  return value.split(',').map((entry) => entry.trim().replace(/^'|'$/g, ''))
}

describe('font files', () => {
  it('declares the three Inter subsets', () => {
    expect(faces.map((face) => [face.family, face.file])).toEqual([
      ['Inter', 'inter-latin-wght-normal.woff2'],
      ['Inter', 'inter-latin-ext-wght-normal.woff2'],
      ['Inter', 'inter-cyrillic-wght-normal.woff2'],
    ])
  })

  it('serves every declared file as WOFF2', () => {
    for (const face of faces) {
      const path = `${fontsDir}/${face.file}`
      expect(existsSync(path), face.file).toBe(true)
      expect(readFileSync(path).subarray(0, 4).toString('latin1'), face.file).toBe('wOF2')
    }
  })

  it('ships an OFL text beside every family', () => {
    for (const family of new Set(faces.map((face) => face.family))) {
      const licence = LICENCE[family]
      expect(licence, family).toBeDefined()
      expect(readFileSync(`${fontsDir}/${licence}`, 'utf8'), family).toContain('SIL Open Font License, Version 1.1')
    }
  })

  it('matches the checksums in public/fonts/README.md, file for file', () => {
    const listed = Object.fromEntries(
      [...readme.matchAll(/^\| `([^`]+\.woff2)` \| (\d+) \| `([0-9a-f]{64})` \|$/gm)].map((m) => [m[1], m[3]]),
    )
    const onDisk = readdirSync(fontsDir).filter((name) => name.endsWith('.woff2')).sort()

    expect(Object.keys(listed).sort()).toEqual(onDisk)
    expect(onDisk.sort()).toEqual(faces.map((face) => face.file).sort())
    for (const name of onDisk) {
      expect(createHash('sha256').update(readFileSync(`${fontsDir}/${name}`)).digest('hex'), name).toBe(listed[name])
    }
  })

  it('stays under the 260 KB budget', () => {
    const total = faces.reduce((sum, face) => sum + readFileSync(`${fontsDir}/${face.file}`).length, 0)
    expect(total).toBeLessThan(260 * 1024)
  })
})

describe('font stacks', () => {
  it('puts Inter first, and numbers use the same stack', () => {
    expect(stack('font-ui')[0]).toBe('Inter')
    expect(/--font-num:\s*var\(--font-ui\);/.test(css)).toBe(true)
  })

  const glyphs = new Map<string, (codePoint: number) => boolean>()
  const covers = (file: string, codePoint: number) => {
    if (!glyphs.has(file)) {
      glyphs.set(file, readCmap(readFileSync(`${fontsDir}/${file}`)))
    }
    return glyphs.get(file)!(codePoint)
  }

  it('reads a glyph as missing when the file lacks it (the reader is not vacuous)', () => {
    expect(covers('inter-latin-ext-wght-normal.woff2', 0x20bc)).toBe(true)
    expect(covers('inter-latin-wght-normal.woff2', 0x20bc)).toBe(false)
    expect(covers('inter-latin-wght-normal.woff2', 0x0454)).toBe(false)
    expect(covers('inter-latin-wght-normal.woff2', 0x41)).toBe(true)
  })

  /** The family that draws `codePoint` at `weight`, as a browser picks it; `undefined` means the system fallback. */
  function drawnBy(families: string[], codePoint: number, weight: number): string | undefined {
    return families.find((family) =>
      faces.some(
        (face) =>
          face.family === family &&
          face.weights[0] <= weight &&
          weight <= face.weights[1] &&
          face.ranges.some(([start, end]) => start <= codePoint && codePoint <= end) &&
          covers(face.file, codePoint),
      ),
    )
  }

  const product = [
    '0123456789.,',
    ' ', // no-break space: the az and uk digit grouping
    '−', // true minus
    '€₴₼',
    'əƏıİşŞğĞçÇöÖüÜ', // az
    'єЄіІїЇґҐ', // uk
    'Qaimə №',
  ].join('')

  it("draws the product's characters from Inter, never the system", () => {
    for (const weight of [400, 600, 700]) {
      for (const char of product) {
        const codePoint = char.codePointAt(0)!
        expect(drawnBy(stack('font-ui'), codePoint, weight), `U+${codePoint.toString(16).toUpperCase()} at ${weight}`).toBe('Inter')
      }
    }
  })
})

/**
 * A minimal WOFF2 reader: the table directory, the single Brotli stream, and the `cmap` subtables of format 4 and 12. `cmap` is
 * never transformed in WOFF2, so it sits in the stream at the sum of the preceding tables' stored lengths.
 */
function readCmap(woff2: Buffer): (codePoint: number) => boolean {
  const numTables = woff2.readUInt16BE(12)
  const compressedLength = woff2.readUInt32BE(20)
  let at = 48
  const base128 = () => {
    let value = 0
    for (let i = 0; i < 5; i++) {
      const byte = woff2[at++]
      value = value * 128 + (byte & 0x7f)
      if ((byte & 0x80) === 0) return value
    }
    throw new Error('bad UIntBase128')
  }

  let offset = 0
  let cmap: { offset: number; length: number } | undefined
  for (let i = 0; i < numTables; i++) {
    const flags = woff2[at++]
    const known = flags & 0x3f
    const tag = known === 0x3f ? woff2.toString('latin1', at, (at += 4)) : known === 0 ? 'cmap' : `#${known}`
    const version = flags >> 6
    const length = base128()
    // glyf (10) and loca (11) are transformed at version 0; every other table only at a non-zero version.
    const transformed = known === 10 || known === 11 ? version === 0 : version !== 0
    const stored = transformed ? base128() : length
    if (tag === 'cmap') cmap = { offset, length }
    offset += stored
  }
  if (cmap === undefined) throw new Error('no cmap table')

  const data = brotliDecompressSync(woff2.subarray(at, at + compressedLength)).subarray(cmap.offset, cmap.offset + cmap.length)
  const lookups: ((codePoint: number) => number)[] = []
  for (let i = 0; i < data.readUInt16BE(2); i++) {
    const table = data.subarray(data.readUInt32BE(4 + i * 8 + 4))
    const format = table.readUInt16BE(0)
    if (format === 4) {
      const segments = table.readUInt16BE(6) / 2
      const ends = 14
      const starts = ends + segments * 2 + 2
      const deltas = starts + segments * 2
      const rangeOffsets = deltas + segments * 2
      lookups.push((codePoint) => {
        for (let s = 0; s < segments; s++) {
          const start = table.readUInt16BE(starts + s * 2)
          if (codePoint < start || codePoint > table.readUInt16BE(ends + s * 2)) continue
          const delta = table.readUInt16BE(deltas + s * 2)
          const rangeOffset = table.readUInt16BE(rangeOffsets + s * 2)
          if (rangeOffset === 0) return (codePoint + delta) & 0xffff
          const glyph = table.readUInt16BE(rangeOffsets + s * 2 + rangeOffset + (codePoint - start) * 2)
          return glyph === 0 ? 0 : (glyph + delta) & 0xffff
        }
        return 0
      })
    } else if (format === 12) {
      const groups = table.readUInt32BE(12)
      lookups.push((codePoint) => {
        for (let g = 0; g < groups; g++) {
          const [start, end, glyph] = [0, 4, 8].map((field) => table.readUInt32BE(16 + g * 12 + field))
          if (start <= codePoint && codePoint <= end) return glyph + (codePoint - start)
        }
        return 0
      })
    }
  }
  return (codePoint) => lookups.some((lookup) => lookup(codePoint) !== 0)
}
