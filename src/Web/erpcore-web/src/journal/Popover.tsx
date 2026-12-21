import { useEffect, useId, useRef, useState, type ReactNode } from 'react'

/**
 * A toolbar button that opens a small panel below it (the journal's Dövr and Filtr). The panel is a labelled dialog that closes on
 * Escape or a click outside, and gives the focus back to its button.
 */
export function Popover({
  label,
  dialogLabel,
  children,
}: {
  label: ReactNode
  dialogLabel: string
  children: ReactNode
}) {
  const [open, setOpen] = useState(false)
  const root = useRef<HTMLDivElement>(null)
  const button = useRef<HTMLButtonElement>(null)
  const panelId = useId()

  useEffect(() => {
    if (!open) return
    function outside(event: MouseEvent) {
      if (root.current && !root.current.contains(event.target as Node)) setOpen(false)
    }
    document.addEventListener('mousedown', outside)
    return () => document.removeEventListener('mousedown', outside)
  }, [open])

  return (
    <div
      className="popover"
      ref={root}
      onKeyDown={(event) => {
        if (event.key === 'Escape' && open) {
          setOpen(false)
          button.current?.focus()
        }
      }}
    >
      <button
        type="button"
        ref={button}
        className="journal-button"
        aria-haspopup="dialog"
        aria-expanded={open}
        aria-controls={open ? panelId : undefined}
        onClick={() => setOpen(!open)}
      >
        {label}
      </button>
      {open && (
        <div id={panelId} role="dialog" aria-label={dialogLabel} className="popover-panel">
          {children}
        </div>
      )}
    </div>
  )
}
