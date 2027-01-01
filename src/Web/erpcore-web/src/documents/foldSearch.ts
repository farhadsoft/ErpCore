/** Case alone: ı, İ, I and i are one letter, which the database and the browser do not do by themselves. */
export const foldCase = (text: string) => text.normalize('NFC').replace(/[ıİ]/g, 'i').toLowerCase()

const PLAIN: Record<string, string> = { ə: 'e', ş: 's', ç: 'c', ö: 'o', ü: 'u', ğ: 'g' }

/**
 * The text as a search compares it (decision 179): the letters of Azerbaijani read as their plain neighbours, so "sefeq" finds
 * "Şəfəq". The same pairs as `LikePattern` on the server.
 */
export const foldSearch = (text: string) => foldCase(text).replace(/[əşçöüğ]/g, (letter) => PLAIN[letter])

/**
 * Whether the text holds every typed word, in any order: "sement 50" finds "Sement M400 50 kq" (decision 221). The same rule
 * as the server's `LikePattern.SearchWords`.
 */
export const matchesSearch = (text: string, typed: string) => {
  const folded = foldSearch(text)
  return foldSearch(typed)
    .split(/\s+/)
    .every((word) => folded.includes(word))
}

/**
 * Of several typed words, the first row that holds them as typed; nothing for one word. The search takes words in any order
 * (ERPCO-1020), so "boya 1" also finds "Boya ağ 10 l": listed first, it must not take Enter from "Boya 1 l".
 */
export function phraseMatch<Row extends { label: string; cells: string[] }>(rows: Row[], typed: string): Row | undefined {
  const wanted = foldSearch(typed).trim()
  if (!/\s/.test(wanted)) return undefined
  return rows.find((row) => [row.label, ...row.cells].some((text) => foldSearch(text).includes(wanted)))
}
