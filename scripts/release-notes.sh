#!/usr/bin/env bash
# release-notes.sh — the notes of a release, made from the history.
#
#   scripts/release-notes.sh [<tag or commit>]        (default: HEAD)
#
# Writes Markdown to standard output:
#   1. One line that says whether csf formats differently than the release before. It does when
#      an expected result of the golden cases (test/Csf.GoldenTests/Cases/*/expected.cs) that
#      the release before had is another one now: what csf writes for input its tests pin has
#      changed, and a repository formatted by the release before may no longer pass
#      `csf --check`. The line then ends "Format the repository once after updating."
#   2. The titles of the pull requests merged since the release before, oldest first: every
#      commit on main's own line whose subject reads
#      "Merge pull request '<title>' (#<number>) from <branch> into <branch>", or
#      "<title> (#<number>)", which is what a squashed pull request leaves. A pull request
#      merged by rebase leaves no such line and is not listed.
#   3. How to install this version, and how a repository pins it.
#
# The release before is the nearest tag v<number>... that the commit descends from. A tag with
# a "-suffix" is a prerelease: the notes of a release go back to the release before it, past
# its own prereleases; the notes of a prerelease go back to the nearest tag of either kind.
#
# Given a commit that is no v<number>... tag (a rehearsal), the notes are those a tag of the
# version in src/Csf.Cli/Csf.Cli.csproj on that commit would get, and their first line says so.
#
# Needs the whole history and the tags: exit 2 in a shallow clone, or when the commit or its
# project file is not there. Run from the top of the checkout.
set -euo pipefail

fail() { echo "release-notes: $*" >&2; exit 2; }

ref=${1:-HEAD}
project=src/Csf.Cli/Csf.Cli.csproj
cases=test/Csf.GoldenTests/Cases

git rev-parse --verify --quiet "$ref^{commit}" > /dev/null || fail "$ref is not a commit in this checkout"
[ "$(git rev-parse --is-shallow-repository)" = false ] \
  || fail "this is a shallow clone: fetch the whole history and the tags first"

rehearsal=
case "$ref" in
  v[0-9]*) tag=$ref ;;
  *)
    git cat-file -e "$ref:$project" 2> /dev/null || fail "no $project at $ref"
    version=$(git show "$ref:$project" | sed -n 's:.*<Version>\(.*\)</Version>.*:\1:p' | head -n 1)
    [ -n "$version" ] || fail "no <Version> in $project at $ref"
    tag=v${version%%-*}
    rehearsal=1
    ;;
esac
[[ $tag =~ ^v[0-9]+\.[0-9]+\.[0-9]+(-[0-9A-Za-z.-]+)?$ ]] \
  || fail "$tag is not v<major>.<minor>.<patch> or v<major>.<minor>.<patch>-<suffix>"
# 0.3.0-rc1 is the release's name, 0.3.0 its number, 0.3 what a repository pins.
name=${tag#v}
number=${name%%-*}
major_minor=${number%.*}

# A release looks past the prereleases; a prerelease takes the nearest tag.
skip=()
case "$tag" in
  *-*) ;;
  *) skip=(--exclude 'v*-*') ;;
esac
previous=$(git describe --tags --abbrev=0 --match 'v[0-9]*' ${skip[@]+"${skip[@]}"} "$ref^" 2> /dev/null || true)

range=$ref
[ -z "$previous" ] || range=$previous..$ref
# A "<" would start an HTML tag in Markdown and take the words after it out of the page.
titles=$(git log --first-parent --reverse --format=%s "$range" \
  | sed -n -e "s/^Merge pull request '\(.*\)' (#[0-9][0-9]*) from .* into .*\$/\1/p" -e t \
      -e 's/^\(.*\) (#[0-9][0-9]*)$/\1/p' \
  | sed -e 's/</\\</g' -e 's/^/- /')

if [ -n "$rehearsal" ]; then
  echo "_Not a release: the notes a tag $tag on commit $(git rev-parse --short "$ref") would get._"
  echo
fi

if [ -z "$previous" ]; then
  echo "The first release."
  echo
  echo "## Changes"
else
  had=$(git ls-tree -r --name-only "$previous" -- "$cases" | grep -c '/expected\.cs$' || true)
  changed=$(git diff --no-renames --name-only --diff-filter=M "$previous" "$ref" -- "$cases/*/expected.cs" | grep -c . || true)
  if [ "$changed" -eq 1 ]; then
    echo "**csf $name formats differently than $previous**: 1 of the $had results its tests pinned then is another now. Format the repository once after updating."
  elif [ "$changed" -gt 1 ]; then
    echo "**csf $name formats differently than $previous**: $changed of the $had results its tests pinned then are others now. Format the repository once after updating."
  else
    echo "csf $name formats as $previous did, as far as its tests pin it: none of the $had results pinned then has changed."
  fi
  echo
  echo "## Changes since $previous"
fi
echo
if [ -n "$titles" ]; then
  printf '%s\n' "$titles"
else
  echo "No pull request was merged."
fi
echo
echo "## Install and pin"
echo
printf '%s\n' "Install this version with \`scripts/install.sh --version $tag\` (Linux, macOS) or \`.\\scripts\\install.ps1 -Version $tag\` (Windows)."
echo
printf '%s\n' "A repository whose root \`.editorconfig\` holds \`csf_required_version = $major_minor\` is formatted by csf $major_minor only: another version stops with exit code 3 and names the install line (0.2.0 and earlier do not know the key and format anyway). A csf built from source before the release calls itself $number-dev and satisfies the same pin."
