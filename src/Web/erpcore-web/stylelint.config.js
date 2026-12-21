/** Stylelint for the product rules the design system states: no `text-transform: uppercase` (Azerbaijani i/İ casing), and no colour
 *  literal outside the Calm Ledger token table (`src/styles/tokens.css`): hex and the rgb()/hsl() functions are banned everywhere else,
 *  so a dark theme cannot be broken by one hard-coded colour. */
export default {
  rules: {
    'declaration-property-value-disallowed-list': {
      'text-transform': ['uppercase'],
    },
    'color-no-hex': true,
    'function-disallowed-list': ['rgb', 'rgba', 'hsl', 'hsla'],
  },
  overrides: [
    {
      files: ['src/styles/tokens.css'],
      rules: {
        'color-no-hex': null,
        'function-disallowed-list': null,
      },
    },
  ],
}
