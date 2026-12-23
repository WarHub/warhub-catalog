#!/usr/bin/env bash
# Puts downloaded acquisition artifacts into one directory each: <dir>/acquire-data-*/.
#
# actions/download-artifact extracts a pattern's only match straight into its `path`, and gives each
# match a directory of its own only when there are two or more. This moves a lone artifact's files
# (evidence/, health-<group>.yaml) into <dir>/acquire-data-<group>/, so later steps see one layout.
# Anything else directly under <dir> is an error: the steps that follow would skip it without a word.
set -euo pipefail
shopt -s nullglob dotglob

dir="${1:?usage: normalize-acquire-artifacts.sh <artifacts dir>}"
[ -d "$dir" ] || { echo "No artifacts this run."; exit 0; }

loose=()
for entry in "$dir"/*; do
  case "$(basename "$entry")" in
    acquire-data-*) [ -d "$entry" ] || loose+=("$entry") ;;
    *) loose+=("$entry") ;;
  esac
done
[ "${#loose[@]}" -gt 0 ] || { echo "Every artifact has its own directory."; exit 0; }

group="unknown"
for entry in "${loose[@]}"; do
  name="$(basename "$entry")"
  case "$name" in
    evidence) ;;
    health-*.yaml) group="${name#health-}"; group="${group%.yaml}" ;;
    *)
      echo "::error::Unexpected '$name' in $dir: not an acquire-data-* directory, nor part of a single artifact. Its contents would be dropped."
      exit 1
      ;;
  esac
done

target="$dir/acquire-data-$group"
if [ -e "$target" ]; then
  echo "::error::$dir holds both loose files and $target; refusing to merge them."
  exit 1
fi
mkdir "$target"
mv -- "${loose[@]}" "$target/"
echo "Moved a lone artifact into $target."
