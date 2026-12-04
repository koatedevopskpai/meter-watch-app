# Security review follow-up

- Date: 2026-12-04
- Deployed: `6cc4541` — https://github.com/koatedevopskpai/meter-watch-app/actions/runs/47360594292
- Scope: the review findings on the write boundary, audit, rate limiting, images, evidence, CI and
  local configuration

## Findings and fixes

| # | Finding | Fix | Evidence |
|---|---|---|---|
| 1 | Explorer invoke did not check a write key or a separate gate; nothing stopped a public deployment with writes on | `Features:ExplorerWritesEnabled` (default false) is a second gate for the browser; invoke returns `403` when off and `401` when the write key is required but missing. Without the explicit override the API refuses to start with `WritesEnabled=true` and `RequireWriteKey=false`. The demo Terraform validates `writes_enabled=false`. The sidecar sends `X-Api-Key` on preview/record. `ForwardLimit=null` walks the ingress -> nginx -> API chain instead of stopping at the ingress. | `Explorer_write_tools_are_denied_when_the_explorer_gate_is_off`, `Explorer_write_tools_require_the_write_key_when_the_gate_is_on`, `Does_not_list_write_tools_when_the_explorer_gate_is_off`, `Preview_and_record_send_the_service_key_to_the_api`, `Two_trusted_proxy_hops_resolve_the_client_address_for_the_rate_limit` |
| 2 | Audit actor and correlation id were caller-controlled; proxy key injection was only documented | Explorer writes actor `public-explorer` and uses `TraceIdentifier`. Direct writes use the trusted `X-Client` channel label (`mcp` or `web`) and `TraceIdentifier`. The sidecar audit endpoint assigns the actor server-side. `X-Actor` and `X-Correlation-Id` are ignored. The proxy strips `X-Api-Key` from `/api/audit/`. `Features:ProxyWriteKeyEnabled` records proxy injection; the API refuses it unless `Features:AllowUnsafeLocalOverrides` is true. Nginx marks proxied writes with `X-Proxy-Write-Key`; the API rejects that marker unless the flag is on. | `Write_audit_actor_comes_from_the_client_label_not_the_actor_header`, `A_sidecar_tool_call_writes_an_audit_event_with_a_server_assigned_actor`, `Proxy_injection_is_rejected_without_the_explicit_override`, `Proxy_write_header_is_rejected_when_proxy_injection_is_disabled`, `Proxy_write_header_is_allowed_when_proxy_injection_is_enabled` |
| 3 | Rate limit was one shared bucket behind the proxy | `ForwardLimit=null` walks the whole trusted chain; `KnownNetworks` includes the Azure CGNAT range (`100.64.0.0/10`), private IPv6 and IPv4-mapped private ranges. The limiter keys on the forwarded client. Live check on one replica: 300 x 200 + 1 x 429 for one client, and a second source got 200. | `Forwarded_client_addresses_get_separate_rate_limit_buckets`, `Two_trusted_proxy_hops_resolve_the_client_address_for_the_rate_limit`, `Carrier_grade_nat_proxy_hops_are_trusted`, [rate-limit-live.md](rate-limit-live.md) |
| 4 | MCP and web images ran as root | MCP uses `USER $APP_UID`; web uses `nginxinc/nginx-unprivileged` and runs as `nginx` on port 8080. CI checks the image user. | `container-scan` non-root step |
| 5 | Real subscription and network identifiers in committed evidence | Redacted the subscription id and NIC GUID; added a data-hygiene note. Synthetic meter/property ids remain. | `docs/blog/azure-48h-demo/evidence.md` |
| 6 | CI gaps | Added Playwright e2e, CodeQL, Gitleaks, a NuGet vulnerability audit, a non-root check and Trivy `CRITICAL,HIGH`. Dependabot now proposes non-runtime NuGet majors, including Swashbuckle. | `.github/workflows/ci.yml`, `.github/dependabot.yml` |
| 7 | Local connection fallback, exposed Compose ports, disposed JSON document, “single-use” wording | Production requires `ConnectionStrings:MeterWatch`; Compose binds ports to `127.0.0.1`; the empty arguments document is disposed; the token is described as idempotent/replay-safe. | `Program.cs`, `docker-compose.yml`, `McpEndpoints.cs`, README/ADR |
| 8 | The web tier sent no browser security headers | nginx sends a same-origin CSP, `nosniff`, `DENY` framing, `no-referrer`, a permissions policy and HSTS, all with `always`; `server_tokens off`. | `nginx.test.ts`, `Security headers present` and `Server version hidden` in the live verifier |
| 9 | The MCP gateway had one audit actor and one shared rate-limit bucket for every caller | An optional service key identifies the Investigator on `invoke`: actor/source `investigator`, its own `api:investigator`/`mcp:investigator` partitions, 32-character minimum. The public Explorer path is unchanged, and the key never authorizes writes. | `A_valid_key_is_audited_as_the_investigator`, `A_wrong_key_is_rejected_without_a_tool_call`, `No_key_keeps_the_public_actor`, `An_unset_key_ignores_a_bearer_header`, `A_service_key_does_not_authorize_a_write_tool`, `A_service_burst_does_not_drain_the_public_bucket`, `A_public_burst_does_not_drain_the_service_bucket`, `A_short_service_key_is_rejected_even_with_the_local_override` |

## Gateway service identity

- `Features:InvestigatorServiceKey` is optional; when set it must be at least 32 characters.
- It is read only from `Authorization: Bearer`; `X-Api-Key` is ignored for this identity so nginx's
  write-key injection cannot be confused with it.
