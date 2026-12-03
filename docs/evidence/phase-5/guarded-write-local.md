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
  "readingDate": "2024-03-05",
  "previewValid": true,
  "proposalId": "150649098fa1469f8ee8f585146bda45",
  "recordIsError": false,
  "readingId": "641be9cf-0ee3-4888-bdfd-bb81a3a84578",
  "auditId": "b5c2c739-1cdc-43f4-a06f-cbfb6a6242e9",
  "replayIsError": false,
  "replayReadingId": "641be9cf-0ee3-4888-bdfd-bb81a3a84578",
  "replayAuditId": "b5c2c739-1cdc-43f4-a06f-cbfb6a6242e9",
  "replayIdempotent": true,
  "writeAuditAction": "reading.created",
  "writeAuditActor": "mcp",
  "writeAuditIdempotencyKey": "150649098fa1469f8ee8f585146bda45",
  "sidecarAudit": [
    {
      "tool": "record_reading",
      "status": "ok",
      "actor": "mcp",
      "source": "mcp-http",
      "durationMs": 11,
      "argumentHash": "661a9ecbea03fcb5beb40090ec4173e1d67bff2209689db4ce7bf2f521306941"
    },
    {
      "tool": "record_reading",
      "status": "ok",
      "actor": "mcp",
      "source": "mcp-http",
      "durationMs": 11,
      "argumentHash": "661a9ecbea03fcb5beb40090ec4173e1d67bff2209689db4ce7bf2f521306941"
    }
  ]
}
```

## What this shows

- The preview returned a proposal and a token; the record call accepted only the token.
- The same token produced the same reading id and audit id, with `idempotentReplay=true`.
- The write audit row is `reading.created`; its idempotency key is the proposal id.
- The direct sidecar calls wrote `mcp.tool.called` events with source `mcp-http`, argument hashes and
  latency.
- The actor is `mcp`, assigned by the API from the trusted `X-Client` channel. A caller-supplied
  `X-Actor` is ignored.
- The Explorer gateway path writes a separate `mcp.tool.called` event with source `explorer` and
  actor `public-explorer`; the gateway marks its sidecar requests so the sidecar does not
  double-audit them.

## Limits

- The local stack does not require a write key, so this run does not prove the key gate. That is
  covered by `Write_and_audit_endpoints_require_the_service_key_when_configured`.
- The token was not expired or tampered with in this run. Those are covered by
  `An_expired_confirmation_token_is_rejected`, `A_tampered_confirmation_token_is_rejected` and
  `ConfirmationTokenServiceTests`.
- This is a local synthetic record, not a production write.
