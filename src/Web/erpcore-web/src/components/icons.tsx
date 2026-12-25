/*
 * The shell's line icons (ADR-0013): a 20 px box, a 1.5 px stroke in the current text colour, square caps. Inline SVG needs
 * no namespace attribute, and none is written: the app ships no external URL.
 */
import type { ReactNode } from 'react'

/** The up-and-down chevron of a control that opens a list. */
export function ChevronUpDown() {
  return (
    <svg className="ico" viewBox="0 0 20 20" aria-hidden="true" focusable="false">
      <path d="M6 8l4-4 4 4M6 12l4 4 4-4" />
    </svg>
  )
}

/**
 * Logo 2.2 "Əlfəcin" for the dark header: the mark, its bookmark and the wordmark, as the approved screen designs draw it. It is
 * decoration here; the button around it carries the name.
 */
export function BrandLogo() {
  return (
    <svg className="brand-logo" viewBox="3 3.67 255.94 64" aria-hidden="true" focusable="false">
      <path className="brand-ink" d="M8 17l20 5v34L8 51zM32 22l20-6.67v8L32 30zM32 48l20-6.67v8L32 56z" />
      <path className="brand-bookmark" d="M32 35l30-10-5 5.67 5 2.33-30 10z" />
      <path className="brand-ink" d="M91.47 51.54H112.18V46.75H97.16V37.89H110.99V33.16H97.16V24.59H112.09V19.8H91.47ZM117.2 51.54H122.74V37.52C122.74 34.5 125.02 32.37 128.11 32.37C129.09 32.37 130.26 32.52 130.73 32.64V27.55C130.19 27.47 129.32 27.4 128.7 27.4C125.98 27.4 123.67 28.96 122.82 31.71H122.57V27.72H117.2ZM134.51 60.45H140.05V47.77H140.28C141.14 49.5 142.99 51.97 147.08 51.97C152.73 51.97 156.92 47.5 156.92 39.68C156.92 31.75 152.6 27.42 147.1 27.42C142.86 27.42 141.11 29.98 140.28 31.66H139.92V27.72H134.51ZM145.59 47.41C141.97 47.41 139.94 44.3 139.94 39.65C139.94 35.01 141.92 31.98 145.59 31.98C149.34 31.98 151.24 35.22 151.24 39.65C151.24 44.13 149.3 47.41 145.59 47.41ZM175.09 51.97C182.59 51.97 187.62 47.05 188.49 40.98H182.74C182.01 44.73 178.95 46.88 175.15 46.88C170 46.88 166.27 42.98 166.27 35.69C166.27 28.49 169.97 24.46 175.17 24.46C178.97 24.46 182.03 26.61 182.74 30.36H188.47C187.47 23.42 182.06 19.37 175.09 19.37C166.8 19.37 160.56 25.42 160.56 35.69C160.56 45.92 166.74 51.97 175.09 51.97ZM203.35 52.03C210.3 52.03 214.75 47.09 214.75 39.76C214.75 32.35 210.3 27.42 203.35 27.42C196.41 27.42 191.97 32.35 191.97 39.76C191.97 47.09 196.41 52.03 203.35 52.03ZM203.35 47.54C199.5 47.54 197.62 44.09 197.62 39.74C197.62 35.35 199.5 31.92 203.35 31.92C207.23 31.92 209.13 35.35 209.13 39.74C209.13 44.09 207.23 47.54 203.35 47.54ZM219.15 51.54H224.69V37.52C224.69 34.5 226.97 32.37 230.06 32.37C231.04 32.37 232.21 32.52 232.68 32.64V27.55C232.15 27.47 231.28 27.4 230.66 27.4C227.93 27.4 225.63 28.96 224.78 31.71H224.52V27.72H219.15ZM245.6 52.03C250.91 52.03 254.62 49.5 255.77 45.64L250.68 44.6C249.93 46.62 248.1 47.69 245.67 47.69C242.11 47.69 239.7 45.43 239.55 41.19H256.13V39.44C256.13 31.09 251.06 27.42 245.24 27.42C238.42 27.42 234.04 32.45 234.04 39.78C234.04 47.24 238.42 52.03 245.6 52.03ZM239.58 37.42C239.83 34.24 241.88 31.77 245.26 31.77C248.57 31.77 250.42 34.01 250.74 37.42Z" />
    </svg>
  )
}

/** The pager's previous page. */
export function ChevronLeft() {
  return (
    <svg className="ico" viewBox="0 0 20 20" aria-hidden="true" focusable="false">
      <path d="M12 5l-5 5 5 5" />
    </svg>
  )
}

/** The pager's next page. */
export function ChevronRight() {
  return (
    <svg className="ico" viewBox="0 0 20 20" aria-hidden="true" focusable="false">
      <path d="M8 5l5 5-5 5" />
    </svg>
  )
}

/** The cross that closes an open window. */
export function Close() {
  return (
    <svg className="ico" viewBox="0 0 20 20" aria-hidden="true" focusable="false">
      <path d="M5 5l10 10M15 5L5 15" />
    </svg>
  )
}

