/**
 * The company's clock (GH #53): the zones the server offers (`CompanyTime.Zones`), each with its hours ahead of UTC. A table,
 * because UI code asks the browser for no date layout (ADR-0012); `zone.test.ts` holds it to the time zone database.
 */
const HOURS_AHEAD: Readonly<Record<string, readonly [winter: number, summer: number]>> = {
  'Asia/Baku': [4, 4],
  'Europe/Kyiv': [2, 3],
  'Europe/Warsaw': [1, 2],
  'Europe/Berlin': [1, 2],
  UTC: [0, 0],
}

export const ZONES: readonly string[] = Object.keys(HOURS_AHEAD)

const HOUR = 3_600_000

/** 01:00 UTC on the last Sunday of a month (0 is January): the moment Europe turns its clocks. */
function lastSunday(year: number, month: number): number {
  const lastDay = new Date(Date.UTC(year, month + 1, 0, 1))
  return lastDay.getTime() - lastDay.getUTCDay() * 24 * HOUR
}

/** The milliseconds the zone's clock is ahead of UTC at an instant; null without a zone, or for one not listed. */
function ahead(at: number, zone: string | undefined): number | null {
  const hours = zone === undefined ? undefined : HOURS_AHEAD[zone]
  if (!hours) return null
  const year = new Date(at).getUTCFullYear()
  const summer = at >= lastSunday(year, 2) && at < lastSunday(year, 9)
  return hours[summer ? 1 : 0] * HOUR
}

export type ClockTime = { year: number; month: number; day: number; hour: number; minute: number }

/** What the zone's clock reads at an instant; the browser's own clock without a zone. */
export function clockAt(when: Date, zone: string | undefined): ClockTime {
  const offset = ahead(when.getTime(), zone)
  if (offset === null) {
    return { year: when.getFullYear(), month: when.getMonth() + 1, day: when.getDate(), hour: when.getHours(), minute: when.getMinutes() }
  }
  const shifted = new Date(when.getTime() + offset)
  return {
    year: shifted.getUTCFullYear(),
    month: shifted.getUTCMonth() + 1,
    day: shifted.getUTCDate(),
    hour: shifted.getUTCHours(),
    minute: shifted.getUTCMinutes(),
  }
}

/** The instant the day `yyyy-MM-dd`, `after` days later, starts on the zone's clock; on the browser's without a zone. */
export function startOfDay(day: string, after: number, zone: string | undefined): string {
  const [year, month, date] = day.split('-').map(Number)
  const midnight = Date.UTC(year, month - 1, date + after)
  const offset = ahead(midnight, zone)
  if (offset === null) return new Date(year, month - 1, date + after).toISOString()
  // Read again at the first guess: midnight UTC and midnight on the clock may lie on two sides of a turn.
  return new Date(midnight - (ahead(midnight - offset, zone) ?? offset)).toISOString()
}
