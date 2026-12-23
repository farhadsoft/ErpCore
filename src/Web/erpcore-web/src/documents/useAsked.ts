import { useState } from 'react'

/**
 * What a press found wrong is said only while it is still wrong (GH #881): the sentence shrinks as fields are filled and goes
 * with the last one. It never names anything the press did not, so a line added afterwards is not complained about.
 *
 * `now` is what is wrong on this render, each entry under an id that survives editing (a line's key, not its number).
 */
export function useAsked<T extends { id: string }>(now: readonly T[]) {
  const [asked, setAsked] = useState<ReadonlySet<string>>(() => new Set())
  return {
    left: now.filter((entry) => asked.has(entry.id)),
    /** Says all that is wrong; true when nothing is. */
    ask(): boolean {
      setAsked(new Set(now.map((entry) => entry.id)))
      return now.length === 0
    },
  }
}
