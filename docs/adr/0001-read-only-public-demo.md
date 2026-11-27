# ADR 0001: Read-only public demo, writable local environment

- Status: Accepted
- Date: 2026-11-27

## Context

Meter Watch is a portfolio application. It will be deployed to a public URL for a few days so a
reviewer can use it without credentials. The application has a create-reading flow that is central
to demonstrating the database and API, but exposing an unauthenticated write endpoint on a public
URL invites spam, corrupted demo data and a misleading impression of the security posture.

Authentication and tenant isolation are planned but not part of phase 1.

## Decision

Ship one code path with a server-side feature switch:

- `Features:WritesEnabled` defaults to `false`.
- Development, Docker Compose and end-to-end tests set it to `true`.
- The public Azure demo leaves it `false`.
- `POST /api/meters/{id}/readings` returns `403` with a Problem Details body when disabled.
- `GET /api/config` tells the client whether to render the write controls, so the UI does not offer
  an action the server will reject.

The switch is enforced in the API, not only hidden in the UI. An integration test boots the app with
writes disabled and asserts both the `403` and the config response.

## Consequences

Positive:

- The public demo cannot be mutated by anonymous visitors.
- The write path is still real, tested and demonstrable locally or in a recorded walkthrough.
- The switch is a single configuration value, not a fork in the codebase.

Negative:

- A reviewer on the public URL cannot try the create flow. The README and walkthrough must make the
  local path explicit.
- The switch is a temporary substitute for authentication. It must be removed, not multiplied, when
  auth and tenancy land.