- A match sets actor and source to `investigator` on the invoke audit; a mismatch is `401` before the
  tool call; an absent key keeps `public-explorer` / `explorer`.
- The global `/api` limiter and the `"mcp"` policy get `api:investigator` / `mcp:investigator`
  partitions (`ServiceApiPermitLimit` 600, `ServiceMcpPermitLimit` 300).
- The key never authorizes a write; `preview_reading` still requires the write key.
- The limiter is in-memory per replica; the demo runs one.
- The local default is key unset. Compose and `.env.example` carry the variable; Terraform creates
  the Key Vault secret only when the variable is non-empty.

## Browser security headers

`web/nginx.conf.template` sets these at server scope, so they cover static files, `/api` and `/health`:

| Header | Value |
|---|---|
| `Content-Security-Policy` | `default-src 'self'; base-uri 'self'; connect-src 'self'; font-src 'self'; form-action 'self'; frame-ancestors 'none'; img-src 'self' data:; manifest-src 'self'; object-src 'none'; script-src 'self'; style-src 'self'` |
| `X-Content-Type-Options` | `nosniff` |
| `X-Frame-Options` | `DENY` |
| `Referrer-Policy` | `no-referrer` |
| `Permissions-Policy` | `camera=(), geolocation=(), microphone=()` |
| `Strict-Transport-Security` | `max-age=31536000` |

- The policy has no `unsafe-inline` or `unsafe-eval`. The built app is a single external module
  script, one external stylesheet, same-origin fetches and no inline styles, so it does not need
  either.
- `always` keeps the headers on error responses. Verified locally: the nginx image served them on a
  `200` from `/` and on a `502` from a dead `/api` upstream.
- `nginx.test.ts` pins the directives and fails if a header loses `always` or gains an unsafe
  source. The live verifier fails if a header is missing or the version banner returns.
- `tests/e2e/tests/security-headers.spec.ts` runs in the Compose suite, where nginx is also the web
  tier, and in the demo suite. A hand-run check against the bare vite dev server would not see the
  headers, so those assertions belong with the containerised runs.
- nginx drops the inherited `add_header` set in a location that defines its own. `nginx.test.ts`
  asserts that no location block does, so a future header cannot silently remove the set.
- Deployed `bd13b53`: the live responses carry every header, including on a `404`, and the browser
  console stayed empty. The verifier is 26/26 and the demo suite is 28 passed, 4 skipped.

## Guard verification

- The built API image contains only `/app/appsettings.json`; `appsettings.Development.json` is
  excluded by `.dockerignore`.
- `appsettings.Development.json` no longer sets `AllowUnsafeLocalOverrides`; `launchSettings.json`
  sets it for `dotnet run`, and Compose sets it explicitly.
- Running the image with `ASPNETCORE_ENVIRONMENT=Development`, `Features__WritesEnabled=true` and no
  override exits with `Features:WritesEnabled requires Features:RequireWriteKey`.
- Adding `Features__AllowUnsafeLocalOverrides=true` starts the app. The guard is explicit, not
  environment-name-based.
- The base `appsettings.json` no longer contains a connection string. A production container without
  `ConnectionStrings__MeterWatch` fails at startup instead of trying localhost.

## Residual limits

- The service key is shared-secret authentication, not user identity or RBAC.
- The guards use an explicit `Features:AllowUnsafeLocalOverrides` flag, not the environment name.
  The Development appsettings file is excluded from the container image, so a deployment named
  `Development` does not load the local override.
- `ExplorerWritesEnabled` must not be enabled on a publicly reachable web tier. The nginx-injected
  key is an operator convenience for local/private use. The `X-Proxy-Write-Key` check rejects
  proxied writes when the API flag is off, but a direct internal caller that holds the key can still
  omit the marker.
- The Terraform validation proves the demo module cannot enable writes, but a different module could
  still make a different choice.
- The audit `X-Client` label is a channel marker, not proof of a named actor. A holder of the shared
  write key can still choose the `mcp` label.
- The rate limiter is in-memory per API replica. With two replicas the effective limit can be up to
  twice the configured window; a distributed limiter is future work. The live probe used one replica
  to isolate the forwarded-key behaviour.
- The redacted identifiers remain in git history; Azure subscription IDs are identifiers, not
  credentials, but history rewriting would be required to remove them completely.
- CodeQL, Gitleaks and the e2e job run on GitHub-hosted runners; their results are CI evidence, not a
  substitute for a live penetration test.
- The CSP is same-origin only. A future third-party script, font, analytics call or inline style
  needs an explicit policy change; the browser blocks it otherwise. CSP reduces injection impact but
  does not replace output encoding, and the app still has no HTML sinks.

## Local commands

```text
dotnet test MeterWatch.sln --configuration Release
cd web && npm run build && npm test
cd tests/e2e && npm test
terraform -chdir=infra/terraform/environments/demo validate
```

Observed on 2026-12-04:

- 105 API, 23 MCP server, 24 web tests pass.
- Playwright: 32 passed, 4 skipped locally; 28 passed, 4 skipped against the live demo.
- Verifier: 26/26 after a transient liveness timeout on the first run.
- API/MCP/web HIGH+CRITICAL scans: clean after the base-image and package updates.
- Image users: `1654`, `1654`, `nginx`.
- CI: dotnet, web, terraform, e2e, container-scan, secret-scan and CodeQL all pass.
