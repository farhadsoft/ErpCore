import js from '@eslint/js'
import formatjs from 'eslint-plugin-formatjs'
import globals from 'globals'
import reactHooks from 'eslint-plugin-react-hooks'
import tseslint from 'typescript-eslint'

export default tseslint.config(
  { ignores: ['dist'] },
  {
    files: ['**/*.{ts,tsx}'],
    extends: [js.configs.recommended, tseslint.configs.recommended, reactHooks.configs.flat.recommended],
    languageOptions: { globals: globals.browser },
    plugins: { formatjs },
    rules: {
      // The ratchet: a literal in JSX is a warning now, an error once the screens are migrated.
      'formatjs/no-literal-string-in-jsx': 'warn',
    },
  },
)
