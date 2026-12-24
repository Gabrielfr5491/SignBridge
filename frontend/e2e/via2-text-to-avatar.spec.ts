import { expect, test } from '@playwright/test';

test.describe('Via 2: Texto / Voz para Avatar 3D', () => {
  test('traduz "quero água" em clipes glTF 2.0 reproduzidos sequencialmente no avatar', async ({
    page,
  }) => {
    const pageErrors: string[] = [];
    const fetchedClipResponses = new Map<string, number>();

    page.on('pageerror', (err) => {
      pageErrors.push(err.message);
    });

    page.on('response', (res) => {
      const url = res.url();
      if (url.includes('/api/clips/')) {
        fetchedClipResponses.set(url, res.status());
      }
    });

    const frontendUrl = process.env['E2E_FRONTEND_URL'] ?? 'http://127.0.0.1:4200';
    const apiUrl = process.env['E2E_API_URL'] ?? 'http://127.0.0.1:5050';

    await page.setViewportSize({ width: 1280, height: 800 });
    await page.goto(`${frontendUrl}/translator?api=${encodeURIComponent(apiUrl)}`);

    await expect(page.getByTestId('avatar-ready')).toHaveAttribute('data-ready', 'true', {
      timeout: 20_000,
    });
    await expect(page.getByTestId('avatar-stage-state')).toHaveText('Aguardando frase');

    // Formulário, avatar e legenda devem estar visíveis juntos acima da dobra no desktop
    const inputBox = await page.getByTestId('via2-text-input').boundingBox();
    const avatarBox = await page.getByTestId('avatar-ready').boundingBox();
    const captionBox = await page.locator('.sb-captions [role="status"]').boundingBox();
    expect(inputBox).not.toBeNull();
    expect(avatarBox).not.toBeNull();
    expect(captionBox).not.toBeNull();
    if (inputBox && avatarBox && captionBox) {
      expect(avatarBox.x).toBeGreaterThan(inputBox.x);
      expect(captionBox.y).toBeGreaterThan(avatarBox.y);
      expect(captionBox.y + captionBox.height).toBeLessThanOrEqual(820);
    }

    await page.getByTestId('via2-text-input').fill('quero água');
    await page.getByTestId('via2-translate-btn').click();

    await expect(page.getByTestId('via2-gloss-list')).toContainText('QUERER', { timeout: 10_000 });
    await expect(page.getByTestId('via2-gloss-list')).toContainText('ÁGUA');
    await expect(page.getByTestId('via2-gloss-list')).not.toContainText('PENDENTE_VALIDACAO');

    await expect
      .poll(
        async () => {
          const text = await page.getByTestId('via2-played-count').textContent();
          return Number(text?.trim() ?? '0');
        },
        {
          message: 'Expected avatar mixer to finish playing both concept clips (QUERER + ÁGUA)',
          timeout: 25_000,
          intervals: [250],
        },
      )
      .toBeGreaterThanOrEqual(2);

    const clipEntries = [...fetchedClipResponses.entries()];
    expect(
      clipEntries.some(
        ([url, status]) => new URL(url).pathname.endsWith('/signs/QUERER.glb') && status === 200,
      ),
    ).toBe(true);
    expect(
      clipEntries.some(
        ([url, status]) =>
          decodeURIComponent(new URL(url).pathname).endsWith('/signs/ÁGUA.glb') && status === 200,
      ),
    ).toBe(true);
    expect(pageErrors).toEqual([]);
  });

  test('soletra palavra fora do vocabulário ("quero água Gabriel") via datilologia A-Z', async ({
    page,
  }) => {
    const pageErrors: string[] = [];
    const fetchedClipResponses = new Map<string, number>();

    page.on('pageerror', (err) => {
      pageErrors.push(err.message);
    });

    page.on('response', (res) => {
      const url = res.url();
      if (url.includes('/api/clips/')) {
        fetchedClipResponses.set(url, res.status());
      }
    });

    const frontendUrl = process.env['E2E_FRONTEND_URL'] ?? 'http://127.0.0.1:4200';
    const apiUrl = process.env['E2E_API_URL'] ?? 'http://127.0.0.1:5050';

    await page.goto(`${frontendUrl}/translator?api=${encodeURIComponent(apiUrl)}`);

    await expect(page.getByTestId('avatar-ready')).toHaveAttribute('data-ready', 'true', {
      timeout: 20_000,
    });

    await page.getByTestId('via2-text-input').fill('quero água Gabriel');
    await page.getByTestId('via2-translate-btn').click();

    await expect(page.getByTestId('via2-gloss-list')).toContainText('QUERER', { timeout: 10_000 });
    await expect(page.getByTestId('via2-gloss-list')).toContainText('ÁGUA');
    await expect(page.getByTestId('via2-gloss-list')).toContainText('GABRIEL');

    await expect
      .poll(
        async () => {
          const text = await page.getByTestId('via2-played-count').textContent();
          return Number(text?.trim() ?? '0');
        },
        {
          message: 'Expected avatar mixer to play 2 concept clips + 7 fingerspelled letter clips',
          timeout: 35_000,
          intervals: [250],
        },
      )
      .toBeGreaterThanOrEqual(9);

    const clipEntries = [...fetchedClipResponses.entries()];
    for (const letter of ['g', 'a', 'b', 'r', 'i', 'e', 'l']) {
      expect(
        clipEntries.some(
          ([url, status]) =>
            new URL(url).pathname.endsWith(`/letters/${letter}.glb`) && status === 200,
        ),
      ).toBe(true);
    }
    expect(pageErrors).toEqual([]);
  });
});
