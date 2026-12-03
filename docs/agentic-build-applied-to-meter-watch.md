# Applying the layered AI agent template to Meter Watch

- Shared source: `C:\Users\koate\development\agentic-engineering-standards\ai-agents\layered-ai-agent-build-template.md` (local-only, tag `v1.0.0`)
- Date: 2026-12-03
- Status: roadmap; phase 5A is read-only, phase 5B covers writes and approval

This section was moved out of the shared template so the standard stays project-neutral.

## Applying this to Meter Check / Meter Watch

1. Keep the current local, synthetic meter log as the deterministic Layer 0 baseline.
2. Add a read-only assistant that explains recorded consumption from approved synthetic site/meter records.
3. Add proposed anomaly follow-up actions, never automatic messages or work orders.
4. Require a property manager to approve an exact proposal before any write or notification.
5. If documents or meter photos are added, preserve field locations and send uncertain readings to review.
6. Add scoped, consented preferences only when they improve the manager's experience.
7. Add evaluations for missing readings, implausible readings, wrong-site access, stale evidence, duplicate proposals, refusal, and rollback.