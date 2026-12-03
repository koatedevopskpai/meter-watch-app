import { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import {
  api,
  ApiError,
  type McpCall,
  type McpCatalogue,
  type McpChatResult,
  type McpTool,
  type PropertySummary,
} from '../api';

interface SessionEntry {
  tool: string;
  status: string;
  durationMs: number;
}

interface ChatEntry {
  role: 'user' | 'assistant';
  content: string;
  abstain?: boolean;
  sources?: McpChatResult['sources'];
  toolCalls?: McpChatResult['toolCalls'];
}

function readConfirmationToken(value: unknown): string | null {
  if (typeof value !== 'object' || value === null || !('confirmationToken' in value)) {
    return null;
  }

  const token = (value as { confirmationToken?: unknown }).confirmationToken;
  return typeof token === 'string' ? token : null;
}

function summarizeResult(call: McpCall): string {
  const structured = call.result.structuredContent as Record<string, unknown> | undefined;
  if (structured) {
    if (Array.isArray(structured.meters)) {
      return `${structured.meters.length} meter(s) returned.`;
    }

    if (typeof structured.count === 'number') {
      return `${structured.count} result(s) returned.`;
    }

    if (typeof structured.properties === 'number' && typeof structured.anomalies === 'number') {
      return `${structured.properties} properties, ${structured.anomalies} anomalies.`;
    }
  }

  return call.result.content[0]?.text ?? `${call.tool} completed.`;
}

export function McpExplorer() {
  const [catalogue, setCatalogue] = useState<McpCatalogue | null>(null);
  const [properties, setProperties] = useState<PropertySummary[]>([]);
  const [selected, setSelected] = useState('find_abnormal_use');
  const [args, setArgs] = useState('{}');
  const [call, setCall] = useState<McpCall | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [loading, setLoading] = useState(true);
  const [busy, setBusy] = useState(false);
  const [showTranscript, setShowTranscript] = useState(false);
  const [session, setSession] = useState<SessionEntry[]>([]);
  const [chat, setChat] = useState<ChatEntry[]>([]);
  const [chatInput, setChatInput] = useState('');
  const [chatBusy, setChatBusy] = useState(false);
  const resultRef = useRef<HTMLDivElement | null>(null);

  const load = useCallback(async () => {
    const [nextCatalogue, nextProperties] = await Promise.all([
      api.mcpTools(),
      api.properties(),
    ]);
    setCatalogue(nextCatalogue);
    setProperties(nextProperties);
    setSelected((current) =>
      nextCatalogue.tools.some((tool) => tool.name === current)
        ? current
        : nextCatalogue.tools[0]?.name ?? current,
    );
  }, []);

  useEffect(() => {
    let cancelled = false;

    load()
      .catch((caught: unknown) => {
        if (!cancelled) {
          setError(
            caught instanceof ApiError && caught.status === 503
              ? 'The MCP sidecar is not available in this environment.'
              : caught instanceof Error
                ? caught.message
                : 'Could not load the MCP catalogue.',
          );
        }
      })
      .finally(() => {
        if (!cancelled) {
          setLoading(false);
        }
      });

    return () => {
      cancelled = true;
    };
  }, [load]);

  const selectedTool = useMemo(
    () => catalogue?.tools.find((tool) => tool.name === selected) ?? null,
    [catalogue, selected],
  );

  async function sampleArgsFor(toolName: string): Promise<Record<string, unknown> | null> {
    if (toolName === 'get_property') {
      const property = properties[0];
      return property ? { propertyId: property.id } : null;
    }

    if (toolName === 'get_meter_readings') {
      const property = properties[0];
      if (!property) {
        return null;
      }

      const detail = await api.property(property.id);
      const meter = detail.meters[0];
      return meter ? { meterId: meter.id, take: 5 } : null;
    }

    return {};
  }

  async function runToolWith(toolName: string, toolArgs: Record<string, unknown>) {
    setError(null);
    setBusy(true);

    try {
      const result = await api.invokeMcpTool(toolName, toolArgs);
      setCall(result);
      setSession((current) =>
        [
          {
            tool: result.tool,
            status: result.isError ? 'tool error' : 'ok',
            durationMs: result.durationMs,
          },
          ...current,
        ].slice(0, 10),
      );

      window.setTimeout(() => {
        resultRef.current?.scrollIntoView({ behavior: 'smooth', block: 'start' });
      }, 60);
    } catch (caught) {
      setCall(null);
      setError(
        caught instanceof ApiError
          ? `MCP call failed (HTTP ${caught.status}). ${caught.detail ?? ''}`.trim()
          : caught instanceof Error
            ? caught.message
            : 'MCP call failed.',
      );
    } finally {
      setBusy(false);
    }
  }

  async function selectTool(tool: McpTool) {
    if (busy) {
      return;
    }

    setSelected(tool.name);
    setCall(null);
    setShowTranscript(false);
    setError(null);

    // Write-flow tools need explicit arguments. Read tools run immediately with seeded data so a
    // reviewer sees a real result on the first click.
    if (!tool.readOnly || tool.name === 'preview_reading') {
      setArgs('{}');
      return;
    }

    setBusy(true);
    try {
      const sample = await sampleArgsFor(tool.name);
      if (!sample) {
        setArgs('{}');
        setError('No seeded sample is available for this tool.');
        return;
      }

      setArgs(JSON.stringify(sample, null, 2));
      await runToolWith(tool.name, sample);
    } catch (caught) {
      setError(caught instanceof Error ? caught.message : 'Could not load a sample.');
    } finally {
      setBusy(false);
    }
  }

  async function loadSample() {
    if (!selectedTool) {
      return;
    }

    setError(null);
    try {
      const sample = await sampleArgsFor(selectedTool.name);
      if (!sample) {
        setError('No seeded sample is available for this tool.');
        return;
      }

      setArgs(JSON.stringify(sample, null, 2));
    } catch (caught) {
      setError(caught instanceof Error ? caught.message : 'Could not load a sample.');
    }
  }

  async function runTool() {
    if (!selectedTool || busy) {
      return;
    }

    let parsed: Record<string, unknown>;
    try {
      parsed = JSON.parse(args || '{}') as Record<string, unknown>;
    } catch {
      setError('Arguments must be valid JSON.');
      return;
    }

    await runToolWith(selectedTool.name, parsed);
  }

  async function sendChat() {
    const content = chatInput.trim();
    if (!content || !catalogue?.chatEnabled) {
      return;
    }

    const next: ChatEntry[] = [...chat, { role: 'user', content }];
    setChat(next);
    setChatInput('');
    setChatBusy(true);
    setError(null);

    try {
      const result = await api.mcpChat(
        next.map((entry) => ({ role: entry.role, content: entry.content })),
      );
      setChat((current) => [
        ...current,
        {
          role: 'assistant',
          content: result.message,
          abstain: result.abstain,
          sources: result.sources,
          toolCalls: result.toolCalls,
        },
      ]);
    } catch (caught) {
      setError(
        caught instanceof ApiError
          ? `Chat failed (HTTP ${caught.status}). ${caught.detail ?? ''}`.trim()
          : caught instanceof Error
            ? caught.message
            : 'Chat failed.',
      );
    } finally {
      setChatBusy(false);
    }
  }

  const resultText = call
    ? call.result.structuredContent
      ? JSON.stringify(call.result.structuredContent, null, 2)
      : call.result.content.map((item) => item.text).join('\n')
    : '';

  return (
    <section className="mcp" aria-labelledby="mcp-title">
      <header className="mcp-header">
        <div>
          <p className="mcp-eyebrow">Model Context Protocol</p>
          <h2 id="mcp-title">MCP Explorer</h2>
          <p className="muted">
            A live MCP client in the browser. It calls the read-only tools through the API
            gateway; the MCP process has no database credentials.
          </p>
        </div>
        <span className="badge badge-readonly">
          {catalogue?.chatEnabled ? 'MCP · chat on' : 'MCP · read-only'}
        </span>
      </header>

      <div className="mcp-flow" aria-label="MCP request path">
        <span>Browser</span>
        <span aria-hidden="true">→</span>
        <span>API gateway</span>
        <span aria-hidden="true">→</span>
        <span>MCP sidecar</span>
        <span aria-hidden="true">→</span>
        <span>Meter Watch API</span>
        <span aria-hidden="true">→</span>
        <span>PostgreSQL</span>
      </div>

      {error && (
        <div className="error-banner" role="alert">
          <span>{error}</span>
          <button type="button" className="link-button" onClick={() => setError(null)}>
            Dismiss
          </button>
        </div>
      )}

      {loading && <p className="muted">Loading the MCP catalogue…</p>}

      {!loading && catalogue && (
        <div className="mcp-grid">
          <aside className="mcp-panel" aria-label="MCP tools">
            <div className="mcp-panel-head">
              <h3>Tools</h3>
              <span className="count">{catalogue.tools.length}</span>
            </div>
            <p className="muted small mcp-hint">
              Click a read tool to run it with seeded data. Write-flow tools need explicit arguments.
            </p>
            <div className="mcp-tool-list">
              {catalogue.tools.map((tool) => (
                <button
                  key={tool.name}
                  type="button"
                  className={`mcp-tool${selected === tool.name ? ' selected' : ''}`}
                  onClick={() => {
                    void selectTool(tool);
                  }}
                  disabled={busy}
                >
                  <span className="mcp-tool-name">{tool.name}</span>
                  <span className="mcp-tool-description">{tool.description}</span>
                  <span className="mcp-tool-badge">
                    {tool.readOnly ? 'read-only' : tool.destructive ? 'write' : 'action'}
                  </span>
                </button>
              ))}
            </div>

            <div className="mcp-write-note">
              <strong>Writes</strong>
              <p>
                {catalogue.writesEnabled
                  ? 'Writes are enabled. Preview a reading, then run record_reading with the token. Every write is audited.'
                  : 'Writes are disabled in the public demo. The preview -> confirm write flow is available only in local or private mode.'}
              </p>
            </div>
          </aside>

          <div className="mcp-column">
            <div className="mcp-panel">
              <div className="mcp-panel-head">
                <h3>Run a tool</h3>
                <span className="muted small">{catalogue.server.transport}</span>
              </div>

              <label className="mcp-field">
                <span>Tool</span>
                <input value={selected} readOnly />
              </label>

              <label className="mcp-field">
                <span>Arguments (JSON)</span>
                <textarea
                  value={args}
                  onChange={(event) => setArgs(event.target.value)}
                  rows={6}
                  spellCheck={false}
                />
              </label>

              <div className="mcp-actions">
                <button type="button" className="mcp-primary" onClick={runTool} disabled={busy}>
                  {busy ? 'Running…' : 'Run tool'}
                </button>
                <button type="button" className="mcp-secondary" onClick={loadSample} disabled={busy}>
                  Load sample
                </button>
              </div>

              <div className="mcp-session" aria-label="Session log">
                <h4>Session</h4>
                {session.length === 0 ? (
                  <p className="muted small">No calls yet.</p>
                ) : (
                  <ul>
                    {session.map((entry, index) => (
                      <li key={`${entry.tool}-${index}`}>
                        <code>{entry.tool}</code>
                        <span>{entry.status}</span>
                        <span>{entry.durationMs} ms</span>
                      </li>
                    ))}
                  </ul>
                )}
              </div>
            </div>

            {call && (
              <div className="mcp-panel mcp-result-panel mcp-result-anchor" ref={resultRef}>
                <div className="mcp-panel-head">
                  <h3>Result</h3>
                  <span className={call.isError ? 'mcp-status error' : 'mcp-status ok'}>
                    {call.isError ? 'tool error' : 'ok'} · {call.durationMs} ms
                  </span>
                </div>
                <p
                  className={`mcp-result-summary${call.isError ? ' error' : ''}`}
                  role="status"
                  aria-live="polite"
                >
                  <strong>{call.isError ? 'The tool returned an error.' : 'Tool succeeded.'}</strong>{' '}
                  {summarizeResult(call)}
                </p>
                <pre className="mcp-code" aria-live="polite">
                  {resultText}
                </pre>
                {readConfirmationToken(call.result.structuredContent) && (
                  <button
                    type="button"
                    className="mcp-secondary"
                    onClick={() => {
                      const token = readConfirmationToken(call.result.structuredContent);
                      if (!token) {
                        return;
                      }

                      setSelected('record_reading');
                      setArgs(JSON.stringify({ confirmationToken: token }, null, 2));
                      setCall(null);
                      setShowTranscript(false);
                    }}
                  >
                    Use token in record_reading
                  </button>
                )}
                <button
                  type="button"
                  className="link-button"
                  onClick={() => setShowTranscript((current) => !current)}
                >
                  {showTranscript ? 'Hide' : 'Show'} JSON-RPC transcript
                </button>
                {showTranscript && (
                  <pre className="mcp-code mcp-transcript">
                    {JSON.stringify(call.transcript, null, 2)}
                  </pre>
                )}
              </div>
            )}

            <div className="mcp-panel">
              <div className="mcp-panel-head">
                <h3>Chat</h3>
                <span className="muted small">
                  {catalogue.chatEnabled ? 'private mode' : 'disabled in this demo'}
                </span>
              </div>

              {!catalogue.chatEnabled ? (
                <div className="mcp-chat-disabled">
                  <p>
                    Chat runs only in private mode with a server-side OpenAI-compatible key. This
                    public demo never asks you for a key and never spends model tokens.
                  </p>
                  <p className="muted small">
                    The deterministic runner on this page is the reviewer path. The same MCP server
                    works with Claude Desktop, OpenCode or MCP Inspector over stdio.
                  </p>
                </div>
              ) : (
                <>
                  <div className="mcp-chat-log">
                    {chat.length === 0 ? (
                      <p className="muted small">
                        Ask about abnormal use, a property or a meter. The model can call the
                        read-only tools above.
                      </p>
                    ) : (
                      chat.map((entry, index) => (
                        <div key={index} className={`mcp-chat-entry ${entry.role}`}>
                          <p>{entry.content}</p>
                          {entry.abstain && <span className="mcp-abstain">Abstained</span>}
                          {entry.sources && entry.sources.length > 0 && (
                            <ul className="mcp-sources">
                              {entry.sources.map((source) => (
                                <li key={`${source.tool}-${source.entityType}-${source.entityId ?? source.label}`}>
                                  <code>{source.tool}</code>
                                  {source.label ?? source.entityId ?? source.entityType}
                                </li>
                              ))}
                            </ul>
                          )}
                          {entry.toolCalls && entry.toolCalls.length > 0 && (
                            <ul>
                              {entry.toolCalls.map((toolCall) => (
                                <li key={`${toolCall.name}-${toolCall.durationMs}`}>
                                  <code>{toolCall.name}</code>
                                  {toolCall.isError ? ' error' : ' ok'} · {toolCall.durationMs} ms
                                </li>
                              ))}
                            </ul>
                          )}
                        </div>
                      ))
                    )}
                  </div>
                  <form
                    className="mcp-chat-form"
                    onSubmit={(event) => {
                      event.preventDefault();
                      void sendChat();
                    }}
                  >
                    <label className="sr-only" htmlFor="mcp-chat-input">
                      Chat message
                    </label>
                    <input
                      id="mcp-chat-input"
                      value={chatInput}
                      onChange={(event) => setChatInput(event.target.value)}
                      placeholder="Which meters are abnormal?"
                      disabled={chatBusy}
                    />
                    <button type="submit" className="mcp-primary" disabled={chatBusy || !chatInput.trim()}>
                      {chatBusy ? 'Thinking…' : 'Send'}
                    </button>
                  </form>
                </>
              )}
            </div>
          </div>
        </div>
      )}
    </section>
  );
}
