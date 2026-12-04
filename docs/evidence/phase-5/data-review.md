# Data-layer review follow-up

- Date: 2026-12-04
- Scope: seeder, bootstrapper, migrations, schema constraints and audit storage
- Status: decimal precision fixed in `5e99e48`; runtime role and audit boundary implemented in `2afe662`, redeployed in `bd13b53`

## Findings

| # | Finding | Disposition |
|---|---|---|
| 1 | The API connects as the PostgreSQL server admin | **Fixed.** [ADR 0005](../../adr/0005-database-runtime-role.md) adds a `meterwatch_app` runtime role; the bootstrap job keeps admin. The API uses the runtime connection. |
| 2 | `audit_events` is append-only by convention only | **Fixed.** The runtime role gets SELECT/INSERT only and an explicit `REVOKE UPDATE, DELETE`; the role-boundary test proves `42501`. |
| 3 | Preview can sign values that the numeric(18,3) column cannot store exactly | **Fixed.** `ReadingLimits` rejects more than three decimal places and values above `999999999999999.999`. The MCP schema publishes the same maximum. |
| 4 | Audit rows grow without bound on the public demo | **Documented.** The demo teardown removes the data. A persistent deployment should add a scheduled retention purge (for example, delete rows older than 30 days) and/or a cap; the audit row itself is bounded because it stores an argument hash, not the arguments. |
| 5 | The seeder checks then inserts, so two concurrent seeders can race | **Documented.** The bootstrap job runs with parallelism 1 and the API has `Seed:Enabled=false` in Azure. If multi-seeder startup is ever allowed, wrap it in a PostgreSQL advisory transaction lock or handle the unique violation as already seeded. Seeded rows intentionally have no audit rows. |

## Finding 3 details

`readings.value` is `numeric(18,3)`. Preview previously accepted any positive decimal, signed it,
and let PostgreSQL round or overflow on insert. The fix:

- `ReadingLimits.Scale = 3`, `ReadingLimits.MaxValue = 999_999_999_999_999.999`.
- Preview rejects a value with a non-zero digit beyond three decimal places.
- Preview rejects a value above the column maximum.
- The MCP `preview_reading` schema publishes `maximum` alongside `minimum`.
- The token is only issued after those checks, so the committed value is the previewed value.

Tests:

- `Preview_rejects_more_than_three_decimal_places`
- `Preview_rejects_a_value_above_the_numeric_column`
- `Preview_accepts_three_decimal_places`
- `Preview_value_schema_has_a_maximum_that_matches_the_storage_column`

## What is solid

- Seeder: deterministic, idempotent in the normal path, values rounded to three decimal places,
  positive, injected `TimeProvider`, month dates never in the future.
- Bootstrapper: database name allow-listed before `create database`; existence check parameterized.
- Schema: `value > 0`, unique `(meter_id, reading_date)`, unique serial number, cascade only inside
  the property/meter/reading hierarchy. `audit_events` has no entity foreign key, which is correct
  for an audit log.
- Idempotency: the filtered unique `idempotency_key` index supports replay-safe writes.
- Audit content: SHA-256 of arguments, truncated actor/source/correlation fields.
- Chat budget: primary key on `day` supports the atomic upsert.
- Migrations: both have working `Down` methods.

## Verified

- `dotnet ef migrations has-pending-model-changes` returned **no changes** since the last migration.
- The Testcontainers suite applies both migrations and seeds the fixture.
- `DatabaseRoleProvisionerTests.Runtime_role_can_run_the_real_queries_and_cannot_tamper` creates a
  fresh database, migrates, seeds and provisions the role, then proves the real SELECT paths, a
  reading insert, the chat-budget upsert, audit insert, password reset, and `42501` for
  audit/reading UPDATE or DELETE and `CREATE TABLE`.
- 105 API tests and 23 MCP tests pass.
- Live deployment `2afe662`: bootstrap completed, the API secret points to
  `postgres-runtime-connection-string`, readiness is healthy and the verifier is 23/23.
- No `permission denied` / `42501` entries appeared in the API traces after the deploy.

## Not verified

- A from-scratch **Azure** deploy was not run; the live deploy was an in-place update. The
  Testcontainers test covers a from-scratch database, migrations, seed and role provisioning.
- The web components remain outside this review.

## Local results

```text
105 API tests passed
23 MCP tests passed
24 web tests passed
```
