# Blog outline: Making MCP reviewable

Status: live; evidence captured
Design: [Phase 5 plan](../../plans/phase-5-mcp.md) · [ADR 0003](../../adr/0003-mcp-boundary-and-explorer.md)
Evidence: [phase 5](../../evidence/phase-5/README.md)

## Thesis

An MCP integration is only a portfolio asset if a reviewer can inspect the boundary. A raw MCP
server is invisible to a browser; a recorded transcript is indistinguishable from a mock. The
answer is a narrow, allowlisted gateway plus an in-browser MCP Explorer that is a real MCP client.

## Structure

1. **Why "we added MCP" is not a story** — the interesting decisions are the boundary, the tool
   surface and the failure modes.
2. **The boundary** — browser → API gateway → MCP sidecar → API → PostgreSQL; stdio for AI clients,
   Streamable HTTP for the demo.
3. **The Explorer** — tool catalogue, runner, result, JSON-RPC transcript, session log.
4. **What is deliberately missing** — no public raw MCP endpoint, no SQL/shell, no writes in the
   public demo, no LLM chat proxy by default.
5. **The write story** — preview → signed token → confirm, with the token bound to meter and period.
6. **What the reviewer can verify** — run a tool, inspect the transcript, see a disabled write.
7. **What this cost** — one sidecar, scale-to-zero, no model spend for the deterministic path.

## Evidence captured

- [Desktop Explorer](../../evidence/phase-5/mcp-desktop-1440.png) and [375px](../../evidence/phase-5/mcp-mobile-375.png).
- A live `find_abnormal_use` call with the JSON-RPC transcript:
  [mcp-live-call.json](../../evidence/phase-5/mcp-live-call.json).
- A disabled `record_reading`/writes state in the public demo; phase 5B design is in the plan.
- A local preview → confirm write is not part of this build; do not claim it until 5B ships.
- The same tool surface is available over stdio for Inspector/Claude Desktop; the live demo uses the
  internal gateway.
- `dotnet test` for the gateway, tool and chat contracts; Playwright covers the Explorer.
