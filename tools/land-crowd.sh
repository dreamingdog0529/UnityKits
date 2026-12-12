#!/usr/bin/env bash
# Sole mechanical landing entrypoint for Pathfinding crowd fix candidates.
# Enforces independent gate verification, review sign-off, base/remote main match,
# descendant check, clean worktree, exact tree match on --no-ff --no-commit merge,
# and non-force push. Aborts with non-zero exit before any merge/push on any failure.

set -euo pipefail

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
CHECKER="${SCRIPT_DIR}/check-crowd-gates.py"
GIT_BIN="git"
MANIFEST=""
MAIN_WT=""
CANDIDATE_SHA=""
CANDIDATE_TREE=""
BASE_MAIN_SHA=""
COMMIT_SUBJECT="fix(pathfinding): Pathfinding 群衆経路探索の全ゲート合格候補を統合"
DRY_RUN=0

usage() {
  cat <<'EOF'
Usage:
  tools/land-crowd.sh --manifest <path> --main-worktree <path> \
    --candidate-sha <sha> --candidate-tree <tree> --base-main-sha <sha> \
    [--subject <msg>] [--git-bin <path>] [--dry-run]
EOF
}

while [ "$#" -gt 0 ]; do
  case "$1" in
    --manifest) MANIFEST="$2"; shift 2 ;;
    --main-worktree) MAIN_WT="$2"; shift 2 ;;
    --candidate-sha) CANDIDATE_SHA="$2"; shift 2 ;;
    --candidate-tree) CANDIDATE_TREE="$2"; shift 2 ;;
    --base-main-sha) BASE_MAIN_SHA="$2"; shift 2 ;;
    --subject) COMMIT_SUBJECT="$2"; shift 2 ;;
    --git-bin) GIT_BIN="$2"; shift 2 ;;
    --dry-run) DRY_RUN=1; shift ;;
    -h|--help) usage; exit 0 ;;
    *) echo "land-crowd: unknown argument: $1" >&2; exit 2 ;;
  esac
done

if [ -z "$MANIFEST" ] || [ -z "$MAIN_WT" ] || [ -z "$CANDIDATE_SHA" ] || [ -z "$CANDIDATE_TREE" ] || [ -z "$BASE_MAIN_SHA" ]; then
  echo "land-crowd: missing required arguments" >&2
  usage >&2
  exit 2
fi

# 1. Mechanical gate & review verification BEFORE any git mutation
python3 "$CHECKER" --manifest "$MANIFEST" --stage land

# 2. Verify main worktree state, local/remote main match, descendant, and cleanliness
local_main="$("$GIT_BIN" -C "$MAIN_WT" rev-parse refs/heads/main)"
if [ "$local_main" != "$BASE_MAIN_SHA" ]; then
  echo "land-crowd: local main ($local_main) != base main ($BASE_MAIN_SHA)" >&2
  exit 1
fi

remote_main="$("$GIT_BIN" -C "$MAIN_WT" ls-remote origin refs/heads/main | awk '{print $1}')"
if [ "$remote_main" != "$BASE_MAIN_SHA" ]; then
  echo "land-crowd: remote origin/main ($remote_main) != base main ($BASE_MAIN_SHA)" >&2
  exit 1
fi

if ! "$GIT_BIN" -C "$MAIN_WT" merge-base --is-ancestor "$BASE_MAIN_SHA" "$CANDIDATE_SHA"; then
  echo "land-crowd: candidate ($CANDIDATE_SHA) is not a descendant of base main ($BASE_MAIN_SHA)" >&2
  exit 1
fi

wt_status="$("$GIT_BIN" -C "$MAIN_WT" status --porcelain)"
if [ -n "$wt_status" ]; then
  echo "land-crowd: main worktree is not clean" >&2
  exit 1
fi

if [ "$DRY_RUN" -eq 1 ]; then
  echo "land-crowd: DRY-RUN PASSED (pre-merge checks satisfied; merge/push skipped)"
  exit 0
fi

# 3. Non-squash merge without commit, verify exact tree match before creating commit
"$GIT_BIN" -C "$MAIN_WT" merge --no-ff --no-commit "$CANDIDATE_SHA"
merged_tree="$("$GIT_BIN" -C "$MAIN_WT" write-tree)"
if [ "$merged_tree" != "$CANDIDATE_TREE" ]; then
  "$GIT_BIN" -C "$MAIN_WT" merge --abort || true
  echo "land-crowd: merged tree ($merged_tree) != candidate tree ($CANDIDATE_TREE)" >&2
  exit 1
fi

"$GIT_BIN" -C "$MAIN_WT" commit -m "$COMMIT_SUBJECT"

# 4. Verify parents and tree before normal push (never force push)
p1="$("$GIT_BIN" -C "$MAIN_WT" rev-parse HEAD^1)"
p2="$("$GIT_BIN" -C "$MAIN_WT" rev-parse HEAD^2)"
final_tree="$("$GIT_BIN" -C "$MAIN_WT" rev-parse HEAD^{tree})"
if [ "$p1" != "$BASE_MAIN_SHA" ] || [ "$p2" != "$CANDIDATE_SHA" ] || [ "$final_tree" != "$CANDIDATE_TREE" ]; then
  echo "land-crowd: merge commit parent/tree verification failed (p1=$p1 p2=$p2 tree=$final_tree)" >&2
  exit 1
fi

"$GIT_BIN" -C "$MAIN_WT" push origin main
echo "land-crowd: LANDED $( "$GIT_BIN" -C "$MAIN_WT" rev-parse HEAD )"
