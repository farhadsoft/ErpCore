/**
 * The text as a search compares it: ı, İ and I fold to i before the case is dropped, as the record lists fold on the
 * server, so qızıl finds QIZIL and İlkin finds ILKIN.
 */
export const foldSearch = (text: string) => text.replace(/[ıİI]/g, 'i').toLowerCase()
