#!/usr/bin/env bash
# A page under docs/user/en/ links no picture outside docs/user/img/en/: the English guide shows the English app.
#
# A page that still waits for its English pictures is named in docs/user/en-pictures-pending.txt. It gets a warning, not
# an error, so main stays green while the pictures arrive in parts. A listed page with nothing left to wait for is an
# error: remove its line, or it could slip back unseen. When every line is gone, delete the file.
#
#   scripts/check-docs-en-pictures.sh [<repository root>]
set -euo pipefail

cd "${1:-$(dirname "$0")/..}"
pages=docs/user/en
list=docs/user/en-pictures-pending.txt
[[ -d "$pages" ]] || { echo "::error::$pages is missing"; exit 1; }

pending=''
if [[ -f "$list" ]]; then pending="$(sed -e 's/#.*//' -e 's/[[:space:]]//g' -e '/^$/d' "$list")"; fi

# Every picture a page links: ![..](path), src="path" and [ref]: path. In awk: macOS grep is very slow on long lines.
pictures() {
  awk '
    function emit(link) {
      sub(/^[ \t]*</, "", link); sub(/^[ \t]+/, "", link); sub(/[ \t>?#].*$/, "", link); sub(/^\.\//, "", link)
      if (tolower(link) ~ /\.(png|jpe?g|gif|svg|webp|avif)$/) print link
    }
    {
      if (match($0, /^[ \t]*\[[^]]+\]:/)) emit(substr($0, RLENGTH + 1))
      rest = $0
      while (match(rest, /(\]\(|src=")[^)"]*/)) {
        link = substr(rest, RSTART, RLENGTH); sub(/^(\]\(|src=")/, "", link); emit(link)
        rest = substr(rest, RSTART + RLENGTH)
      }
    }' "$1"
}

failed=0
waiting=0
while IFS= read -r page; do
  outside=''
  while IFS= read -r link; do
    [[ -z "$link" ]] && continue
    if [[ "$link" != ../img/en/* || "${link#../img/en/}" == *..* ]]; then outside+="$link"$'\n'; fi
  done < <(pictures "$page")

  if grep -qxF -- "${page#"$pages"/}" <<<"$pending"; then
    if [[ -n "$outside" ]]; then
      count="$(printf '%s' "$outside" | wc -l | tr -d ' ')"
      echo "::warning file=$page::$count picture link(s) still wait for an English picture"
      waiting=$((waiting + count))
    else
      echo "::error file=$page::this page links no picture outside img/en/: remove its line from $list"
      failed=1
    fi
  elif [[ -n "$outside" ]]; then
    while IFS= read -r link; do
      [[ -z "$link" ]] && continue
      echo "::error file=$page::$link is outside docs/user/img/en/"
      failed=1
    done <<<"$outside"
  fi
done < <(find "$pages" -name '*.md' | sort)

while IFS= read -r name; do
  [[ -z "$name" || -f "$pages/$name" ]] && continue
  echo "::error file=$list::$name is not a page under $pages/"
  failed=1
done <<<"$pending"

echo "Checked the pictures of $pages/; $waiting link(s) still waiting."
exit "$failed"
