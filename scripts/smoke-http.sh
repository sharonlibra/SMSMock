#!/usr/bin/env bash
# HTTP smoke test for SMSMock. Requires curl. Usage:
#   bash scripts/smoke-http.sh
#   BASE=http://127.0.0.1:18081 bash scripts/smoke-http.sh
#
# Bodies containing Chinese are written to temp files and sent with
# --data-binary @file so Git Bash on Windows does not re-encode argv as ANSI.
set -euo pipefail

BASE="${BASE:-http://127.0.0.1:18081}"
TMP="$(mktemp -d)"
trap 'rm -rf "$TMP"' EXIT

pass=0
fail=0

expect_contains() {
  local name="$1" needle="$2" haystack="$3"
  if printf '%s' "$haystack" | grep -qF -- "$needle"; then
    echo "[PASS] $name"
    pass=$((pass + 1))
  else
    echo "[FAIL] $name"
    echo "       expected to contain: $needle"
    echo "       got: $haystack"
    fail=$((fail + 1))
  fi
}

json_post() {
  curl -sS -X POST "$BASE$1" -H 'Content-Type: application/json' -d "$2"
}

echo "== health"
curl -fsS "$BASE/health"; echo

echo "== reset"
curl -fsS -X POST "$BASE/__admin/reset"; echo

echo "== web ui"
html="$(curl -fsS "$BASE/")"
expect_contains "GET / serves web UI" "SMSMock" "$html"

echo "== submail timestamp"
ts="$(curl -fsS "$BASE/service/timestamp.json")"
expect_contains "timestamp.json returns timestamp" '"timestamp"' "$ts"

cat > "$TMP/submail_send.txt" <<'FORM'
appid=app-mock&to=13800138000&content=%E3%80%90%E9%97%AE%E6%99%BA%E9%81%93%E3%80%91%E6%82%A8%E7%9A%84%E9%AA%8C%E8%AF%81%E7%A0%81%E6%98%AF1234&signature=key-mock&tag=entry-1
FORM
echo "== submail /sms/send.json"
res="$(curl -fsS -X POST "$BASE/sms/send.json" -H 'Content-Type: application/x-www-form-urlencoded' --data-binary "@$TMP/submail_send.txt")"
expect_contains "submail send success" '"status":"success"' "$res"
expect_contains "submail send_id" '"send_id"' "$res"

echo "== submail /sms/xsend.json"
res="$(curl -fsS -X POST "$BASE/sms/xsend.json" -H 'Content-Type: application/x-www-form-urlencoded' \
  --data-urlencode 'appid=app-mock' --data-urlencode 'to=13800138001' \
  --data-urlencode 'project=PROJ_001' --data-urlencode 'vars[code]=5678' --data-urlencode 'signature=key-mock')"
expect_contains "submail xsend success" '"status":"success"' "$res"

echo "== submail /internationalsms/send.json"
res="$(curl -fsS -X POST "$BASE/internationalsms/send.json" -H 'Content-Type: application/x-www-form-urlencoded' \
  --data-urlencode 'appid=app-mock' --data-urlencode 'to=+8613800138002' \
  --data-urlencode 'content=Your code is 1234' --data-urlencode 'signature=key-mock')"
expect_contains "submail international success" '"status":"success"' "$res"

echo "== submail missing required param"
res="$(curl -fsS -X POST "$BASE/sms/send.json" -H 'Content-Type: application/x-www-form-urlencoded' --data 'appid=app-mock')"
expect_contains "submail error format" '"status":"error"' "$res"

echo "== aliyun SendSms (SDK v4 request shape)"
res="$(curl -fsS -X POST "$BASE/?PhoneNumbers=13800138000&SignName=%E9%97%AE%E6%99%BA%E9%81%93&TemplateCode=SMS_001&TemplateParam=%7B%22code%22%3A%221234%22%7D" \
  -H 'x-acs-action: SendSms' -H 'x-acs-version: 2017-05-25' -H 'Accept: application/json')"
expect_contains "aliyun SendSms OK" '"Code":"OK"' "$res"
expect_contains "aliyun BizId" '"BizId"' "$res"

echo "== aliyun SendSms (Action in query + form params)"
res="$(curl -fsS -X POST "$BASE/?Action=SendSms&PhoneNumbers=13900139000&SignName=AskForm&TemplateCode=SMS_002" \
  -H 'Content-Type: application/x-www-form-urlencoded' --data 'TemplateParam=%7B%22code%22%3A%229999%22%7D')"
expect_contains "aliyun query Action OK" '"Code":"OK"' "$res"

echo "== admin messages"
msgs="$(curl -fsS "$BASE/__admin/messages")"
expect_contains "messages contain submail" '"provider":"submail"' "$msgs"
expect_contains "messages contain aliyun" '"provider":"aliyun"' "$msgs"

echo "== fault injection: submail error once"
json_post "/__admin/config" '{"FaultInjection":{"Enabled":true,"Rules":[{"Provider":"submail","Action":"sms/send","Code":"106","Message":"injected submail fault","Times":1}]}}' > /dev/null
res="$(curl -fsS -X POST "$BASE/sms/send.json" -H 'Content-Type: application/x-www-form-urlencoded' --data-binary "@$TMP/submail_send.txt")"
expect_contains "first submail call faults" 'injected submail fault' "$res"
res="$(curl -fsS -X POST "$BASE/sms/send.json" -H 'Content-Type: application/x-www-form-urlencoded' --data-binary "@$TMP/submail_send.txt")"
expect_contains "second submail call succeeds" '"status":"success"' "$res"

echo "== fault injection: aliyun business error"
json_post "/__admin/config" '{"FaultInjection":{"Enabled":true,"Rules":[{"Provider":"aliyun","TemplateCode":"SMS_001","Code":"isv.BUSINESS_LIMIT_CONTROL","Message":"mock limit","Times":1}]}}' > /dev/null
res="$(curl -fsS -X POST "$BASE/?PhoneNumbers=13800138000&SignName=%E9%97%AE%E6%99%BA%E9%81%93&TemplateCode=SMS_001" -H 'x-acs-action: SendSms')"
expect_contains "aliyun business error" 'isv.BUSINESS_LIMIT_CONTROL' "$res"
expect_contains "aliyun business error message" 'mock limit' "$res"

echo "== disable fault injection"
json_post "/__admin/config" '{"FaultInjection":{"Enabled":false}}' > /dev/null
echo ok

echo "== requests (newest first)"
curl -fsS "$BASE/__admin/requests?take=5"; echo

echo
echo "smoke test: $pass passed, $fail failed"
[ "$fail" -eq 0 ]
