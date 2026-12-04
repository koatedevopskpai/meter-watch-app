import { describe, expect, it } from 'vitest';
import nginx from '../nginx.conf.template?raw';

function headerValue(name: string): string | undefined {
  const pattern = new RegExp(`^\\s*add_header\\s+${name}\\s+"([^"]*)"\\s+always;`, 'm');
  return nginx.match(pattern)?.[1];
}

describe('nginx security headers', () => {
  it('turns off the server version banner', () => {
    expect(nginx).toMatch(/^\s*server_tokens off;/m);
  });

  it('sets a same-origin content security policy', () => {
    const policy = headerValue('Content-Security-Policy');

    expect(policy).toBeDefined();
    expect(policy).toContain("default-src 'self'");
    expect(policy).toContain("script-src 'self'");
    expect(policy).toContain("style-src 'self'");
    expect(policy).toContain("connect-src 'self'");
    expect(policy).toContain("object-src 'none'");
    expect(policy).toContain("frame-ancestors 'none'");
    expect(policy).toContain("form-action 'self'");
    expect(policy).toContain("base-uri 'self'");
    expect(policy).not.toContain("'unsafe-inline'");
    expect(policy).not.toContain("'unsafe-eval'");
  });

  it('sets the baseline transport and framing headers', () => {
    expect(headerValue('X-Content-Type-Options')).toBe('nosniff');
    expect(headerValue('X-Frame-Options')).toBe('DENY');
    expect(headerValue('Referrer-Policy')).toBe('no-referrer');
    expect(headerValue('Strict-Transport-Security')).toContain('max-age=31536000');
    expect(headerValue('Permissions-Policy')).toContain('camera=()');
  });

  it('applies every header with always so error responses keep them', () => {
    const headers = nginx.match(/^\s*add_header\s+\S+.*$/gm) ?? [];

    expect(headers.length).toBeGreaterThanOrEqual(6);
    for (const header of headers) {
      expect(header.trim().endsWith('always;')).toBe(true);
    }
  });

  it('keeps add_header out of location blocks so nginx does not drop the inherited set', () => {
    const locationBlocks = [...nginx.matchAll(/location\s+[^{]+\{([\s\S]*?)\}/g)].map(
      (match) => match[1],
    );

    expect(locationBlocks.length).toBeGreaterThanOrEqual(4);
    for (const block of locationBlocks) {
      expect(block).not.toMatch(/add_header/);
    }
  });
});
