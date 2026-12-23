import { useCallback, useImperativeHandle, useRef, useState, type ComponentPropsWithoutRef, type Ref } from 'react'

/** The off buttons of a bar: one sentence for each reason, with the names of the buttons it stops. */
function linesOf(bar: HTMLElement): string[] {
  const names = new Map<string, string[]>()
  for (const button of bar.querySelectorAll<HTMLElement>('button[data-off-reason]')) {
    const reason = button.dataset.offReason ?? ''
    // The name as printed, without the key and the menu's arrow; an icon button prints none and is named by its label.
    const name =
      Array.from(button.childNodes, (node) => (node.nodeName === 'KBD' ? '' : node.textContent))
        .join('')
        .replace('▾', '')
        .trim() || (button.getAttribute('aria-label') ?? '')
    names.set(reason, [...(names.get(reason) ?? []), name])
  }
  return Array.from(names, ([reason, list]) => `${reason.replace(/\.$/, '')}: ${list.join(', ')}.`)
}

/** Reads the off buttons inside the element the ref is given to, and reads them again as they change. */
export function useOffLines() {
  const element = useRef<HTMLDivElement | null>(null)
  const [lines, setLines] = useState<string[]>([])
  const watch = useCallback((node: HTMLDivElement | null) => {
    element.current = node
    if (!node) {
      setLines((previous) => (previous.length ? [] : previous))
      return
    }
    const read = () => {
      const next = linesOf(node)
      setLines((previous) => (previous.join('\n') === next.join('\n') ? previous : next))
    }
    read()
    const observer = new MutationObserver(read)
    observer.observe(node, {
      subtree: true,
      childList: true,
      characterData: true,
      attributes: true,
      attributeFilter: ['data-off-reason'],
    })
    return () => observer.disconnect()
  }, [])
  // A list, not an object: what is read from an object that holds a ref is taken for a ref.
  return [watch, lines, element] as const
}

/** The line that says why, for a screen that puts it apart from its buttons. */
export function OffLines({ lines }: { lines: string[] }) {
  return (
    <p className="off-reasons">
      {lines.map((line) => (
        <span key={line}>
          <span className="off-mark" aria-hidden="true" />
          {line}
        </span>
      ))}
    </p>
  )
}

type OffToolbarProps = ComponentPropsWithoutRef<'div'> & {
  ref?: Ref<HTMLDivElement>
  /** While the app is busy nothing is said. */
  busy?: boolean
  /** Hold the line's place while nothing is off, so nothing jumps when a row is picked or a draft is edited. */
  keepPlace?: boolean
}

/**
 * A toolbar with the line under it that says why its buttons are off (GH #820). The line is read from the buttons actually
 * drawn, so it never names one the member's rights hide.
 */
export function OffToolbar({ ref, busy = false, keepPlace = true, children, ...bar }: OffToolbarProps) {
  const [watch, lines, element] = useOffLines()
  useImperativeHandle(ref, () => element.current!, [])

  return (
    <>
      <div {...bar} ref={watch}>
        {children}
      </div>
      {(keepPlace || lines.length > 0) && <OffLines lines={busy ? [] : lines} />}
    </>
  )
}
