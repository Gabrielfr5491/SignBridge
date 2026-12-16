export function isRenderApi(base: string): boolean {
  return /^https:\/\/[a-z0-9-]+\.onrender\.com\/?$/i.test(base);
}

// Retry only read-only readiness checks for the Render host, not session actions.
export async function readApiJson<T>(options: {
  base: string;
  path: string;
  fetchFn?: typeof fetch;
  timeoutMs: number;
  signal?: AbortSignal;
  decode: (value: unknown) => T | null;
  onWait?: () => void;
}): Promise<T | null> {
  const { base, path, decode, signal, onWait } = options;
  const render = isRenderApi(base);
  const attempts = render ? 3 : 1;
  const fetchFn = options.fetchFn ?? globalThis.fetch.bind(globalThis);

  for (let attempt = 0; attempt < attempts && !signal?.aborted; attempt++) {
    const controller = new AbortController();
    const abort = () => controller.abort();
    signal?.addEventListener('abort', abort, { once: true });
    let timer: ReturnType<typeof setTimeout> | undefined;
    try {
      const result = await Promise.race([
        (async () => {
          const res = await fetchFn(base.replace(/\/+$/, '') + path, {
            method: 'GET',
            cache: 'no-store',
            signal: controller.signal,
          });
          if (!res.ok) return { retry: res.status >= 500 || res.status === 429, value: null };
          const value = decode(await res.json().catch(() => null));
          return { retry: value === null, value };
        })(),
        new Promise<null>((resolve) => {
          timer = setTimeout(
            () => {
              resolve(null);
              abort();
            },
            render ? 24_000 : options.timeoutMs,
          );
        }),
      ]);
      if (signal?.aborted) return null;
      if (result && !result.retry) return result.value;
    } catch {
      if (signal?.aborted) return null;
    } finally {
      clearTimeout(timer);
      signal?.removeEventListener('abort', abort);
    }
    if (attempt + 1 < attempts && !signal?.aborted) {
      onWait?.();
      await new Promise<void>((resolve) => setTimeout(resolve, 1500));
    }
  }
  return null;
}
