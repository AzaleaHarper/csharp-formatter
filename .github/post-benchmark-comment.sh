#!/usr/bin/env bash
#
# Posts the BenchmarkDotNet GitHub-markdown results as a comment on the PR that
# triggered the workflow run. Idempotent: a hidden HTML marker
# (<!-- csf-benchmark-results -->) identifies a previous benchmark comment, and
# if one exists it is PATCHed in place rather than stacking a new comment on
# every push.
#
# Informational only — every failure path exits 0 so a missing token, an API
# hiccup, or a down Gitea instance can never fail the build. The workflow step
# is `continue-on-error: true` as well (belt and braces).
#
# Required environment:
#   GITEA_SERVER  - base server URL,        e.g. https://gitea.example.com
#   GITEA_REPO    - owner/name,             e.g. azalea/csharp-formatter
#   GITEA_PR      - pull-request number,    e.g. 95
#   GITEA_TOKEN   - API token (workflow secret; must be configured in the repo)
#
set -euo pipefail

MARKER="<!-- csf-benchmark-results -->"

if [ -z "${GITEA_TOKEN:-}" ]; then
  echo "GITEA_TOKEN is not set — skipping PR comment (configure the secret in the repo)."
  exit 0
fi
if [ -z "${GITEA_SERVER:-}" ] || [ -z "${GITEA_REPO:-}" ] || [ -z "${GITEA_PR:-}" ]; then
  echo "Missing GITEA_SERVER / GITEA_REPO / GITEA_PR — skipping PR comment."
  exit 0
fi

# Assemble the comment body: heading + hidden marker + every github-markdown report.
body_file="$(mktemp)"
{
  printf '## ⏱ Benchmark results\n'
  printf '%s\n\n' "$MARKER"
  printf '_ShortRun config — informational only, not a merge gate._\n\n'
  printf 'Columns: Mean / StdDev / StdErr / Median / Min / Max / P80 / P95 / Allocated.\n\n'

  reports=$(find BenchmarkDotNet.Artifacts/results -name '*-report-github.md' 2>/dev/null || true)
  if [ -z "$reports" ]; then
    printf '_No benchmark reports were produced._\n'
  else
    for report in $reports; do
      printf '### %s\n\n' "$(basename "$report")"
      cat "$report"
      printf '\n\n'
    done
  fi
} > "$body_file"

# JSON-encode the body into {"body": "..."} without needing jq.
payload_file="$(mktemp)"
python3 -c 'import json,sys; print(json.dumps({"body": sys.stdin.read()}))' \
  < "$body_file" > "$payload_file"

api="${GITEA_SERVER}/api/v1/repos/${GITEA_REPO}/issues"
auth_header="Authorization: token ${GITEA_TOKEN}"

# Look for an existing benchmark comment carrying the hidden marker.
existing_id=""
comments_json="$(mktemp)"
if curl -sf -H "$auth_header" "${api}/${GITEA_PR}/comments" > "$comments_json" 2>/dev/null; then
  existing_id=$(python3 -c '
import json, sys
marker = sys.argv[1]
try:
    comments = json.load(open(sys.argv[2]))
except Exception:
    comments = []
for comment in comments:
    if marker in (comment.get("body") or ""):
        print(comment.get("id"))
        break
' "$MARKER" "$comments_json")
else
  echo "Could not list existing PR comments — will attempt to create a fresh one."
fi

if [ -n "$existing_id" ]; then
  echo "Updating existing benchmark comment #${existing_id}."
  curl -sf -X PATCH \
    -H "$auth_header" \
    -H "Content-Type: application/json" \
    --data @"$payload_file" \
    "${api}/comments/${existing_id}" > /dev/null \
    && echo "Benchmark comment updated." \
    || echo "Failed to update benchmark comment (non-fatal)."
else
  echo "Creating new benchmark comment."
  curl -sf -X POST \
    -H "$auth_header" \
    -H "Content-Type: application/json" \
    --data @"$payload_file" \
    "${api}/${GITEA_PR}/comments" > /dev/null \
    && echo "Benchmark comment posted." \
    || echo "Failed to post benchmark comment (non-fatal)."
fi

exit 0
