/**
 * Saves bytes the app already holds as a file in the browser's download folder: an object URL, a temporary `<a download>`, one click.
 * The URL is revoked on the next task, not at once, because some browsers start reading it only after the click returns.
 */
export function saveBlob(blob: Blob, fileName: string): void {
  const url = URL.createObjectURL(blob)
  const anchor = document.createElement('a')
  anchor.href = url
  anchor.download = fileName
  anchor.rel = 'noopener'
  anchor.hidden = true
  document.body.appendChild(anchor)
  try {
    anchor.click()
  } finally {
    anchor.remove()
    setTimeout(() => URL.revokeObjectURL(url), 0)
  }
}

/**
 * The file name in a `Content-Disposition` header: the server's `filename*` (RFC 5987), then its `filename`. Only the last path
 * segment of whatever the header says is kept, so a name can never point the save anywhere but the download folder.
 */
export function serverFileName(header: string | null): string | null {
  const named = header ? (extendedName(header) ?? plainName(header)) : null
  return (named && safeName(named)) || null
}

function extendedName(header: string): string | null {
  const match = /filename\*\s*=\s*[^']*'[^']*'([^;]+)/i.exec(header)
  if (!match) return null
  try {
    return decodeURIComponent(match[1].trim())
  } catch {
    return null
  }
}

function plainName(header: string): string | null {
  const match = /(?:^|;)\s*filename\s*=\s*(?:"([^"]*)"|([^;]*))/i.exec(header)
  return match ? (match[1] ?? match[2]).trim() : null
}

function safeName(name: string): string {
  const last = name.split(/[\\/]/).pop() ?? ''
  const printable = Array.from(last)
    .filter((character) => character.charCodeAt(0) >= 0x20 && character.charCodeAt(0) !== 0x7f)
    .join('')
    .trim()
  return printable === '.' || printable === '..' ? '' : printable
}
