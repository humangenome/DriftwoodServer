#!/usr/bin/env bash
# Tests for scripts/check-previous-tag.sh on throwaway local repositories (no network).
set -uo pipefail

HERE="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
CHECK="$HERE/check-previous-tag.sh"
T="$(mktemp -d)"
cleanup() { case "$T" in /tmp/*) rm -rf -- "$T" ;; esac; }
trap cleanup EXIT

fails=0
pass() { echo "ok   $1"; }
fail() { echo "FAIL $1"; fails=$((fails + 1)); }

g() { git -c user.name=test -c user.email=test@example.com -c commit.gpgsign=false -c tag.gpgsign=false "$@"; }

# expect <name> <exit code wanted> <text the output must hold> -- <args to the check>
expect() {
  local name="$1" want="$2" text="$3"; shift 4
  local out rc
  out="$("$CHECK" "$@" 2>&1)"; rc=$?
  if [ "$rc" -ne "$want" ]; then fail "$name (exit $rc, wanted $want: $out)"; return; fi
  case "$out" in *"$text"*) pass "$name" ;; *) fail "$name (output: $out)" ;; esac
}

repo() {
  rm -rf -- "${T:?}/r"
  mkdir "$T/r" && cd "$T/r" || exit 3
  g init -q -b main .
  g commit -q --allow-empty -m one
}

# 1. No earlier release tag: nothing to check.
repo
expect "no earlier tag" 0 "nothing to check" -- v0.1.0

# 2. Built on the previous release: passes and names it.
g tag -a -m v0.1.0 v0.1.0
g commit -q --allow-empty -m two
expect "built on the previous release" 0 "v0.1.0 is in the history" -- v0.1.1

# 3. Built on the release before last: refused, naming the one it lacks.
g tag -a -m v0.1.1 v0.1.1
g checkout -q -b old v0.1.0
g commit -q --allow-empty -m "fix on the old line"
expect "built on the release before last" 1 "previous release tag v0.1.1 is not in the history" -- v0.1.2

# 4. Version order, not text order: v0.1.9 comes before v0.1.10.
repo
for n in 1 2 3 4 5 6 7 8 9; do g commit -q --allow-empty -m "c$n"; g tag -a -m "v0.1.$n" "v0.1.$n"; done
g commit -q --allow-empty -m next
expect "v0.1.10 follows v0.1.9" 0 "v0.1.9 is in the history" -- v0.1.10

# 5. A dashed tag is not a release: it is neither checked nor counted.
g checkout -q -b lab v0.1.8
g commit -q --allow-empty -m lab
g tag -a -m lab v0.1.9-lab
g checkout -q main
expect "a dashed tag is ignored" 0 "v0.1.9 is in the history" -- v0.1.10

# 6. The check run after the tag exists (CI on a tag push) still compares with the one before.
g tag -a -m v0.1.10 v0.1.10
expect "tag already made" 0 "v0.1.9 is in the history" -- v0.1.10 v0.1.10

# 7. A pre-release counts: it is tagged the same way.
g commit -q --allow-empty -m pre
g tag -a -m "pre-release" v0.1.11
g checkout -q -b skip v0.1.10
g commit -q --allow-empty -m "skips the pre-release"
expect "a pre-release counts" 1 "previous release tag v0.1.11 is not in the history" -- v0.1.12

# 8. This repository's own case: a release cut off main (v0.1.18 here) is refused until main records it.
repo
g tag -a -m v0.1.16 v0.1.16
g commit -q --allow-empty -m "main moves on (0.1.17 work)"
g branch work
g checkout -q -b line v0.1.16
g commit -q --allow-empty -m "the fix alone"
g tag -a -m v0.1.18 v0.1.18
g checkout -q work
expect "main without the release cut off it" 1 "previous release tag v0.1.18 is not in the history" -- v0.1.19
g merge -q -s ours --no-edit v0.1.18
expect "main after recording it (merge -s ours)" 0 "v0.1.18 is in the history" -- v0.1.19

# 9. Bad input is refused before anything is read.
expect "not a release tag" 2 "a release tag is v and three numbers" -- 0.1.19
expect "a dashed tag" 2 "a release tag is v and three numbers" -- v0.1.19-rc1
expect "an unknown commit" 2 "is not a commit" -- v0.1.19 0000000000000000000000000000000000000000

if [ "$fails" -eq 0 ]; then echo "RESULT check-previous-tag tests: PASS"; else echo "RESULT check-previous-tag tests: FAIL ($fails)"; fi
[ "$fails" -eq 0 ]
