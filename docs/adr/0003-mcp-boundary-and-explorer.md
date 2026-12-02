# ADR 0003: MCP boundary and reviewer-facing Explorer

- Status: Proposed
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
- Support two transports from one codebase: **stdio** for MCP clients and **Streamable HTTP** for the
  demo gateway.
- Run the HTTP transport as an internal sidecar in the API Container App. It has no ingress and is
  reached at `http://localhost:8081`.
- Add an allowlisted API gateway (`/api/mcp/tools`, `/api/mcp/tools/{name}/invoke`) that is a real
  MCP client. It validates tool names and arguments, rate-limits anonymous callers and refuses write
  tools while writes are disabled.
- Add an **MCP Explorer** page to the React console. It lists the live tool catalogue, runs read
  tools, shows the JSON-RPC transcript and keeps a browser-session call log.
- In the public demo, expose read tools and `preview_reading`; render `record_reading` disabled. In
  local mode, enable the preview → confirm write flow.
- Do not put an LLM chat proxy in the public demo. The Explorer is deterministic so reviewers need
  no model key and the demo has no token spend. The same server works with Claude Desktop, OpenCode
  or MCP Inspector over stdio.

## Consequences

Positive:

- A reviewer can navigate to the boundary, run a real tool and see the protocol without installing
  anything.
- The raw MCP server stays internal; the public surface is a narrow, allowlisted read-only gateway.
- The MCP process still has no database credentials, and write confirmation remains a separate,
  local-only path.
- The sidecar shares the API revision and costs nothing extra beyond the API replica.

Negative:

- Adds a second image and process, plus a gateway that must stay in sync with the server's tools.
- A tool call traverses API → MCP sidecar → API, which is more moving parts than a direct call.
- The Explorer can drift from the real client experience if the UI invents its own result shapes.

Mitigations:

- The gateway's transcript comes from the real MCP session; the UI never fabricates it.
- Tool schemas are fetched from the server, not hard-coded in the browser.
- Contract tests cover the catalogue, error mapping, allowlist and disabled writes.
- The Explorer degrades to `mcp_unavailable` if the sidecar is unhealthy; the rest of the console
  keeps working.
