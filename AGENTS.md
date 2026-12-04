# Agent instructions

Before adding or changing an agent, MCP tool, memory, or write path, read
[docs/agentic-build-applied-to-meter-watch.md](docs/agentic-build-applied-to-meter-watch.md) and
follow the layer gates it describes.

- Model output is untrusted text, not authority.
- The public demo is read-only. Write tools stay behind `Features:WritesEnabled=true`,
  `Features:ExplorerWritesEnabled=true` for the browser, the `preview_reading` ->
  `record_reading` confirmation-token flow, the service-key gate and the transactional audit row.
  Without `Features:AllowUnsafeLocalOverrides` the API refuses to start with writes on and no write
  key. The override is explicit, not environment-name-based, and the Development appsettings file is
  excluded from the container image. Read ADR 0004 before changing that flow.
- Every MCP tool needs a purpose, least-privilege permission, bounded parameters, a typed result and
  an audit event. Explorer, chat and direct sidecar calls write `mcp.tool.called`; do not add a tool
  that bypasses the audit writer.
- Audit actor and correlation id are server-assigned. Do not reintroduce trust in `X-Actor` or
  `X-Correlation-Id`; `X-Client` is only a channel label set by the sidecar or nginx.
- A new table or column used by the API needs a matching grant in `DatabaseRoleProvisioner` and a
  bootstrap rerun. Never grant `UPDATE`/`DELETE` on `audit_events` to the runtime role.
- Keep evidence factual: name the command, the commit, the observed result and any skipped checks.
- Run the PR CI (`.github/workflows/ci.yml`) before proposing a merge. It includes the container
  image scan.
- Do not commit secrets, private data, logs or runtime artefacts.
