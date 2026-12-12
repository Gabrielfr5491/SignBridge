import { expect, test } from '@playwright/test';

test('walking skeleton streams simulated camera through Worker and SignalR MessagePack to 3D avatar', async ({
  page,
}) => {
  const pageErrors: string[] = [];
  const consoleLogs: string[] = [];
  page.on('pageerror', (err) => {
    pageErrors.push(err.message);
  });
  page.on('console', (msg) => {
    consoleLogs.push(`[${msg.type()}] ${msg.text()}`);
  });
  page.on('worker', (worker) => {
    consoleLogs.push(`[worker created] ${worker.url()}`);
  });

  const frontendUrl = process.env['E2E_FRONTEND_URL'] ?? 'http://127.0.0.1:4200';
  const apiUrl = process.env['E2E_API_URL'] ?? 'http://127.0.0.1:5050';

  try {
    await page.goto(`${frontendUrl}/?mode=sign-to-text&api=${encodeURIComponent(apiUrl)}`);
    await page.getByTestId('start-btn').click();

    await expect(page.getByTestId('connection-status')).toContainText('Conectado', {
      timeout: 20_000,
    });

    await expect(page.getByTestId('avatar-ready')).toHaveAttribute('data-ready', 'true', {
      timeout: 20_000,
    });

    await expect(page.getByTestId('worker-status')).toContainText('Pronto', {
      timeout: 20_000,
    });

    await expect
      .poll(
        async () => {
          const text = await page.getByTestId('avatar-frames-count').textContent();
          return Number(text?.trim() ?? '0');
        },
        {
          message:
            'Expected avatar to receive >= 15 echoed holistic frames via SignalR MessagePack',
          timeout: 30_000,
          intervals: [300],
        },
      )
      .toBeGreaterThanOrEqual(15);

    const framesReceived = Number(
      (await page.getByTestId('avatar-frames-count').textContent())?.trim(),
    );
    const workerStatus = (await page.getByTestId('worker-status').textContent())?.trim();
    const workerFps = Number((await page.getByTestId('worker-fps').textContent())?.trim());
    const avatarFps = Number((await page.getByTestId('avatar-fps').textContent())?.trim());
    const rttLast = Number((await page.getByTestId('rtt-last-ms').textContent())?.trim());
    const rttP50 = Number((await page.getByTestId('rtt-p50-ms').textContent())?.trim());
    const rttP95 = Number((await page.getByTestId('rtt-p95-ms').textContent())?.trim());
    const e2eP50 = Number((await page.getByTestId('e2e-p50-ms').textContent())?.trim());
    const e2eP95 = Number((await page.getByTestId('e2e-p95-ms').textContent())?.trim());

    console.log(
      JSON.stringify({
        framesReceived,
        workerStatus,
        workerFps,
        avatarFps,
        rttLast,
        rttP50,
        rttP95,
        e2eP50,
        e2eP95,
      }),
    );

    expect(pageErrors).toEqual([]);
    expect(framesReceived).toBeGreaterThanOrEqual(15);
    expect(rttP95).toBeLessThan(250);
  } finally {
    if (pageErrors.length > 0 || consoleLogs.length > 0) {
      console.log('--- BROWSER DIAGNOSTICS ---');
      console.log('pageErrors:', pageErrors);
      console.log(consoleLogs.slice(0, 40).join('\n'));
    }
  }
});
