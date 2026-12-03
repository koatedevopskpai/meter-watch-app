# ADR 0003: MCP boundary and reviewer-facing Explorer

- Status: Accepted, implemented for phase 5A
- Date: 2026-12-02

## Context

Phase 5 needs an MCP story that a reviewer can inspect. MCP is a client/server protocol, not a
browser feature. Two extremes are wrong:

- A raw public MCP endpoint exposes an unauthenticated tool surface and still requires the reviewer
  to install an MCP client.
- A pre-recorded transcript is easy to stage but proves nothing about the running system.

The public demo is deliberately read-only, anonymous and cheap. The MCP integration must not change
that posture.

## Decision

- Keep the MCP server a thin adapter over the HTTP API. It holds no database credentials and
  reimplements no business rules.
- Support two transports from one codebase: **stdio** for MCP clients and an **internal JSON-RPC
  HTTP bridge** for the demo gateway. The bridge is not a public Streamable HTTP endpoint.
- Run the HTTP transport as an internal sidecar in the API Container App. It has no ingress and is
  reached at `http://localhost:8081`.
- Add an allowlisted API gateway (`/api/mcp/tools`, `/api/mcp/tools/{name}/invoke`) that speaks MCP
  JSON-RPC (`initialize`, `tools/list`, `tools/call`). It completes the lifecycle, derives the
  allowlist from `readOnlyHint`, caches the catalogue, validates tool names and arguments,
  rate-limits anonymous callers and refuses non-read-only tools.
- Add an **MCP Explorer** page to the React console. It lists the live tool catalogue, runs read
  tools, shows the JSON-RPC transcript and keeps a browser-session call log.
- In the public demo, expose the five read tools only. `preview_reading`, `record_reading` and the guarded write flow are 5B; the Explorer shows a Writes note. In 5B, enable the preview -> confirm flow locally.
- The public Explorer is deterministic: reviewers need no model key and the demo has no token
  spend. The same server works with Claude Desktop, OpenCode or MCP Inspector over stdio.
- A **private chat mode** is available when `LlmChatEnabled=true`, using a server-side
  OpenAI-compatible endpoint and key from user-secrets or Key Vault. It exposes only read-only tools,
  caps turns and tokens, and has a daily budget. The public demo keeps it disabled and never asks a
  reviewer for a key.

## Consequences

Positive:

- A reviewer can navigate to the boundary, run a real tool and see the protocol without installing
  anything.
- The raw MCP server stays internal; the public surface is a narrow, allowlisted read-only gateway.
- The MCP process still has no database credentials. The public 5A demo is read-only; 5B adds the
  guarded write path.
- The sidecar shares the API revision and costs nothing extra beyond the API replica.
- The owner can demonstrate a real LLM chat privately without exposing a model key to reviewers.

Negative:

- Adds a second image and process, plus a gateway that must stay in sync with the server's tools.
- A tool call traverses API → MCP sidecar → API, which is more moving parts than a direct call.
- The Explorer can drift from the real client experience if the UI invents its own result shapes.
- Private chat adds a provider dependency and a spend surface that the public demo does not have.
- The daily chat budget is an in-memory counter per replica; it is suitable for a single private
  instance, not a shared public chat. Move it to a shared store before enabling chat broadly.

Mitigations:

- The gateway's transcript comes from the actual MCP JSON-RPC exchange; the UI never fabricates it.
- Tool schemas are fetched from the server, not hard-coded in the browser.
- Contract tests cover the catalogue, error mapping, read-only allowlist and disabled writes.
- The Explorer degrades to `mcp_unavailable` if the sidecar is unhealthy; the rest of the console
  keeps working.
- Chat is off by default, capped per session and per day, and the key is server-side only.
