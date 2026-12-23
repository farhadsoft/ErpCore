/** The rules inside a stylesheet's first `@media` block: a rule outside it must not satisfy a phone test. */
export function mediaBlock(css: string): string {
  const open = css.indexOf('{', css.indexOf('@media'))
  let depth = 0
  for (let at = open; at < css.length; at++) {
    if (css[at] === '{') depth++
    else if (css[at] === '}' && --depth === 0) return css.slice(open + 1, at)
  }
  throw new Error('No @media block')
}
