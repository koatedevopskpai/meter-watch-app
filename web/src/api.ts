export type UtilityType = 'Electricity' | 'Gas' | 'Water';
export type ReadingSource = 'Manual' | 'Import';

export interface AppConfig {
  writesEnabled: boolean;
  environment: string;
  anomalyThresholdPercent: number;
}

export interface PropertySummary {
  id: string;
  name: string;
  addressLine1: string;
  postcode: string | null;
  meterCount: number;
}

export interface MeterSummary {
  id: string;
  serialNumber: string;
  utilityType: UtilityType;
  unit: string;
  installedOn: string;
  latestReading: number | null;
  latestReadingDate: string | null;
  previousReading: number | null;
  previousReadingDate: string | null;
}

export interface PropertyDetail {
  id: string;
  name: string;
  addressLine1: string;
  postcode: string | null;
  timeZoneId: string;
  meters: MeterSummary[];
}

export interface Reading {
  id: string;
  readingDate: string;
  value: number;
  source: ReadingSource;
  recordedAt: string;
}

export interface Anomaly {
  meterId: string;
  serialNumber: string;
  propertyId: string;
  propertyName: string;
  utilityType: UtilityType;
  unit: string;
  readingDate: string;
  latestValue: number;
  baselineAverage: number;
  changePercent: number;
  baselineSampleCount: number;
}

export interface McpTool {
  name: string;
  description: string;
  inputSchema: unknown;
  outputSchema?: unknown;
  annotations?: {
    readOnlyHint?: boolean;
    destructiveHint?: boolean;
    idempotentHint?: boolean;
    openWorldHint?: boolean;
  };
  available: boolean;
  readOnly: boolean;
  destructive?: boolean;
  idempotent?: boolean;
}

export interface McpCatalogue {
  server: {
    name: string;
    version: string;
    transport: string;
    protocolVersion?: string | null;
  };
  tools: McpTool[];
  writesEnabled: boolean;
  chatEnabled: boolean;
}

export interface McpToolResult {
  content: Array<{ type: string; text: string }>;
  structuredContent?: unknown;
  isError?: boolean;
}

export interface McpCall {
  tool: string;
  isError: boolean;
  durationMs: number;
  result: McpToolResult;
  transcript: {
    request: unknown;
    response: unknown;
  };
}

export interface McpChatSource {
  tool: string;
  entityType: string;
  entityId: string | null;
  label: string | null;
}

export interface McpChatResult {
  message: string;
  abstain: boolean;
  stopReason: string;
  sources: McpChatSource[];
  toolCalls: Array<{
    name: string;
    arguments: unknown;
    isError: boolean;
    durationMs: number;
    errorCode?: string | null;
  }>;
  usage: {
    promptTokens: number;
    completionTokens: number;
    model: string;
  };
}

export interface ReadingPreview {
  valid: boolean;
  errors: string[];
  meter: {
    id: string;
    serialNumber: string;
    unit: string;
    propertyId: string;
    propertyName: string;
  } | null;
  readingDate: string;
  value: number;
  duplicate: boolean;
  previousReading: number | null;
  baselineAverage: number | null;
  projectedChangePercent: number | null;
  proposalId: string | null;
  confirmationToken: string | null;
  expiresAt: string | null;
}

export interface RecordedReading {
  reading: Reading;
  auditId: string;
  idempotentReplay: boolean;
}

export interface AuditEvent {
  id: string;
  occurredAt: string;
  actor: string;
  action: string;
  entityType: string;
  entityId: string | null;
  idempotencyKey: string | null;
  source: string;
  correlationId: string | null;
  details: unknown;
}

export class ApiError extends Error {
  readonly status: number;
  readonly detail?: string;

  constructor(message: string, status: number, detail?: string) {
    super(message);
    this.name = 'ApiError';
    this.status = status;
    this.detail = detail;
  }
}

async function request<T>(path: string, init?: RequestInit): Promise<T> {
  const headers = new Headers(init?.headers);
  if (init?.body) {
    headers.set('Content-Type', 'application/json');
  }

  const response = await fetch(path, { ...init, headers });

  if (!response.ok) {
    let detail: string | undefined;
    try {
      const body = (await response.json()) as { detail?: string; title?: string };
      detail = body.detail ?? body.title;
    } catch {
      detail = undefined;
    }
    throw new ApiError(`Request failed with status ${response.status}`, response.status, detail);
  }

  if (response.status === 204) {
    return undefined as T;
  }

  return (await response.json()) as T;
}

export const api = {
  config: () => request<AppConfig>('/api/config'),
  properties: () => request<PropertySummary[]>('/api/properties'),
  property: (id: string) => request<PropertyDetail>(`/api/properties/${id}`),
  anomalies: (options: { propertyId?: string; limit?: number } = {}) => {
    const query = new URLSearchParams();
    if (options.propertyId) {
      query.set('propertyId', options.propertyId);
    }
    if (options.limit) {
      query.set('limit', String(options.limit));
    }
    const suffix = query.size > 0 ? `?${query.toString()}` : '';
    return request<Anomaly[]>(`/api/anomalies${suffix}`);
  },
  readings: (meterId: string, take = 12) =>
    request<Reading[]>(`/api/meters/${meterId}/readings?take=${take}`),
  previewReading: (meterId: string, body: { readingDate: string; value: number }) =>
    request<ReadingPreview>(`/api/meters/${meterId}/readings/preview`, {
      method: 'POST',
      body: JSON.stringify(body),
    }),
  recordReading: (meterId: string, confirmationToken: string) =>
    request<RecordedReading>(`/api/meters/${meterId}/readings`, {
      method: 'POST',
      body: JSON.stringify({ confirmationToken }),
    }),
  auditEvents: (entityId?: string) =>
    request<AuditEvent[]>(
      `/api/audit/events${entityId ? `?entityId=${encodeURIComponent(entityId)}` : ''}`,
    ),
  mcpTools: () => request<McpCatalogue>('/api/mcp/tools'),
  invokeMcpTool: (name: string, args: Record<string, unknown>) =>
    request<McpCall>(`/api/mcp/tools/${name}/invoke`, {
      method: 'POST',
      body: JSON.stringify({ arguments: args }),
    }),
  mcpChat: (messages: Array<{ role: string; content: string }>) =>
    request<McpChatResult>('/api/mcp/chat', {
      method: 'POST',
      body: JSON.stringify({ messages }),
    }),
};
