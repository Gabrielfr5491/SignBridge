import { expect, test } from '@playwright/test';

const frontendUrl = process.env['E2E_FRONTEND_URL'] ?? 'http://127.0.0.1:4200';
const query = '?webgl=0&api=http%3A%2F%2F127.0.0.1%3A59999';

test('guias com IA reproduzem sem API, com legenda e transcrição', async ({ page }) => {
  await page.setViewportSize({ width: 390, height: 844 });
  await page.goto(frontendUrl + '/translator' + query);
  const guide = page.getByTestId('feature-guide-demo');
  await expect(guide.locator('video')).toHaveCount(0);
  await guide.locator('summary').click();
  const video = guide.locator('video');
  await expect(video).toBeVisible();
  await expect(video).not.toHaveAttribute('autoplay');
  await expect(video.locator('track')).toHaveAttribute('srclang', 'pt-BR');
  await expect(guide.getByText('Texto do vídeo:')).toBeVisible();
  await video.evaluate(async (el: HTMLVideoElement) => {
    el.muted = true;
    await el.play();
  });
  await expect
    .poll(() => video.evaluate((el: HTMLVideoElement) => el.currentTime))
    .toBeGreaterThan(0.2);
  await expect
    .poll(() => video.evaluate((el: HTMLVideoElement) => el.textTracks[0]?.cues?.length))
    .toBe(2);
  await guide.locator('summary').click();
  await expect(video).toHaveCount(0);
  await page.goto(frontendUrl + '/training' + query + '&tab=tutor');
  await expect(page.getByTestId('feature-guide-tutor')).toHaveCount(0);
  await expect(page.getByTestId('tutor-reference-diagram')).toBeVisible();
  await expect
    .poll(() => page.evaluate(() => document.documentElement.scrollWidth <= innerWidth + 1))
    .toBe(true);
});

test('a transcrição continua disponível se o vídeo falhar', async ({ page }) => {
  await page.route(/como-usar-a-demonstracao\.(mp4|webm)$/, (route) => route.abort());
  await page.goto(frontendUrl + '/translator' + query);
  const guide = page.getByTestId('feature-guide-demo');
  await guide.locator('summary').click();
  await guide.locator('video').evaluate((el: HTMLVideoElement) => el.load());
  await expect(guide.getByText('O vídeo não carregou.', { exact: false })).toBeVisible();
  await expect(guide.getByText('Texto do vídeo:')).toBeVisible();
});

test('os guias têm alternativa WebM quando o MP4 não carrega', async ({ page }) => {
  await page.route(/\/guias\/[^/]+\.mp4$/, (route) => route.abort());
  await page.goto(frontendUrl + '/translator' + query);
  const guide = page.getByTestId('feature-guide-demo');
  await guide.locator('summary').click();
  const video = guide.locator('video');
  await video.evaluate(async (el: HTMLVideoElement) => {
    el.muted = true;
    await el.play();
  });
  await expect(video).toHaveJSProperty('paused', false);
  expect(await video.evaluate((el: HTMLVideoElement) => el.currentSrc)).toMatch(/\.webm$/);
  await expect(guide.getByRole('status')).toHaveCount(0);
});
