#!/usr/bin/env bash
# release-tag-check.sh — a release tag names the version the project file names.
#
#   scripts/release-tag-check.sh <tag>
#
# The tag v<major>.<minor>.<patch> (a "-suffix" marks a prerelease) must carry the three numbers
# of <Version> in src/Csf.Cli/Csf.Cli.csproj; a suffix on either side does not count. A build
# from source calls itself that <Version> (0.3.0-dev between two releases), a released binary
# calls itself the tag, and csf_required_version in a repository's .editorconfig compares
# major and minor: a tag with other numbers than the source would publish binaries that pass a
# pin a build of the very same commit fails, or the other way round.
#
# Exit 0 when they agree, 1 when they do not (the message says what to move), 2 when the tag is
# no version tag or the project file names no version. Run from the top of the checkout.
set -euo pipefail

project=src/Csf.Cli/Csf.Cli.csproj
tag=${1:?usage: scripts/release-tag-check.sh <tag>}

if [[ ! $tag =~ ^v([0-9]+\.[0-9]+\.[0-9]+)(-[0-9A-Za-z.-]+)?$ ]]; then
  echo "release-tag-check: $tag is not v<major>.<minor>.<patch> or v<major>.<minor>.<patch>-<suffix>" >&2
  exit 2
fi
tagged=${BASH_REMATCH[1]}

version=
[ ! -f "$project" ] || version=$(sed -n 's:.*<Version>\(.*\)</Version>.*:\1:p' "$project" | head -n 1)
if [ -z "$version" ]; then
  echo "release-tag-check: no <Version> in $project" >&2
  exit 2
fi

if [ "$tagged" = "${version%%-*}" ]; then
  echo "release-tag-check: $tag is the version in $project ($version)"
  exit 0
fi
echo "release-tag-check: the tag says $tagged and $project says $version." >&2
echo "release-tag-check: tag v${version%%-*} instead, or move <Version> to $tagged-dev in a pull request first." >&2
exit 1
