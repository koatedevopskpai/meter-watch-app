# Blog outline: Making MCP reviewable

Status: planned, follows the phase 5 rebuild
Design: [Phase 5 plan](../../plans/phase-5-mcp.md) · [ADR 0003](../../adr/0003-mcp-boundary-and-explorer.md)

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

## Evidence to capture after the rebuild

- MCP Explorer screenshots at desktop and 375px.
- A live `find_abnormal_use` call with the JSON-RPC transcript.
- A disabled `record_reading` state in the public demo.
- A local preview → confirm write and its audit event.
- The same tool call from an external MCP client (Inspector or Claude Desktop).
- `dotnet test` output for the API, MCP and gateway tests.
