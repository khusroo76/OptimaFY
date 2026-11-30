#!/usr/bin/env bash
# Build, test, publish and package an OptimaFY release.
#
#   ./scripts/release.sh                  # framework-dependent, runs the suite
#   ./scripts/release.sh --skip-tests     # publish without waiting for the suite
#   RID=linux-x64 ./scripts/release.sh    # self-contained for a host with no runtime
#   OUT_ROOT=/srv/releases ./scripts/release.sh
#
# The artifact tree is written to
#
#   ${OUT_ROOT:-/Users/akmal/Documents/Myworks/Optimum/release/OptimaFY}/<version>-build<build>/
#     publish/<Host>/…             the seven hosts, each with appsettings.json
#     db/…                         create_databases.sql, create_engine_logins.sql
#     db/ods-deferred/…            ODS read surface - needs R1, not applicable to this build
#     tools/smoke.sh               end-to-end smoke test against the deployed hosts
#     VERSION.txt                  version, build number, commit, SDK, hosts and ports
#     RELEASE-NOTES.md             what shipped, what changed, how to deploy it
#     SHA256SUMS.txt               checksum of every file under the tree
#
# and zipped next to it as OptimaFY-<version>-build<build>.zip. The build number is
# `git rev-list --count HEAD`, so it is reproducible from the tag the release is cut
# on and it matches the InformationalVersion stamped into every assembly.
#
# The script does not tag or push: it prints the tag command for the release commit
# (see the summary at the end), because tagging belongs to the person who reviewed
# the artifacts.
set -euo pipefail

cd "$(dirname "$0")/.."

SKIP_TESTS=0
for arg in "$@"; do
  case "$arg" in
    --skip-tests) SKIP_TESTS=1 ;;
    -h|--help) sed -n '2,30p' "$0" | sed 's/^# \{0,1\}//'; exit 0 ;;
    *) echo "unknown argument: $arg (try --help)" >&2; exit 2 ;;
  esac
done

command -v dotnet >/dev/null || { echo "dotnet is not on PATH" >&2; exit 1; }
command -v zip    >/dev/null || { echo "zip is not on PATH" >&2; exit 1; }

VERSION=$(sed -n 's:.*<Version>\(.*\)</Version>.*:\1:p' Directory.Build.props | head -1)
[[ -n "$VERSION" ]] || { echo "no <Version> in Directory.Build.props" >&2; exit 1; }

BUILD=${BUILD_NUMBER:-$(git rev-list --count HEAD)}
SHA=$(git rev-parse --short HEAD)
BRANCH=$(git rev-parse --abbrev-ref HEAD)
LABEL="$VERSION-build$BUILD"
SDK=$(dotnet --version)

OUT_ROOT="${OUT_ROOT:-/Users/akmal/Documents/Myworks/Optimum/release/OptimaFY}"
OUT="$OUT_ROOT/$LABEL"
mkdir -p "$OUT_ROOT"
HOSTS=(OptimumCore CaseEngine SpokeEngine InsuffEngine CaseSlaEngine NotificationEngine Gateway)
RID="${RID:-}"

if [[ -n "$(git status --porcelain)" ]]; then
  echo "WARNING: the working tree is dirty; the artifacts will not match $SHA." >&2
fi

echo "=== OptimaFY $LABEL (commit $SHA on $BRANCH, SDK $SDK)"
echo

echo "=== build (Release, BuildNumber=$BUILD)"
dotnet build OptimaFY.slnx -c Release -p:BuildNumber="$BUILD" --nologo -v minimal

if [[ "$SKIP_TESTS" -eq 0 ]]; then
  echo
  echo "=== test (Release)"
  dotnet test tests/OptimaFY.Tests -c Release -p:BuildNumber="$BUILD" --no-build --nologo \
    | tee "$OUT_ROOT/$LABEL.test.log" | tail -5
else
  echo
  echo "=== test skipped (--skip-tests)"
fi

echo
echo "=== publish -> $OUT/publish"
rm -rf "$OUT"
mkdir -p "$OUT/publish" "$OUT/db/ods-deferred" "$OUT/tools"

PUBLISH_ARGS=(-c Release --no-build --nologo -v minimal -p:BuildNumber="$BUILD")
if [[ -n "$RID" ]]; then
  PUBLISH_ARGS+=(-r "$RID" --self-contained true)
fi

for host in "${HOSTS[@]}"; do
  dotnet publish "src/OptimaFY.$host" "${PUBLISH_ARGS[@]}" -o "$OUT/publish/$host" >/dev/null
  printf '  %-18s %s\n' "$host" "$(du -sh "$OUT/publish/$host" | cut -f1)"
done