/** The round mark of a confirm dialog: "?" for a question, "!" for a warning. */
export function DialogMark({ warning }: { warning?: boolean }) {
  return (
    <svg className="dialog-mark" viewBox="0 0 32 32" aria-hidden="true" focusable="false">
      <circle cx="16" cy="16" r="16" />
      <path d={warning ? 'M16 8.5v10' : 'M12.2 12.6c.3-2 1.8-3.2 3.9-3.2 2.2 0 3.8 1.3 3.8 3.3 0 2.6-3.4 2.7-3.7 5.5'} />
      <path d="M16.1 22.6v.1" />
    </svg>
  )
}

/** The six sections on Home, as the approved design draws them. */
const SECTION_PATHS: Record<string, ReactNode> = {
  sales: (
    <>
      <path d="M3 9.2V3.5h5.7l6.8 6.8-5.7 5.7z" />
      <circle cx="6.4" cy="6.9" r="1.1" />
    </>
  ),
  purchases: (
    <>
      <path d="M2.5 4h2l1.8 8h7.4l1.6-5.6H6" />
      <circle cx="7.2" cy="14.6" r="1.1" />
      <circle cx="12.8" cy="14.6" r="1.1" />
    </>
  ),
  warehouse: <path d="M2.5 7.2L9 3.2l6.5 4v7.6h-13zM6.5 14.8v-4.6h5v4.6" />,
  cash: (
    <>
      <rect x="2.5" y="5" width="13" height="8.5" rx="1.2" />
      <circle cx="9" cy="9.25" r="2" />
    </>
  ),
  reports: <path d="M3 15V3M3 15h12.5M6.5 12.2V9M9.8 12.2V5.8M13.1 12.2V7.6" />,
  settings: (
    <>
      <path d="M3 5.5h12M3 12.5h12" />
      <circle cx="6.5" cy="5.5" r="1.8" />
      <circle cx="11.5" cy="12.5" r="1.8" />
    </>
  ),
}

export function SectionIcon({ id }: { id: string }) {
  return (
    <svg className="ico section-ico" viewBox="0 0 18 18" aria-hidden="true" focusable="false">
      {SECTION_PATHS[id]}
    </svg>
  )
}

/** A new group. */
export function PlusIcon() {
  return (
    <svg className="ico" viewBox="0 0 20 20" aria-hidden="true" focusable="false">
      <path d="M10 4v12M4 10h12" />
    </svg>
  )
}

/** Rename. */
export function PencilIcon() {
  return (
    <svg className="ico" viewBox="0 0 20 20" aria-hidden="true" focusable="false">
      <path d="M4 16l1-4 8-8 3 3-8 8-4 1zM11 6l3 3" />
    </svg>
  )
}

/** Move elsewhere. */
export function MoveIcon() {
  return (
    <svg className="ico" viewBox="0 0 20 20" aria-hidden="true" focusable="false">
      <path d="M4 10h12M11 5l5 5-5 5" />
    </svg>
  )
}

/** Delete. */
export function TrashIcon() {
  return (
    <svg className="ico" viewBox="0 0 20 20" aria-hidden="true" focusable="false">
      <path d="M4 6h12M8 6V4h4v2M6 6l1 10h6l1-10" />
    </svg>
  )
}

/** The primary one. */
export function CheckIcon() {
  return (
    <svg className="ico" viewBox="0 0 20 20" aria-hidden="true" focusable="false">
      <path d="M4 10.5l4 4 8-9" />
    </svg>
  )
}

/** Something needs attention. */
export function WarningIcon() {
  return (
    <svg className="ico" viewBox="0 0 20 20" aria-hidden="true" focusable="false">
      <path d="M10 3l8 14H2zM10 8v4M10 14v1" />
    </svg>
  )
}

/** A file brought in. */
export function UploadIcon() {
  return (
    <svg className="ico" viewBox="0 0 20 20" aria-hidden="true" focusable="false">
      <path d="M10 13V3M6 7l4-4 4 4M3 13v4h14v-4" />
    </svg>
  )
}

export function FileIcon() {
  return (
    <svg className="ico" viewBox="0 0 20 20" aria-hidden="true" focusable="false">
      <path d="M5 2h7l4 4v12H5zM12 2v4h4M8 10h5M8 13h5" />
    </svg>
  )
}

/** Left as it is. */
export function SkipIcon() {
  return (
    <svg className="ico" viewBox="0 0 20 20" aria-hidden="true" focusable="false">
      <path d="M4 10h12" />
    </svg>
  )
}

/** The phone's menu button. */
export function MenuIcon() {
  return (
    <svg className="ico" viewBox="0 0 20 20" aria-hidden="true" focusable="false">
      <path d="M3 5h14M3 10h14M3 15h14" />
    </svg>
  )
}

/** An open section of the phone menu. */
export function ChevronDown() {
  return (
    <svg className="ico" viewBox="0 0 20 20" aria-hidden="true" focusable="false">
      <path d="M6 8l4 4 4-4" />
    </svg>
  )
}
