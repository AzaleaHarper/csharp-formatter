#!/usr/bin/env bash
# Daemon cold/warm perf + correctness sweep over the 20 external repos
# (scripts/external-repos.list), exercising the IMPLICIT daemon path that is now
# csf's default (`csf <path>` -> daemon; `--no-daemon` opts out).
#
# Per repo it measures three timings (all with --no-cache, to isolate the
# daemon's warm-WORKSPACE value from the format cache):
#   stateless : csf <repo> --no-daemon   — in-process; loads the workspace every run
#   cold      : csf <repo>               — daemon, first touch; loads + pools the workspace
#   warm      : csf <repo>               — daemon, second touch; reuses the pooled workspace
# and asserts cold and warm produce BYTE-IDENTICAL output (the warm/fresh parity
# guard) so a perf win never hides a correctness regression.
#
# The daemon is isolated from any machine-wide daemon via a private
# XDG_RUNTIME_DIR (GlobalSocketPath derives ${XDG_RUNTIME_DIR}/csf/global.sock),
# pre-started so auto-spawn latency doesn't pollute the first cold measurement.
#
# Usage: daemon-load-check.sh
#   TMPDIR=/var/tmp     (default) scratch; /tmp is a small tmpfs here
#   CSF_KEEP_WORKDIR=1  keep clones + daemon log for diagnosis
set -euo pipefail

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
REPO_ROOT="$(cd "$SCRIPT_DIR/.." && pwd)"
REPOS_LIST="${CSF_REPOS_LIST:-$SCRIPT_DIR/external-repos.list}"
CSF_DLL="$REPO_ROOT/src/Csf.Cli/bin/Release/net11.0/csf.dll"

if [[ ! -f "$CSF_DLL" ]]; then
  echo "==> building csf (Release)"
  dotnet build "$REPO_ROOT/src/Csf.Cli/Csf.Cli.csproj" -c Release -v quiet
fi

BATCH_WORK_DIR="$(mktemp -d -p "${TMPDIR:-/var/tmp}")"
export XDG_RUNTIME_DIR="$BATCH_WORK_DIR/runtime"
mkdir -p "$XDG_RUNTIME_DIR"
SOCKET_PATH="$XDG_RUNTIME_DIR/csf/global.sock"
DAEMON_LOG="$BATCH_WORK_DIR/daemon.log"
DAEMON_PID=""

cleanup() {
  if [[ -n "$DAEMON_PID" ]]; then
    dotnet "$CSF_DLL" daemon --stop >/dev/null 2>&1 || kill "$DAEMON_PID" 2>/dev/null || true
  fi
  if [[ -z "${CSF_KEEP_WORKDIR:-}" ]]; then
    rm -rf "$BATCH_WORK_DIR"
  else
    echo "==> kept: $BATCH_WORK_DIR (daemon log: $DAEMON_LOG)" >&2
  fi
}
trap cleanup EXIT

# Per-format wall-clock budget. A pathological repo (e.g. a huge solution whose
# cold workspace load runs for many minutes) is killed at this bound rather than
# hanging the whole sweep; the timed-out run leaves the tree unformatted, which
# the NO-OP parity guard then flags. Override with CSF_PERF_TIMEOUT (seconds).
PER_FORMAT_TIMEOUT="${CSF_PERF_TIMEOUT:-240}"

# Wall-clock seconds (float) for a csf invocation; output discarded.
time_csf() {
  local start end
  start="$(date +%s.%N)"
  timeout "${PER_FORMAT_TIMEOUT}s" dotnet "$CSF_DLL" "$@" >/dev/null 2>&1 || true
  end="$(date +%s.%N)"
  awk -v s="$start" -v e="$end" 'BEGIN { printf "%.2f", e - s }'
}

# Per-file sha256 of a repo's .cs tree — the byte-identical oracle.
hash_cs() {
  ( cd "$1" && find . -name '*.cs' -not -path './.git/*' -type f -print0 \
      | sort -z | xargs -0 sha256sum ) 2>/dev/null
}

