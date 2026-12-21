# Fonts

Self-hosted WOFF2 files for Inter, the typeface of the UI redesign. The files are committed: no CDN and no npm font package.
`src/styles/fonts.css` declares them, and `src/styles/fonts.test.ts` checks every file against the table below.

| Family | Source | Licence |
|---|---|---|
| Inter (variable, weights 100 to 900) | npm `@fontsource-variable/inter` 5.3.2, `files/`, byte for byte | `OFL.txt` (Inter) |

It is split into latin, latin-ext and cyrillic files with the `unicode-range` values of the Fontsource CSS, so the browser fetches
only the subsets a page draws. Inter declares no Reserved Font Name. The OFL text here is the upstream one.

## Checksums

| File | Bytes | sha256 |
|---|---:|---|
| `inter-cyrillic-wght-normal.woff2` | 18780 | `1edcfd00add24ab7d3d5615c581ebcfcb05f18490679092d25ed39551dba086c` |
| `inter-latin-ext-wght-normal.woff2` | 85164 | `8bfb02595f5ea5b0869793008207c2b3cd9f8bebb4760c53f761c23c5d80b110` |
| `inter-latin-wght-normal.woff2` | 48368 | `7607354f1c7c3affaa83d5efbc70b35528d5f4a9d2976f5537c21a5ffc9caa90` |

Total: 152312 bytes.
