# Phase 5 evidence: MCP Explorer

- Status: live in the rebuilt demo
- Window: 2026-12-02T20:23:23Z to 2026-12-04T20:23:23Z
- Public URL: https://ca-mw-demo-za1v6b-web.wonderfulbeach-ca8d8773.uksouth.azurecontainerapps.io
- Deployed commit: `8917e8b0068888f14b551dc5ef35e4fc26c78bd6`
- Deploy run: https://github.com/koatedevopskpai/meter-watch-app/actions/runs/46961609162
- ACR: `acrmeterwatchza1v6b`
- Images: `meterwatch-web`, `meterwatch-api`, `meterwatch-mcp` at the commit SHA

## Verifier

[smoke-20261202-203243.md](smoke-20261202-203243.md) — **21/21 checks pass**, including:

| Check | Result |
|---|---|
| MCP catalogue available | PASS — 5 tools |
| MCP chat disabled in public demo | PASS — `chatEnabled=false` |
| MCP read tool returns anomalies | PASS — 2 anomalies |
| MCP transcript hides upstream endpoints | PASS — no internal host or port |
| MCP sidecar present | PASS — `api` and `mcp` containers |

The sidecar has no ingress and no public URL. The only public MCP surface is the allowlisted
`/api/mcp/*` gateway.

## Browser checks

`npm run test:demo` against the live URL:

```text
22 passed, 4 skipped
```

The four skipped checks are the write-form accessibility/responsive checks, which skip when
`/api/config` reports writes disabled.

| Check | Result |
|---|---|
| MCP Explorer desktop renders and runs a tool | PASS |
| JSON-RPC transcript is visible | PASS |
| Private-chat boundary is explained | PASS |
| 375px without horizontal overflow | PASS |
| axe serious/critical violations | PASS |

Screenshots: [desktop](mcp-desktop-1440.png), [375px](mcp-mobile-375.png).
A live `find_abnormal_use` call and its transcript are in [mcp-live-call.json](mcp-live-call.json).

## Private chat

The public demo sets `LlmChat__Enabled=false`; the Explorer shows the chat panel disabled and never
asks for a key. The private path was validated locally against an OpenAI-compatible stub:

```json
{
  "message": "Northgate Court meter E-1001 is 30.9% above its baseline; Riverside Wharf meter W-3002 is 23.1% above.",
  "toolCalls": [
    { "name": "find_abnormal_use", "isError": false, "durationMs": 21 }
  ],
  "usage": { "promptTokens": 145, "completionTokens": 37, "model": "gpt-4o-mini" }
}
```

Local/private configuration:

```powershell
$env:OPENAI_API_KEY = "<key>"
$env:LLMCHAT_ENABLED = "true"
$env:OPENAI_BASE_URL = "https://api.openai.com/v1"   # optional compatible endpoint
$env:OPENAI_MODEL = "gpt-4o-mini"                    # optional
docker compose up -d --build api
```

The provider key stays in the API process; the browser never receives it. The chat loop only exposes
the read-only tools, caps tool calls at six, output at 800 tokens and requests at 50/day.

## Writes

The first MCP build is read-only. The public Explorer explains that phase 5B adds the guarded
`preview_reading` -> `record_reading` flow with a signed confirmation token and audit events. No
write tool is advertised by the MCP server, so there is nothing to disable at the protocol level.

## Teardown

The rebuild re-armed the same Terraform-managed one-time schedule:

- Automation account: `aa-mw-demo-za1v6b` in `rg-meter-watch-tfstate`
- Schedule `teardown-once`, next run **2026-12-04T20:23:00Z**
- Identity: `Contributor` on `rg-meter-watch-demo` only
- The scheduled path was validated end-to-end in phase 4 against a throwaway group

## Implementation notes

- The MCP server is a small .NET 8 JSON-RPC implementation (`initialize`, `tools/list`, `tools/call`,
  `ping`) over stdio and an internal HTTP bridge. The official C# SDK preview pulled
  Microsoft.Extensions 10/11 packages that are unsupported on net8 and failed at runtime; the small
  implementation keeps the API and sidecar on the same runtime.
- The browser gateway is a real MCP client: it sends JSON-RPC `tools/call`, records the request and
  response, and returns the transcript. The UI does not fabricate results.
- The sidecar runs as the second container in the API Container App and costs nothing extra beyond
  the API replica.
