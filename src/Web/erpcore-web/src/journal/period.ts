/**
 * The period of a journal (plan v3, Dövr): "all", one of four presets counted from today, or an interval the user types. Dates are
 * wire dates (`yyyy-MM-dd`) the server filters by, so no time zone and no `Intl` is involved; how a date looks is `formatDate`'s job.
 */
export type PeriodPreset = 'thisMonth' | 'lastMonth' | 'thisQuarter' | 'thisYear'

export type PeriodChoice =
  | { kind: 'all' }
  | { kind: 'preset'; preset: PeriodPreset }
  | { kind: 'range'; from: string; to: string }

export const ALL_TIME: PeriodChoice = { kind: 'all' }

export const THIS_MONTH: PeriodChoice = { kind: 'preset', preset: 'thisMonth' }

/** The inclusive bounds of a choice; `null` leaves that side open. */
export type PeriodRange = { from: string | null; to: string | null }

function pad(value: number): string {
  return String(value).padStart(2, '0')
}

function iso(year: number, month: number, day: number): string {
  return `${year}-${pad(month + 1)}-${pad(day)}`
}

function lastDay(year: number, month: number): number {
  return new Date(Date.UTC(year, month + 1, 0)).getUTCDate()
}

/** The first day of the quarter before the one `today` is in; `''` while `today` is not known. */
export function previousQuarterStart(today: string): string {
  if (!today) return ''
  // Quarters counted from year 0, so that the one before the first quarter is the last of the year before.
  const quarter = Number(today.slice(0, 4)) * 4 + Math.floor((Number(today.slice(5, 7)) - 1) / 3) - 1
  return iso(Math.floor(quarter / 4), (quarter % 4) * 3, 1)
}

/** `today` is the company's (`yyyy-MM-dd`); while it is not known a preset leaves both sides open. */
export function periodRange(choice: PeriodChoice, today: string): PeriodRange {
  if (choice.kind === 'preset' && !today) return { from: null, to: null }
  const year = Number(today.slice(0, 4))
  const month = Number(today.slice(5, 7)) - 1
  switch (choice.kind) {
    case 'all':
      return { from: null, to: null }
    case 'range':
      return { from: choice.from || null, to: choice.to || null }
    case 'preset':
      switch (choice.preset) {
        case 'thisMonth':
          return { from: iso(year, month, 1), to: iso(year, month, lastDay(year, month)) }
        case 'lastMonth': {
          const previous = new Date(Date.UTC(year, month - 1, 1))
          const y = previous.getUTCFullYear()
          const m = previous.getUTCMonth()
          return { from: iso(y, m, 1), to: iso(y, m, lastDay(y, m)) }
        }
        case 'thisQuarter': {
          const first = month - (month % 3)
          return { from: iso(year, first, 1), to: iso(year, first + 2, lastDay(year, first + 2)) }
        }
        case 'thisYear':
          return { from: iso(year, 0, 1), to: iso(year, 11, 31) }
      }
  }
}
