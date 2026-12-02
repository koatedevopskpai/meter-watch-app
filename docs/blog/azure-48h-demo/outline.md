# Blog outline: A 48-hour Azure demo that deletes itself

Status: evidence captured, draft not written
Evidence: [evidence.md](evidence.md) · [smoke-report.md](smoke-report.md) · [screenshots](screenshots)

## Thesis

A portfolio demo should be a real deployment with a hard cost boundary, not a permanently operated
service. This post walks through a 48-hour Azure demo that provisions its own teardown, what the
first real apply exposed, and why "one resource group, one delete" is not enough without an identity
scope and a tested runbook.

## Audience

Platform, SRE and cloud engineers who can build a demo but have not had to make one disposable.

## Structure

1. **The constraint** — public, read-only, 48 hours, roughly $5, one resource group, no stored cloud
   credentials.
2. **The architecture** — Container Apps web + internal API, private PostgreSQL, ACR, Key Vault,
   Log Analytics, OIDC from GitHub.
3. **Teardown as code** — an Azure Automation one-time schedule, a system-assigned identity scoped
   to the demo resource group, and a runbook that deletes the group and waits.
4. **The runbook is the hard part** — MSI token exchange, the full ARM audience, why the URL needs
   `${...}` before `?api-version`, and why the post-delete 403 is success.
5. **Test the timer, not just the script** — a second one-time schedule against a throwaway group;
   the scheduled job must fire, delete the group and complete.
6. **What the plan missed** — the three provider drifts, the revision FQDN trap, the proxy Host trap.
7. **Cost and cleanup** — budget, actuals, state retention, Key Vault purge.
8. **What I would do differently** — deploy the teardown before the first full apply; test the
   scheduled path; make the public URL stable from day one.

## Evidence map

| Claim | Evidence |
|---|---|
| 16/16 smoke checks | `smoke-report.md` |
| Read-only public demo | `{"writesEnabled":false}` in the smoke report; 403 write test |
| 48-hour schedule | `evidence.md` teardown section, `nextRun` |
| Scheduled path works | `evidence.md`, scheduled test job output |
| Real deployment | `screenshots/desktop-1440.png`, `screenshots/mobile-375.png` |
| Cost cap | `evidence.md` budget section and estimate |

## Useful details to quote

- The schedule was 48 hours after the full apply, not after the first targeted apply.
- The Automation identity had `Contributor` on the demo resource group only.
- The test group's role assignment disappeared with the group, so the poll saw 403, not 404.
- The public URL changed with the first revision; the fix was to use the app-level ingress FQDN.

## Follow-up post

[Making MCP reviewable](mcp-follow-up.md) — the MCP Explorer, the gateway/sidecar boundary, and what
it means to let a reviewer exercise an agent surface without giving them a model key.
