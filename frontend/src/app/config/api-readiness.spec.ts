import { readApiJson } from './api-readiness';

const base = 'https://signbridge-test.onrender.com';
const decode = (value: unknown) => (typeof value === 'boolean' ? value : null);
const response = (value: unknown) => ({ ok: true, json: async () => value }) as Response;

describe('Readiness checks', () => {
  afterEach(() => jest.useRealTimers());

  it('rechecks after a cold request times out and accepts the API response', async () => {
    jest.useFakeTimers();
    const fetchFn = jest.fn<ReturnType<typeof fetch>, Parameters<typeof fetch>>();
    fetchFn.mockImplementationOnce(
      (_url, options) =>
        new Promise<Response>((_resolve, reject) => {
          options?.signal?.addEventListener('abort', () =>
            reject(new DOMException('Aborted', 'AbortError')),
          );
        }),
    );
    fetchFn.mockResolvedValueOnce(response(true));
    const onWait = jest.fn();
    const pending = readApiJson({
      base,
      path: '/health',
      timeoutMs: 6000,
      decode,
      fetchFn,
      onWait,
    });
    await jest.advanceTimersByTimeAsync(25_500);
    expect(fetchFn.mock.calls[0]?.[1]?.signal?.aborted).toBe(true);
    expect(onWait).toHaveBeenCalledTimes(1);
    await expect(pending).resolves.toBe(true);
  });

  it('does not retry a valid negative response', async () => {
    const fetchFn = jest.fn().mockResolvedValue(response(false));
    await expect(
      readApiJson({ base, path: '/config', timeoutMs: 8000, decode, fetchFn }),
    ).resolves.toBe(false);
    expect(fetchFn).toHaveBeenCalledTimes(1);
  });

  it('reports a persistent outage after a bounded number of attempts', async () => {
    jest.useFakeTimers();
    const fetchFn = jest.fn().mockRejectedValue(new TypeError('Failed to fetch'));
    const pending = readApiJson({ base, path: '/health', timeoutMs: 6000, decode, fetchFn });
    await jest.advanceTimersByTimeAsync(3000);
    await expect(pending).resolves.toBeNull();
    expect(fetchFn).toHaveBeenCalledTimes(3);
  });
});
