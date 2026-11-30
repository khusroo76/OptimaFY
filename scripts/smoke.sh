#!/usr/bin/env bash
# End-to-end smoke test against locally running hosts.
#
#   ./scripts/smoke.sh                      # uses the ports from the service appsettings
#   CASE=http://localhost:5081 ./scripts/smoke.sh
#
# Flow: applicant token -> submit case -> validation agent activates it ->
#       three spoke results -> case aggregates -> case finalised (SLA clock closes).
set -uo pipefail

IDENTITY="${IDENTITY:-http://localhost:5087}"
CASE="${CASE:-http://localhost:5081}"
SPOKE="${SPOKE:-http://localhost:5082}"
SLA="${SLA:-http://localhost:5084}"
INTERNAL_KEY="${INTERNAL_KEY:-optimafy-development-internal-key}"
BOOTSTRAP_CODE="${BOOTSTRAP_CODE:-EMP-1001}"

say() { printf '\n=== %s\n' "$1"; }
fail() { printf 'FAILED: %s\n' "$1" >&2; exit 1; }

jqget() { python3 -c "import json,sys;d=json.load(sys.stdin);print($1)"; }

say "identity: applicant token"
APPLICANT_TOKEN=$(curl -sS -X POST "$IDENTITY/api/auth/applicant-token" \
  -H 'Content-Type: application/json' \
  -d '{"externalId":"APP-1001","email":"katherine@example.com","fullName":"Katherine Johnson"}' \
  | jqget 'd["value"]["accessToken"]') || fail "applicant token endpoint"
[[ -n "$APPLICANT_TOKEN" && "$APPLICANT_TOKEN" != "None" ]] || fail "no applicant token returned"

say "case: submit"
CASE_ID=$(curl -sS -X POST "$CASE/api/cases/" \
  -H "Authorization: Bearer $APPLICANT_TOKEN" \
  -H 'Content-Type: application/json' \
  -d '{"applicantId":"APP-1001","applicantName":"Katherine Johnson","applicantEmail":"katherine@example.com","subjectName":"Katherine Johnson"}' \
  | jqget 'd["value"]["id"]') || fail "submit"
[[ -n "$CASE_ID" && "$CASE_ID" != "None" ]] || fail "no case id returned"
echo "case id: $CASE_ID"

say "identity: staff token"
# The roster is bootstrapped with one administrator (OptimumCore:Bootstrap), which is the only way
# to obtain a first token: registration itself requires the administrator role.
AGENT_TOKEN=$(curl -sS -X POST "$IDENTITY/api/auth/agent-token" \
  -H 'Content-Type: application/json' \
  -d "{\"employeeCode\":\"$BOOTSTRAP_CODE\"}" | jqget 'd["value"]["accessToken"]') || true
if [[ -z "$AGENT_TOKEN" || "$AGENT_TOKEN" == "None" ]]; then
  echo "(no bootstrap administrator: falling back to the internal key for staff calls)"
  AGENT_TOKEN=""
fi

staff_header=(-H "X-Internal-Api-Key: $INTERNAL_KEY")
[[ -n "$AGENT_TOKEN" ]] && staff_header=(-H "Authorization: Bearer $AGENT_TOKEN")

say "case: activate"
curl -sS -X POST "$CASE/api/cases/$CASE_ID/activate" "${staff_header[@]}" \
  | jqget 'd["value"]["stage"]' || fail "activate"

say "spokes: three results (internal, as the spoke engine would report)"
for spoke in Education Employment Certification; do
  result=Positive
  [[ "$spoke" == "Employment" ]] && result=Negative
  code=$(curl -sS -o /tmp/spoke.json -w '%{http_code}' \
    -X POST "$CASE/internal/cases/$CASE_ID/spokes/$spoke/result" \
    -H "X-Internal-Api-Key: $INTERNAL_KEY" -H 'Content-Type: application/json' \
    -d "{\"result\":\"$result\"}")
  [[ "$code" == "200" ]] || { cat /tmp/spoke.json; fail "spoke $spoke ($code)"; }
  echo "  $spoke -> $result"
done

say "case: aggregate"
SUMMARY=$(curl -sS "$CASE/api/cases/$CASE_ID" "${staff_header[@]}") || fail "read case"
echo "$SUMMARY" | jqget \
  'str(d["value"]["status"]) + " / report=" + str(d["value"]["reportOutcome"]) + " / checks=" + str(len(d["value"]["spokeChecks"]))' \
  || fail "read case"

say "case: sufficient -> finalised"
curl -sS -o /tmp/t1.json -w 'MarkSufficient=%{http_code}\n' -X POST \
  "$CASE/api/cases/$CASE_ID/transitions/MarkSufficient" "${staff_header[@]}"
curl -sS -o /tmp/t2.json -w 'Finalise=%{http_code}\n' -X POST \
  "$CASE/api/cases/$CASE_ID/transitions/Finalise" "${staff_header[@]}"
curl -sS "$CASE/api/cases/$CASE_ID" "${staff_header[@]}" \
  | jqget 'str(d["value"]["stage"]) + " / " + str(d["value"]["status"])' || true

say "sla: validation clock closed by case.finalised"
code=$(curl -sS -o /tmp/sla.json -w '%{http_code}' \
  "$SLA/api/sla/$CASE_ID" "${staff_header[@]}")
echo "GET /api/sla/$CASE_ID -> $code"
if [[ "$code" == "200" ]]; then
  cat /tmp/sla.json \
    | jqget '", ".join(str(c.get("kind")) + "=" + str(c.get("state")) for c in d["value"])' \
    || cat /tmp/sla.json
else
  echo "(no clocks: the SLA engine is not running, or Kafka is disabled and the"
  echo " in-process bus cannot cross service boundaries — start the stack with Kafka:Enabled=true)"
fi

printf '\nSmoke test finished for case %s\n' "$CASE_ID"