echo
echo "=== verify the version stamp in every published assembly"
STAMP="$VERSION+build.$BUILD"
for host in "${HOSTS[@]}"; do
  [[ -f "$OUT/publish/$host/appsettings.json" ]] || {
    echo "FAILED: $host was not published (no appsettings.json)" >&2; exit 1; }

  if ! grep -qa -- "$STAMP" "$OUT/publish/$host/OptimaFY.$host.dll"; then
    echo "FAILED: $host/OptimaFY.$host.dll does not carry $STAMP" >&2
    exit 1
  fi
  if ! grep -qa -- "1.0.0.$BUILD" "$OUT/publish/$host/OptimaFY.$host.dll"; then
    echo "FAILED: $host/OptimaFY.$host.dll does not carry FileVersion 1.0.0.$BUILD" >&2
    exit 1
  fi
  printf '  %-18s %s\n' "$host" "$STAMP"
done



echo
echo "=== database artifacts"
cp deploy/sql/create_databases.sql     "$OUT/db/"
cp deploy/sql/create_engine_logins.sql "$OUT/db/"
cp deploy/sql/create_workflow_database.sql "$OUT/db/"
cp deploy/sql/create_workflow_logins.sql   "$OUT/db/"
cp deploy/sql/README.md                "$OUT/db/README-deploy-sql.md"
cp deploy/sql/ods_read_surface.sql     "$OUT/db/ods-deferred/"
cp deploy/sql/ods_read_login.sql       "$OUT/db/ods-deferred/"
cp scripts/smoke.sh                    "$OUT/tools/"
chmod +x "$OUT/tools/smoke.sh"

cat > "$OUT/db/ods-deferred/README.md" <<'NOTE'
# ODS read surface — not applicable to this build

`ods_read_surface.sql` and `ods_read_login.sql` are the R8 artifacts: four `dbo.vw_*` views plus the
`optimafy_read` login that the reporting ETL and OptimaQB use. They read `Cases`, `InsuffEngine` and
`SlaTimers` from one database, which is the R1 shared-`OptimaFY` topology that has not shipped.

This release keeps one database per engine (`OptimaFY_CaseEngine`, `OptimaFY_InsuffEngine`, …), so the
source tables do not live together and `ods_read_surface.sql` stops with an explicit message instead of
half-applying. Do not apply these two scripts against this build. They are shipped so the artifact set
is complete once R1 lands; see docs/wiki/12-Target-Architecture-and-Gap-Analysis.md (section B4).

Full apply order and acceptance test: docs/wiki/11-Deployment.md, step 4.
NOTE

TARGET="net10.0, framework-dependent"
if [[ -n "$RID" ]]; then TARGET="net10.0, self-contained $RID"; fi

echo "=== VERSION.txt"
cat > "$OUT/VERSION.txt" <<EOF
Product        : OptimaFY
Version        : $VERSION
Build number   : $BUILD
Assembly stamp : $VERSION+build.$BUILD   (FileVersion $VERSION.$BUILD)
Commit         : $SHA
Branch         : $BRANCH
Built (UTC)    : $(date -u '+%Y-%m-%dT%H:%M:%SZ')
Built on       : $(uname -srm)
SDK            : $SDK
Target         : $TARGET
Release folder : $LABEL

Hosts (each folder under publish/ carries OptimaFY.<Host>.dll and appsettings.json)
  Gateway            :5080   YARP reverse proxy
  CaseEngine         :5081   case aggregate, state machine, spoke projection
  SpokeEngine        :5082   education / employment / certification checks
  InsuffEngine       :5083   insufficient-information loop
  CaseSlaEngine      :5084   SLA clocks and breach sweep
  NotificationEngine :5085   notification persistence and dispatch
  OptimumCore        :5087   tokens, users, roles, clients, agreements, checks

Databases (one per engine; created by db/create_databases.sql)
  OptimaFY_OptimumCore  OptimaFY_CaseEngine  OptimaFY_SpokeEngine
  OptimaFY_InsuffEngine    OptimaFY_CaseSlaEngine  OptimaFY_NotificationEngine
OptimaWF_DB (db/create_workflow_database.sql) — Elsa 3.10.2, schema Elsa; its tables are
created by Elsa's own migrations, never by EnsureCreated and never by this release.
Logins: optimafy_workflow (runtime, no DDL) and optimafy_workflow_deploy (migrations only).
EOF
cat "$OUT/VERSION.txt"


echo
echo "=== RELEASE-NOTES.md"
PREV_TAG=$(git describe --tags --abbrev=0 --match 'v*' 2>/dev/null || true)
if [[ -n "$PREV_TAG" ]]; then
  CHANGE_HEADING="Changes since \`$PREV_TAG\`"
  CHANGES=$(git log --pretty='- %h %s' "$PREV_TAG..HEAD")
else
  CHANGE_HEADING="Changes in this release (no earlier tag)"
  CHANGES=$(git log --pretty='- %h %s' -20 HEAD)
fi

