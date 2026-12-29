/** Case alone: ı, İ, I and i are one letter, which the database and the browser do not do by themselves. */
export const foldCase = (text: string) => text.normalize('NFC').replace(/[ıİ]/g, 'i').toLowerCase()

const PLAIN: Record<string, string> = { ə: 'e', ş: 's', ç: 'c', ö: 'o', ü: 'u', ğ: 'g' }

/**
 * The text as a search compares it (decision 179): the letters of Azerbaijani read as their plain neighbours, so "sefeq" finds
 * "Şəfəq". The same pairs as `LikePattern` on the server.
 */
export const foldSearch = (text: string) => foldCase(text).replace(/[əşçöüğ]/g, (letter) => PLAIN[letter])
