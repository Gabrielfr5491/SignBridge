export interface SignBridgeRuntimeConfig {
  apiBaseUrl?: string;
}

declare global {
  interface Window {
    __SIGNBRIDGE_CONFIG__?: SignBridgeRuntimeConfig;
  }
}

export function resolveSignBridgeApiBaseUrl(defaultUrl = 'http://127.0.0.1:5050'): string {
  if (typeof window === 'undefined') {
    return defaultUrl;
  }

  const params = new URLSearchParams(window.location.search);
  const queryOverride = params.get('api');
  if (queryOverride && queryOverride.trim().length > 0) {
    return queryOverride.trim().replace(/\/+$/, '');
  }

  return resolveConfiguredApiBaseUrl(defaultUrl);
}

// Never send operator credentials to the development override in a shared URL.
export function resolveConfiguredApiBaseUrl(defaultUrl = 'http://127.0.0.1:5050'): string {
  if (typeof window === 'undefined') return defaultUrl;
  const runtimeConfigured = window.__SIGNBRIDGE_CONFIG__?.apiBaseUrl;
  if (typeof runtimeConfigured === 'string') {
    const trimmed = runtimeConfigured.trim();
    if (trimmed.length === 0) {
      return window.location.origin;
    }
    return trimmed.replace(/\/+$/, '');
  }

  return defaultUrl;
}
