# Live rate-limit verification

- Date: 2026-12-04
- Deployed commit: `94c0307`
- Scope: confirm that the rate limiter keys on the forwarded client, not the shared proxy peer
- Client IPs are redacted in this record

## Method

1. Temporarily set the API to one replica (`--min-replicas 1 --max-replicas 1`) so replica-level
   buckets cannot mask the result.
2. Wait for a fresh one-minute window.
3. Send 301 concurrent `GET /api/config` requests from one client.
4. Immediately send one `GET /api/config` request from the web container (`az containerapp exec`
   + `wget`), which egresses from a different address.
5. Restore the API to `--min-replicas 0 --max-replicas 2`.

## Before the CGNAT fix

The temporary diagnostic headers showed the chain:

```text
X-Forwarded-For: <client>, 100.100.0.193, 100.100.0.203
Resolved remote:  ::ffff:100.100.0.245 (or .193, varying)
```

`100.100.0.0/10` is Azure/CGNAT space and was not in `KnownNetworks`, so the middleware stopped at
the ingress address. The resolved key changed between requests and the result was:

```text
301 x 200, 0 x 429
```

## After the CGNAT fix

`100.64.0.0/10` and `::ffff:100.64.0.0/106` are now trusted. The result from the first client was:

```text
300 x 200, 1 x 429
```

The second source (web-container egress) returned `200` while the first client was limited. That
shows the limiter keyed on the forwarded client rather than the shared ingress.

## Caveats

- The limiter is in-memory per API replica. The test used one replica; with the normal two replicas a
  client can get up to two bucket windows. A distributed limiter is future work.
- The temporary scale change was restored to the Terraform values (`min=0`, `max=2`).
- The diagnostic response headers were removed in `94c0307`.
- The public client IP is not recorded here.
