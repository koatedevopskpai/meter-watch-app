# Local guarded-write evidence

- Date: 2026-12-03
- Stack: `docker compose` with `Features:WritesEnabled=true`, a development confirmation signing
  key, and no required write key
- Scope: local/private mode only; the public demo keeps writes off
- Token values are omitted from this record

## Flow exercised

1. `initialize` and `notifications/initialized` against the MCP sidecar.
2. `tools/call preview_reading` for `E-1003`, date `2024-03-04`, value `5000`.
3. `tools/call record_reading` with only the returned token.
4. Repeat `record_reading` with the same token.
5. Read `/api/audit/events` for the write and the tool calls.
6. Invoke `find_abnormal_use` through the API gateway and read its audit event.

## Observed result

```json
{
  "meter": "E-1003",
  "readingDate": "2024-03-04",
  "previewValid": true,
  "proposalId": "72616534a21c4d4090cdb23c3c6a77f7",
  "expiresAt": "2026-12-03T16:00:09.6901733+00:00",
  "recordIsError": false,
  "readingId": "6c1a2595-7c1b-4d26-adba-78bb26d3f623",
  "auditId": "122666b2-a16f-4526-a6b6-6b9c440491ae",
  "replayIsError": false,
  "replayReadingId": "6c1a2595-7c1b-4d26-adba-78bb26d3f623",
  "replayAuditId": "122666b2-a16f-4526-a6b6-6b9c440491ae",
  "replayIdempotent": true,
  "writeAuditAction": "reading.created",
  "writeAuditActor": "mcp-local",
  "writeAuditIdempotencyKey": "72616534a21c4d4090cdb23c3c6a77f7",
  "sidecarAudit": [
    {
      "tool": "record_reading",
      "status": "ok",
      "actor": "mcp-local",
      "source": "mcp-http",
      "durationMs": 8,
      "argumentHash": "e7d412e3b3ee3b328788dbee6df82048196dabcdb1a129e9df3ae5de98152e76"
    },
    {
      "tool": "record_reading",
      "status": "ok",
      "actor": "mcp-local",
      "source": "mcp-http",
      "durationMs": 9,
      "argumentHash": "e7d412e3b3ee3b328788dbee6df82048196dabcdb1a129e9df3ae5de98152e76"
    }
  ],
  "gatewayAudit": [
    {
      "tool": "find_abnormal_use",
      "status": "ok",
      "actor": "public-explorer",
      "source": "explorer",
      "durationMs": 7,
      "argumentHash": "dd7088bd3146b81d62ab11664614420db81aa5e7ff4893333188b55baa5d6e18"
    }
  ],
  "gatewayAnomalies": 2
}
```

## What this shows

- The preview returned a proposal and a token; the record call accepted only the token.
- The same token produced the same reading id and audit id, with `idempotentReplay=true`.
- The write audit row is `reading.created`, actor `mcp-local`, and its idempotency key is the proposal
  id.
- The direct sidecar calls wrote `mcp.tool.called` events with source `mcp-http`, actor `mcp-local`,
  argument hashes and latency.
- The Explorer gateway call wrote a separate `mcp.tool.called` event with source `explorer`, actor
  `public-explorer`; the gateway marks its sidecar requests so the sidecar does not double-audit them.

## Limits

- The local stack does not require a write key, so this run does not prove the key gate. That is
  covered by `Write_and_audit_endpoints_require_the_service_key_when_configured`.
- The token was not expired or tampered with in this run. Those are covered by
  `An_expired_confirmation_token_is_rejected`, `A_tampered_confirmation_token_is_rejected` and
  `ConfirmationTokenServiceTests`.
- This is a local synthetic record, not a production write.
