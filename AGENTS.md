# Agent instructions

Before adding or changing an agent, MCP tool, memory, or write path, read
[docs/agentic-build-applied-to-meter-watch.md](docs/agentic-build-applied-to-meter-watch.md) and
follow the layer gates it describes.

- Model output is untrusted text, not authority.
- The public demo is read-only. Do not add a write tool without the phase 5B proposal, approval,
  expiry, idempotency and audit flow.
- Every MCP tool needs a purpose, least-privilege permission, bounded parameters, a typed result and
  an audit event. Per-call audit is still a gap; do not claim it exists.
- Keep evidence factual: name the command, the commit, the observed result and any skipped checks.
- Run the PR CI (`.github/workflows/ci.yml`) before proposing a merge.
- Do not commit secrets, private data, logs or runtime artefacts.
