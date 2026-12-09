#!/usr/bin/env bash
# A release must hold the release before it (Security, 2026-11-26). Refuses the tag unless the previous
# release tag is in the history of the commit being tagged, and names it.
#
# The previous release tag is the highest tag of the form vX.Y.Z below the new one, by version order.
# Pre-releases count (they are tagged the same way); a tag with anything after the three numbers does not.
# The same step guards HearthClient's release workflow.
#
# Usage: scripts/check-previous-tag.sh <tag vX.Y.Z> [<commit>, default HEAD]
# Needs the repository's tags and enough history to see them (CI: fetch-depth 0).
set -euo pipefail

TAG="${1:-}"
COMMIT="${2:-HEAD}"
if [[ ! "$TAG" =~ ^v[0-9]+\.[0-9]+\.[0-9]+$ ]]; then
  echo "refusing '${TAG}': a release tag is v and three numbers, e.g. v0.1.19" >&2
  exit 2
fi
if ! git rev-parse -q --verify "${COMMIT}^{commit}" > /dev/null; then
  echo "refusing ${TAG}: ${COMMIT} is not a commit in this repository" >&2
  exit 2
fi

prev="$(git tag -l 'v*' | awk '/^v[0-9]+\.[0-9]+\.[0-9]+$/' \
  | { cat; printf '%s\n' "${TAG}"; } | sort -u -V \
  | awk -v t="${TAG}" '$0 == t { print p; exit } { p = $0 }')"
if [ -z "${prev}" ]; then
  echo "no release tag before ${TAG}: nothing to check"
  exit 0
fi
if ! git merge-base --is-ancestor "${prev}" "${COMMIT}"; then
  echo "refusing ${TAG}: the previous release tag ${prev} is not in the history of the commit being tagged; build ${TAG} on ${prev}" >&2
  exit 1
fi
echo "the previous release tag ${prev} is in the history of ${COMMIT}"
