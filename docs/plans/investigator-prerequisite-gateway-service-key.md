# Prerequisite ticket: MCP gateway service identity

- Status: implemented and deployed in `2587f51`; key unset, so the public path is unchanged.
- Applies to: Meter Watch (API), not the Investigator
- Blocks: any deployed live Investigator run; not phase 1 local
- Parent plan: [investigator.md](investigator.md)

## 1. Why

The Investigator will call `POST /api/mcp/tools/{name}/invoke` over the internal ingress. Today:

- `ActorFrom` always returns `public-explorer`, and the invoke audit source is hard-coded `explorer`
  (`McpEndpoints.cs:87,193-203,311`). Investigator calls would be indistinguishable from the public
  Explorer in the audit trail.
- Both the global `/api` limiter (300/min) and the `"mcp"` policy (120/min) partition on the client
  IP (`Program.cs:85-113`, `McpRateLimitKey.cs`). A service run shares a bucket with the Explorer and
  can throttle the demo or be throttled by it.

The fix is an **identity**, not an access gate. The public Explorer must keep listing and invoking
read tools without a key.

## 2. Scope

- `Features:InvestigatorServiceKey` (string, default empty).
- `Security/ServiceIdentity.cs`:
  - reads **only** `Authorization: Bearer <key>`;
  - `Matches(context, expected)` returns a boolean and never throws or logs;
  - `Authenticate(context, expected)` returns `None | Valid | Invalid` for the endpoint;
  - shares the constant-time comparison with `ApiKeyAuth` (make `FixedTimeEquals` internal) or copies
    the ten lines. Do not call `ApiKeyAuth.IsAuthorized`: it checks `X-Api-Key` first and nginx
    injects the write key there.
- `FeatureGuard.Validate`: if the key is non-empty and shorter than 32 characters, fail startup.
  Check **before** the `AllowUnsafeLocalOverrides` early return, so a local override cannot bypass it.
- `MapPost /tools/{name}/invoke`:
  - `Invalid` -> `401` with a generic detail, before any tool call;
  - `Valid` -> actor `investigator`, source `investigator`;
  - `None` -> unchanged `public-explorer` / `explorer`;
  - pass the source into `ToolCallAudit` instead of the literal. The audit columns are actor 120 and
    source 32 characters (`MeterWatchDbContext.cs:85,92`); `investigator` fits and no allowlist
    exists in `DatabaseAuditWriter`.
- Rate limiting: a boolean `IsInvestigator(context)` in the partition functions; no throwing or
  logging.
  - Global `/api`: `api:investigator` with `ServiceApiPermitLimit` (default 600/min).
  - `"mcp"` policy: `mcp:investigator` with `ServiceMcpPermitLimit` (default 300/min).
  - Public partitions keep `api:<ip>` / `mcp:<ip>` at 300/120.
- Config and secrets:
  - `appsettings.json` defaults: key empty, service limits above.
  - Compose: `Features__InvestigatorServiceKey: ${METERWATCH_INVESTIGATOR_SERVICE_KEY:-}`.
  - `.env.example`: `METERWATCH_INVESTIGATOR_SERVICE_KEY=` with a comment; no real value.
  - Terraform: variable + Key Vault secret + Container App secret/env, defaulting to empty so the
    read-only demo is unchanged. Create the secret only when the variable is set.
  - Never log the key, put it in an error detail, a case file or a recording.

## 3. Behaviour

| Configuration | Request | Result |
|---|---|---|
| Key set | valid Bearer | 200; actor/source `investigator`; service bucket |
| Key set | wrong Bearer | 401; no tool call |
| Key set | no Authorization | 200; `public-explorer`; public bucket |
| Key unset | any Bearer | 200; public behaviour; header ignored |
| Key unset | no Authorization | 200; public behaviour |
| Key shorter than 32 | startup | refuse to start |

`GET /api/mcp/tools` is unchanged and ungated. The REST oracle reads (`/api/properties`,
`/api/anomalies`) are unchanged and unauthenticated; the key protects the discovery and attribution
of `invoke`, not the whole API.

## 4. Tests

1. Valid key -> the audit row actor and source are `investigator`.
2. Wrong key -> `401`; the tool is not invoked.
3. No key -> the existing `public-explorer` / `explorer` row is unchanged.
4. Key unset + Bearer header -> the request behaves as public and is not rejected.
5. A service burst consumes the service bucket; a public request still succeeds.
6. A public burst consumes the public bucket; a service request still succeeds.
7. `FeatureGuard` rejects a short key, including with `AllowUnsafeLocalOverrides=true`.
8. An audit query returns investigator rows; no query or UI assumes only
   `public-explorer`/`private-chat`/`sidecar` actors.
9. A valid service key does **not** authorize a write: a `preview_reading` invoke with the service key
   and no write key is `401`/`403`, and the write key check still runs. The read identity must not be
   a second write credential.

For 5 and 6, configure a low limit (for example 5/min) in the test factory so the partition is
observable without 300 requests.

## 5. Non-goals

- No key requirement on `GET /tools`.
- No authentication for the REST read endpoints.
- No user identity or RBAC; this is a shared service key.
- No change to the write key, explorer gate, proxy-write marker or chat key.
- No managed rate limiter; the existing in-memory limiter stays per replica.

## 6. Rollout and evidence

- One PR, separate from the Investigator work.
- Run the full PR CI. Update `docs/evidence/phase-5/security-review.md` with the new identity and the
  test names; note the per-replica limit.
- The public demo stays unchanged with the key unset; no deploy is required to prove the default.
- A deployed live Investigator run waits until this is merged and the key is in Key Vault.

## 7. Acceptance

- The seven behaviour cases above pass.
- A short key refuses startup.
- The audit trail distinguishes `investigator` from `public-explorer`.
- A service burst and a public burst do not drain each other's buckets.
- No secret is logged, committed or echoed; Gitleaks is clean.