cs_count() { find "$1" -name '*.cs' -not -path '*/.git/*' -type f | wc -l | tr -d ' '; }

# Pre-start the isolated daemon so its spawn latency is out of the measurements.
echo "==> starting isolated daemon: $SOCKET_PATH"
dotnet "$CSF_DLL" daemon >"$DAEMON_LOG" 2>&1 &
DAEMON_PID=$!
for _ in $(seq 1 60); do [[ -S "$SOCKET_PATH" ]] && break; sleep 0.5; done
[[ -S "$SOCKET_PATH" ]] || { echo "daemon failed to start" >&2; cat "$DAEMON_LOG" >&2; exit 1; }

printf '%-26s %6s %10s %10s %10s %8s %s\n' "repo" "files" "stateless" "cold" "warm" "x(c/w)" "parity"
printf '%s\n' "--------------------------------------------------------------------------------------"

PARITY_FAILS=()
while IFS= read -r line; do
  [[ -z "$line" || "$line" == \#* ]] && continue
  OWNER_REPO="$line"; REPO_NAME="${OWNER_REPO##*/}"; DIR="$BATCH_WORK_DIR/$REPO_NAME"

  git clone --depth 1 --quiet "https://github.com/$OWNER_REPO.git" "$DIR" 2>/dev/null || { echo "clone failed: $OWNER_REPO" >&2; continue; }
  dotnet restore "$DIR" -v quiet >/dev/null 2>&1 || true
  FILES="$(cs_count "$DIR")"
  # Fresh external clones are never csf-formatted, so a successful format MUST
  # change the tree. Capturing the unformatted hash lets the parity guard reject
  # the degenerate "both runs crashed -> both still unformatted -> hashes match"
  # false pass (per PR #224 review).
  UNFORMATTED_HASH="$(hash_cs "$DIR")"

  # stateless (in-process): fresh workspace load every run.
  T_STATELESS="$(time_csf "$DIR" --no-daemon --no-cache)"
  ( cd "$DIR" && git checkout -- . 2>/dev/null ) || true

  # cold (daemon, first touch): loads + pools this repo's workspace.
  T_COLD="$(time_csf "$DIR" --no-cache)"
  COLD_HASH="$(hash_cs "$DIR")"
  ( cd "$DIR" && git checkout -- . 2>/dev/null ) || true

  # warm (daemon, second touch): reuses the pooled workspace.
  T_WARM="$(time_csf "$DIR" --no-cache)"
  WARM_HASH="$(hash_cs "$DIR")"

  # cold/warm byte-identical parity guard — and reject the degenerate case where
  # neither run changed the tree (a crashed/no-op format leaves it unformatted).
  if [[ "$COLD_HASH" == "$UNFORMATTED_HASH" ]]; then
    PARITY="NO-OP"; PARITY_FAILS+=("$REPO_NAME (no format)")
  elif [[ "$COLD_HASH" == "$WARM_HASH" ]]; then
    PARITY="ok"
  else
    PARITY="DIVERGED"; PARITY_FAILS+=("$REPO_NAME")
  fi

  SPEEDUP="$(awk -v c="$T_COLD" -v w="$T_WARM" 'BEGIN { if (w > 0) printf "%.1f", c / w; else printf "-" }')"
  printf '%-26s %6s %10s %10s %10s %8s %s\n' "$REPO_NAME" "$FILES" "$T_STATELESS" "$T_COLD" "$T_WARM" "$SPEEDUP" "$PARITY"

  [[ -z "${CSF_KEEP_WORKDIR:-}" ]] && rm -rf "$DIR"
done <"$REPOS_LIST"

echo ""
echo "==> daemon status after sweep:"
dotnet "$CSF_DLL" daemon --status 2>&1 | sed 's/^/    /' || true
echo ""
if [[ "${#PARITY_FAILS[@]}" -eq 0 ]]; then
  echo "PARITY: all repos cold==warm byte-identical."
else
  echo "PARITY FAILURES (cold != warm): ${PARITY_FAILS[*]}"
fi
[[ "${#PARITY_FAILS[@]}" -eq 0 ]]
