import { useCallback, useEffect, useLayoutEffect, useState } from 'react'
import { flushSync } from 'react-dom'
import { useWindowState } from '../components/windowContext'

/** Whether the names a sheet needs are there. */
export type PaperState = 'loading' | 'ready' | 'failed'

export type PrintJob = {
  /** The moment the sheet is printed at while it must be in the page, otherwise null. */
  printedAt: Date | null
  /** Prints now, or as soon as the names are there; after a failed read it reads them again first. */
  print: () => void
  state: PaperState
  /** Asked for, and waiting for the names. */
  waiting: boolean
  /** Asked for, and not printed: the names could not be read. */
  refused: boolean
}

/** Ctrl+P or Cmd+P, on a keyboard whose letters are not Latin too. */
const isPrintKey = (event: KeyboardEvent) =>
  (event.ctrlKey || event.metaKey) &&
  !event.altKey &&
  !event.shiftKey &&
  (event.key.toLowerCase() === 'p' || (event.code === 'KeyP' && !/^[a-z]$/i.test(event.key)))

/**
 * A document's own paper sheet (decision 185). It is there for the button and for the browser's own print (Ctrl+P) alike, so
 * paper never gets a picture of the screen, nor a sheet with dashes where the names are still being read.
 */
export function usePrintSheet({
  enabled = true,
  state = 'ready',
  readAgain,
  atOnce = false,
}: {
  enabled?: boolean
  state?: PaperState
  readAgain?: () => void
  /** The sheet was asked for by opening it: it prints as soon as it is ready. Refused, it leaves Ctrl+P to the page behind it. */
  atOnce?: boolean
} = {}): PrintJob {
  const { shown } = useWindowState()
  const [printedAt, setPrintedAt] = useState<Date | null>(null)
  const [waiting, setWaiting] = useState(atOnce)
  const [refused, setRefused] = useState(false)
  // The sheet must be in the page before the browser draws it.
  const draw = useCallback(() => flushSync(() => setPrintedAt(new Date())), [])
  const active = enabled && shown && !(atOnce && refused)

  const print = () => {
    setRefused(false)
    if (state === 'ready') {
      draw()
      window.print()
      return
    }
    if (state === 'failed') readAgain?.()
    setWaiting(true)
  }

  // Every open window stays mounted: only the one that is shown is what the person prints.
  // In the same commit that shows the document, so no print can come between the two.
  useLayoutEffect(() => {
    if (!active) return
    window.addEventListener('beforeprint', draw)
    return () => window.removeEventListener('beforeprint', draw)
  }, [active, draw])

  // The browser does not wait once it prints, so before the names are there its own key is ours.
  useLayoutEffect(() => {
    if (!active || state === 'ready') return
    const onKey = (event: KeyboardEvent) => {
      if (!isPrintKey(event)) return
      event.preventDefault()
      if (!event.repeat) print()
    }
    window.addEventListener('keydown', onKey)
    return () => window.removeEventListener('keydown', onKey)
  })

  // What was asked for ends when the names are there or cannot be read. In a timer: a sheet cannot be drawn inside an effect.
  useEffect(() => {
    if (!waiting || (active && state === 'loading')) return
    const timer = setTimeout(() => {
      setWaiting(false)
      // Gone to another window meanwhile: a print that starts there would surprise.
      if (!active) return
      if (state === 'failed') {
        setRefused(true)
        return
      }
      draw()
      window.print()
    })
    return () => clearTimeout(timer)
  }, [waiting, active, state, draw])

  // Left in the page after printing, the sheet would be what any later print gives, from a hidden window too.
  useEffect(() => {
    const clear = () => setPrintedAt(null)
    window.addEventListener('afterprint', clear)
    return () => window.removeEventListener('afterprint', clear)
  }, [])

  return { printedAt, print, state, waiting, refused: refused && state !== 'ready' }
}
