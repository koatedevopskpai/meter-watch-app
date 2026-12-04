import { fireEvent, render, screen, waitFor } from '@testing-library/react';
import { afterEach, beforeAll, describe, expect, it, vi } from 'vitest';
import { api, type McpCatalogue, type McpChatResult } from '../api';
import { McpExplorer } from './McpExplorer';

const catalogue: McpCatalogue = {
  server: {
    name: 'meter-watch',
    version: '0.1.0',
    transport: 'internal-json-rpc',
    protocolVersion: '2025-06-18',
  },
  tools: [
    {
      name: 'find_abnormal_use',
      description: 'List meters above their trailing average.',
      inputSchema: {},
      available: true,
      readOnly: true,
    },
    {
      name: 'preview_reading',
      description: 'Preview a reading.',
      inputSchema: {},
      available: true,
      readOnly: false,
      destructive: true,
    },
  ],
  writesEnabled: false,
  chatEnabled: false,
};

const property = {
  id: 'property-1',
  name: 'Northgate Court',
  addressLine1: '18 Northgate Road',
  postcode: 'LS1 4AB',
  meterCount: 3,
};

const call = {
  tool: 'find_abnormal_use',
  isError: false,
  durationMs: 12,
  result: {
    content: [{ type: 'text', text: '2 anomalies.' }],
    structuredContent: {
      items: [
        { serialNumber: 'E-1001', changePercent: 30.9 },
        { serialNumber: 'W-3002', changePercent: 23.1 },
      ],
      count: 2,
      truncated: false,
    },
  },
  transcript: {
    request: { jsonrpc: '2.0', method: 'tools/call' },
    response: { jsonrpc: '2.0', result: {} },
  },
};

const chatResult: McpChatResult = {
  message: 'Two meters are above their three-period average.',
  abstain: false,
  stopReason: 'completed',
  sources: [{ tool: 'find_abnormal_use', entityType: 'meter', entityId: null, label: 'E-1001' }],
  toolCalls: [{ name: 'find_abnormal_use', arguments: {}, isError: false, durationMs: 9 }],
  usage: { promptTokens: 10, completionTokens: 5, model: 'test-model' },
};

beforeAll(() => {
  Element.prototype.scrollIntoView = () => undefined;
});

afterEach(() => {
  vi.restoreAllMocks();
});

describe('McpExplorer', () => {
  it('loads the catalogue and runs a read tool on click', async () => {
    vi.spyOn(api, 'mcpTools').mockResolvedValue(catalogue);
    vi.spyOn(api, 'properties').mockResolvedValue([property]);
    const invoke = vi.spyOn(api, 'invokeMcpTool').mockResolvedValue(call);

    render(<McpExplorer />);

    const toolButton = await screen.findByRole('button', { name: /find_abnormal_use/i });
    fireEvent.click(toolButton);

    await waitFor(() => expect(invoke).toHaveBeenCalledWith('find_abnormal_use', {}));
    expect(await screen.findByText(/tool succeeded/i)).toBeInTheDocument();
    expect(screen.getByText('2 result(s) returned.')).toBeInTheDocument();
    expect(screen.queryByText(/no calls yet/i)).toBeNull();

    fireEvent.click(screen.getByRole('button', { name: /show json-rpc transcript/i }));
    const transcript = document.querySelector('.mcp-transcript');
    expect(transcript?.textContent).toContain('tools/call');
  });

  it('explains the chat boundary when chat is disabled', async () => {
    vi.spyOn(api, 'mcpTools').mockResolvedValue(catalogue);
    vi.spyOn(api, 'properties').mockResolvedValue([property]);

    render(<McpExplorer />);

    expect(await screen.findByText(/disabled in this demo/i)).toBeInTheDocument();
    expect(screen.getByText(/never asks you for a key/i)).toBeInTheDocument();
    expect(screen.queryByLabelText(/chat message/i)).toBeNull();
  });

  it('sends a chat turn when chat is enabled', async () => {
    vi.spyOn(api, 'mcpTools').mockResolvedValue({ ...catalogue, chatEnabled: true });
    vi.spyOn(api, 'properties').mockResolvedValue([property]);
    const chat = vi.spyOn(api, 'mcpChat').mockResolvedValue(chatResult);

    render(<McpExplorer />);

    const input = await screen.findByLabelText(/chat message/i);
    fireEvent.change(input, { target: { value: 'Which meters are abnormal?' } });
    fireEvent.click(screen.getByRole('button', { name: 'Send' }));

    await waitFor(() =>
      expect(chat).toHaveBeenCalledWith([
        { role: 'user', content: 'Which meters are abnormal?' },
      ]),
    );
    expect(await screen.findByText(chatResult.message)).toBeInTheDocument();
    expect(screen.getAllByText('find_abnormal_use').length).toBeGreaterThan(0);
  });

  it('shows the abstain marker when the model refuses', async () => {
    vi.spyOn(api, 'mcpTools').mockResolvedValue({ ...catalogue, chatEnabled: true });
    vi.spyOn(api, 'properties').mockResolvedValue([property]);
    vi.spyOn(api, 'mcpChat').mockResolvedValue({
      ...chatResult,
      message: 'I could not produce a supported answer.',
      abstain: true,
      sources: [],
      toolCalls: [],
    });

    render(<McpExplorer />);

    fireEvent.change(await screen.findByLabelText(/chat message/i), {
      target: { value: 'Record a reading.' },
    });
    fireEvent.click(screen.getByRole('button', { name: 'Send' }));

    expect(await screen.findByText('Abstained')).toBeInTheDocument();
  });
});
