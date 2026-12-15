import { resolveConfiguredApiBaseUrl, resolveSignBridgeApiBaseUrl } from './api-base-url';

describe('resolveSignBridgeApiBaseUrl', () => {
  afterEach(() => {
    delete window.__SIGNBRIDGE_CONFIG__;
    window.history.replaceState({}, '', '/');
  });

  it('returns default local API URL when no query or runtime config is present', () => {
    expect(resolveSignBridgeApiBaseUrl()).toBe('http://127.0.0.1:5050');
  });

  it('uses runtime window.__SIGNBRIDGE_CONFIG__.apiBaseUrl when provided', () => {
    window.__SIGNBRIDGE_CONFIG__ = { apiBaseUrl: 'https://signbridge-api.onrender.com/' };
    expect(resolveSignBridgeApiBaseUrl()).toBe('https://signbridge-api.onrender.com');
  });

  it('uses window.location.origin when runtime apiBaseUrl is empty string (same-origin reverse proxy)', () => {
    window.__SIGNBRIDGE_CONFIG__ = { apiBaseUrl: '' };
    expect(resolveSignBridgeApiBaseUrl()).toBe(window.location.origin);
  });

  it('keeps pilot credentials on the configured API despite a URL override', () => {
    window.__SIGNBRIDGE_CONFIG__ = { apiBaseUrl: 'https://unit.example/' };
    window.history.replaceState({}, '', '/atendimento/equipe?api=https://other.example');
    expect(resolveConfiguredApiBaseUrl()).toBe('https://unit.example');
  });

  it('prioritizes ?api= query parameter over runtime config', () => {
    window.__SIGNBRIDGE_CONFIG__ = { apiBaseUrl: 'https://ignored.example.com' };
    window.history.replaceState({}, '', '/?api=http%3A%2F%2F127.0.0.1%3A5050%2F');
    expect(resolveSignBridgeApiBaseUrl()).toBe('http://127.0.0.1:5050');
  });
});
