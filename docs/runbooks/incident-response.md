# Incident response runbook

Short, demo-scoped runbook for the Meter Watch Azure environment. The environment is torn down on a
fixed schedule, so the first question is always whether the incident matters before teardown.

## Alerts

| Alert | Meaning | First check |
|---|---|---|
| `alert-*-api-5xx` | The API returned more than five 5xx responses in five minutes. | Application Insights failures, API container logs, database readiness. |
| `alert-*-api-latency` | Average API response time exceeded two seconds for five minutes. | Database CPU/connections, cold start, MCP sidecar health, provider latency. |

Alerts are created only when `budget_contact_email` or `alert_email` is set. They notify the demo
owner; they are not a 24/7 on-call rotation.

## Triage

1. Confirm the demo is still inside its window:
   `az automation schedule list --automation-account-name aa-mw-demo-<suffix> --resource-group rg-meter-watch-tfstate`
2. Check the public surface:
   `curl -fsS https://<web-fqdn>/health/ready`
3. Check the API revision and replicas:
   `az containerapp revision list -n ca-<base>-api -g rg-meter-watch-demo -o table`
4. Read recent API logs:
   `az containerapp logs show -n ca-<base>-api -g rg-meter-watch-demo --tail 200`
5. Check the MCP sidecar in the same revision. If it is unhealthy, `/api/mcp/*` returns
   `mcp_unavailable`; the console and read API should still work.
6. Check PostgreSQL readiness. A failed readiness probe points at the database or the private
   endpoint, not the web tier.
7. If the cause is a bad revision, move traffic back to the previous healthy revision:
   `az containerapp revision list -n ca-<base>-api -g rg-meter-watch-demo -o table`
   `az containerapp ingress traffic set -n ca-<base>-api -g rg-meter-watch-demo --revision-weight <previous>=100`

## Rollback

- Redeploy a known-good commit by running the deploy workflow on that ref:
  `gh workflow run azure-demo.yml --ref <known-good-ref> -f action=deploy`
- Do not change the teardown time to buy time. The teardown is a cost and data-retention control.
- If the environment cannot be recovered quickly, destroy it and record the evidence:
  `gh workflow run azure-demo.yml --ref main -f action=destroy`

## Guardrails

- The public demo must stay `Features:WritesEnabled=false` and `LlmChat:Enabled=false`.
- Never put a model key, write key or confirmation signing key in a workflow log or evidence file.
- Do not expose the MCP sidecar with public ingress. The gateway is the only public MCP surface.
- Keep the five-tool read catalogue in the public demo. Preview/record are local or private-mode
  tools and require the write service key.

## Evidence to capture

- Alert name, start time and the metric chart.
- The failing request or log line, with secrets removed.
- The commit SHA, revision name and the action taken.
- Whether the demo was recovered or destroyed, and the teardown result.
