export type UtilityType = 'Electricity' | 'Gas' | 'Water';
export type ReadingSource = 'Manual' | 'Import';

export interface AppConfig {
  writesEnabled: boolean;
  environment: string;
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
}

export interface McpCatalogue {
  server: {
    name: string;
    version: string;
    transport: string;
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

export interface McpChatResult {
  message: string;
  toolCalls: Array<{
    name: string;
    arguments: unknown;
    isError: boolean;
    durationMs: number;
  }>;
  usage: {
    promptTokens: number;
    completionTokens: number;
    model: string;
  };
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
  anomalies: () => request<Anomaly[]>('/api/anomalies'),
  readings: (meterId: string, take = 12) =>
    request<Reading[]>(`/api/meters/${meterId}/readings?take=${take}`),
  addReading: (meterId: string, body: { readingDate: string; value: number }) =>
    request<Reading>(`/api/meters/${meterId}/readings`, {
      method: 'POST',
      body: JSON.stringify(body),
    }),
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