{
  echo "# OptimaFY $VERSION — build $BUILD"
  echo
  echo "| Field | Value |"
  echo "|---|---|"
  echo "| Version | \`$VERSION\` |"
  echo "| Build number | \`$BUILD\` |"
  echo "| Assembly stamp | \`$VERSION+build.$BUILD\` — \`FileVersion $VERSION.$BUILD\`, \`AssemblyVersion 1.0.0.0\` |"
  echo "| Commit | \`$SHA\` on \`$BRANCH\` |"
  echo "| Built (UTC) | $(date -u '+%Y-%m-%dT%H:%M:%SZ') |"
  echo "| SDK / target | $SDK / $TARGET |"
  echo "| Release folder | \`$LABEL\` |"
  echo
  echo "## What ships"
  echo
  echo "| Path | Content |"
  echo "|---|---|"
  echo "| \`publish/\` | The seven hosts, each with \`OptimaFY.<Host>.dll\` and \`appsettings.json\` |"
  echo "| \`db/create_databases.sql\` | The six engine databases, idempotent, never alters an existing one |"
  echo "| \`db/create_engine_logins.sql\` | One login per engine database (\`db_owner\` while \`EnsureCreated\` is in use) |"
  echo "| \`db/ods-deferred/\` | The R8 ODS views and reader login — not applicable to this build, see the note inside |"
  echo "| \`tools/smoke.sh\` | End-to-end smoke test: token, submit, three spokes, aggregate, finalise |"
  echo "| \`VERSION.txt\` | Version, build number, commit, SDK, hosts, ports, database names |"
  echo "| \`SHA256SUMS.txt\` | Checksum of every file in this tree |"
  echo
  echo "## Deploy"
  echo
  echo "1. Verify the archive: \`shasum -a 256 -c SHA256SUMS.txt\` (Linux: \`sha256sum -c\`)."
  echo "2. Preconditions: SQL Server, Kafka with the 9 topics and 9 \`.dlq\` twins, and every committed development secret replaced."
  echo "3. \`sqlcmd -S <server> -b -i db/create_databases.sql\`."
  echo "4. \`sqlcmd -S <server> -b -v IdentityPassword=… CasePassword=… SpokePassword=… InsuffPassword=… SlaPassword=… NotificationPassword=… -i db/create_engine_logins.sql\`."
  echo "5. Start the hosts in order — Identity, Case, Spoke, Insuff, CaseSla, Notification, Gateway — each with its own \`ConnectionStrings__<Engine>\` and \`--urls http://0.0.0.0:<port>\`."
  echo "6. Gate on \`/health/ready\`: the first start creates each schema, so \`database\` must report healthy. Then run \`tools/smoke.sh\` against the ports."
  echo
  echo "The full procedure, the configuration overlay and the restart rules are docs/wiki/11-Deployment.md."
  echo
  echo "## $CHANGE_HEADING"
  echo
  echo "$CHANGES"
  echo
  echo "## Known limits in this build"
  echo
  echo "- **No migrations.** Every host creates its schema with \`Database:EnsureCreated=true\`; a schema change still needs the database dropped and recreated."
  echo "- **One database per engine.** The approved single \`OptimaFY\` database (R1) is not in this build, so the ODS read surface cannot be applied yet."
  echo "- **One replica per owning host.** The outbox dispatcher and both sweeps are plain background services with no lease."
  echo "- **Kafka and the in-process bus are switches.** \`Kafka:Enabled\` and \`Messaging:UseInMemory\` must both be set for a shared environment, or cross-service flows stop after one hop."
} > "$OUT/RELEASE-NOTES.md"


echo
echo "=== SHA256SUMS.txt"
SHA_CMD=sha256sum
command -v sha256sum >/dev/null || SHA_CMD="shasum -a 256"
(
  cd "$OUT"
  find . -type f ! -name SHA256SUMS.txt -print0 \
    | sort -z \
    | xargs -0 $SHA_CMD \
    | sed 's/  \.\//  /' > SHA256SUMS.txt
)
echo "  $(wc -l < "$OUT/SHA256SUMS.txt" | tr -d ' ') files checksummed"

echo
echo "=== archive"
ARCHIVE="$OUT_ROOT/OptimaFY-$LABEL.zip"
rm -f "$ARCHIVE"
( cd "$OUT_ROOT" && zip -rq "$ARCHIVE" "$LABEL" )

printf '%s\n' "$LABEL" > "$OUT_ROOT/LATEST.txt"

echo
echo "================================================================"
echo " OptimaFY $VERSION  build $BUILD  ($SHA on $BRANCH)"
echo " release : $OUT"
echo " archive : $ARCHIVE ($(du -sh "$ARCHIVE" | cut -f1))"
echo " publish : $(du -sh "$OUT/publish" | cut -f1) across ${#HOSTS[@]} hosts"
echo " latest  : $OUT_ROOT/LATEST.txt -> $LABEL"
echo
echo " Tag the release commit:"
echo "   git tag -a v$LABEL -m \"OptimaFY $VERSION build $BUILD ($SHA)\""
echo "   git push origin v$LABEL"
echo "================================================================"

echo "  written ($(wc -l < "$OUT/RELEASE-NOTES.md" | tr -d ' ') lines)"
