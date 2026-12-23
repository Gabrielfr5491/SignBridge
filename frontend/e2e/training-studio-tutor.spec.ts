import AxeBuilder from '@axe-core/playwright';
import { expect, test } from '@playwright/test';

const frontendUrl = process.env['E2E_FRONTEND_URL'] ?? 'http://127.0.0.1:4200';

test('Tutor abre a aula indicada, busca sem acentos e oferece simulação sem enviar dados', async ({
  page,
}) => {
  const writes: string[] = [];
  page.on('request', (request) => {
    if (
      request.method() === 'POST' &&
      /\/api\/(tutor\/evaluate|training\/samples)$/.test(request.url())
    )
      writes.push(request.url());
  });
  await page.goto(frontendUrl + '/training?tab=tutor&concept=NOUN_WATER&locale=LIBRAS-BR');
  await expect(page.getByRole('heading', { name: 'Libras · Brasil: ÁGUA' })).toBeVisible();
  await expect(page.getByTestId('tutor-reference-diagram').locator('svg')).toHaveAttribute(
    'aria-label',
    'Postura estática de referência para ÁGUA',
  );
  await expect(page.locator('#panel-studio-tutor video[src]')).toHaveCount(0);
  await expect(page.getByTestId('tutor-scope-before-attempt')).toContainText('postura estática');
  await confirmUnavailableVariant(page);
  await page.getByTestId('tutor-locale-select').selectOption('LIBRAS-BR');
  await page.getByRole('searchbox', { name: 'Buscar sinais' }).fill('ola');
  await page.getByLabel('Sinal escolhido').selectOption('GREETING_HELLO');
  await expect(page.getByRole('heading', { name: 'Libras · Brasil: OLÁ' })).toBeVisible();

  await page.getByTestId('tutor-show-correction-btn').click();
  await expect(page.getByTestId('tutor-primary-instruction')).toContainText('Indicador');
  await expect(page.locator('.sb-frame-caption').last()).toHaveText('Tentativa simulada');
  await page.getByRole('button', { name: 'Salvar para revisar' }).click();
  await page.reload();
  await page.getByText('Meus sinais para revisar', { exact: true }).click();
  await expect(page.getByRole('button', { name: 'Retomar OLÁ' })).toBeVisible();
  await page.getByRole('button', { name: 'Apagar progresso local' }).click();
  await expect(page.getByText('Progresso local apagado.')).toBeVisible();
  expect(writes).toEqual([]);
});

async function confirmUnavailableVariant(page: import('@playwright/test').Page): Promise<void> {
  await page.getByTestId('tutor-locale-select').selectOption('ASL-US');
  await expect(page.getByRole('heading', { name: 'ASL · Estados Unidos: WATER' })).toBeVisible();
  await expect(page.getByTestId('tutor-unavailable')).toBeVisible();
  await expect(page.getByTestId('tutor-reference-diagram')).toHaveCount(0);
}

test('Tutor treina só este navegador e leva quem quer ensinar o site para /gravar', async ({
  page,
}) => {
  const writes: string[] = [];
  page.on('request', (request) => {
    if (request.method() !== 'GET' && /\/api\/training\//.test(request.url()))
      writes.push(request.url());
  });
  await page.goto(frontendUrl + '/training');
  await expect(page.getByTestId('tutor-show-correction-btn')).toBeVisible();
  await page.getByRole('tab', { name: 'Treinar meu reconhecedor' }).click();
  await expect(page.getByTestId('training-record-btn')).toBeDisabled(); // still requires the camera
  await expect(page.getByTestId('training-toggle-camera-btn')).toBeEnabled();
  await expect(page.getByTestId('training-participant-id')).toHaveCount(0);
  await expect(page.getByTestId('training-send-sample')).toHaveCount(0);
  const axe = await new AxeBuilder({ page })
    .withTags(['wcag2a', 'wcag2aa', 'wcag21aa', 'wcag22aa'])
    .analyze();
  expect(axe.violations).toEqual([]);
  await page.setViewportSize({ width: 320, height: 720 });
  const shell = page.locator('.sb-studio-shell');
  expect(await shell.evaluate((el) => el.scrollWidth <= el.clientWidth + 1)).toBe(true);
  await page.getByTestId('training-record-elsewhere').getByRole('link').click();
  await expect(page).toHaveURL(/\/gravar$/);
  await expect(page.getByRole('heading', { level: 1 })).toBeVisible();
  expect(writes).toEqual([]);
});

test('Tutor mostra referência estática, mantém prática interativa e não carrega vídeos pré-gravados', async ({
  page,
}) => {
  const videos: string[] = [];
  page.on('request', (request) => {
    if (/\.(webm|mp4)(?:\?|$)/.test(request.url())) videos.push(request.url());
  });
  await page.goto(frontendUrl + '/training?tab=tutor&concept=NOUN_WATER&locale=LIBRAS-BR&webgl=0');
  const diagram = page.getByTestId('tutor-reference-diagram');
  await expect(diagram.locator('circle')).toHaveCount(21);
  await expect(page.getByTestId('tutor-movement-guide')).toContainText('Como começa');
  await expect(page.getByTestId('tutor-movement-guide')).toContainText('Como se move');
  await page.getByRole('button', { name: 'Praticar postura' }).click();
  await expect(page.getByTestId('tutor-canvas')).toBeVisible();
  await page.getByTestId('tutor-show-correction-btn').click();
  await expect(page.getByTestId('tutor-primary-instruction')).toContainText('Indicador');
  await page.getByTestId('tutor-path-pedir-agua').click();
  await expect(page.locator('.sb-study-phrase')).toContainText('Quero água, por favor');
  await expect(page.locator('#panel-studio-tutor video[src]')).toHaveCount(0);
  await expect(page.getByTestId('feature-guide-tutor')).toHaveCount(0);
  expect(videos).toEqual([]);
});

test('Tutor mantém as etapas legíveis a 320 px e permite iniciar a prática pelo teclado', async ({
  page,
}) => {
  await page.setViewportSize({ width: 320, height: 720 });
  await page.emulateMedia({ reducedMotion: 'reduce' });
  await page.goto(frontendUrl + '/training?tab=tutor&concept=NOUN_WATER&locale=LIBRAS-BR');

  await expect(page.locator('.sb-tutor-phase h2')).toHaveText([
    'Observe a referência',
    'Experimente a postura',
    'Acompanhe seu progresso',
  ]);
  const shell = page.locator('.sb-studio-shell');
  expect(await shell.evaluate((el) => el.scrollWidth <= el.clientWidth + 1)).toBe(true);
  const example = page.getByTestId('tutor-show-correction-btn');
  await example.focus();
  await expect(example).toBeFocused();
  await expect(example).toHaveCSS('outline-style', 'solid');
  expect((await example.boundingBox())?.height).toBeGreaterThanOrEqual(44);
  await page.keyboard.press('Enter');
  await expect(page.getByTestId('tutor-primary-instruction')).toContainText('Indicador');
});
