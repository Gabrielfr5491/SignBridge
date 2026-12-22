import { expect, test } from '@playwright/test';

const base = process.env['E2E_FRONTEND_URL'] ?? 'http://127.0.0.1:4200';
const api = process.env['E2E_API_URL'] ?? 'http://127.0.0.1:5050';
test.use({ baseURL: base, viewport: { width: 390, height: 844 } });

test('demonstração local com revisão independente da unidade, inclusive com piloto desligado', async ({
  page,
}) => {
  const requests: string[] = [];
  await page.route('**/api/atendimento/**', (route) => {
    requests.push(route.request().url());
    return route.fulfill({ json: { enabled: false } });
  });
  await page.goto('/');
  await expect(page.getByTestId('landing-team-entry')).toBeInViewport();
  await expect(page.getByTestId('landing-visitor-entry')).toBeInViewport();
  await expect(page.getByRole('link', { name: 'Simular atendimento', exact: true })).toBeVisible();
  await page.getByRole('link', { name: /Simular atendimento/ }).click();
  await page.getByRole('button', { name: /Recepção/ }).click();
  await expect(page.getByText(/No balcão 3/)).toHaveCount(0);
  await page.getByRole('button', { name: 'Trocar pergunta' }).click();
  await page.getByRole('button', { name: /Faculdade/ }).click();
  await page.getByRole('button', { name: 'Confirmar e ver resposta' }).click();
  await expect(page.getByRole('log')).toContainText('bloco B');
  await page.getByRole('button', { name: 'Fazer outra pergunta' }).click();
  await expect(page.getByRole('log')).toHaveCount(0);
  await page.goto('/');
  await page.getByRole('link', { name: /Loja e farmácia/ }).click();
  await page.getByRole('button', { name: 'Confirmar e ver resposta' }).click();
  await expect(page.getByRole('log')).toContainText('corredor 2');
  expect(requests).toEqual([]);
  await expect(page.getByRole('link', { name: 'Área do atendente' })).toHaveCount(0);
  await page.goto('/atendimento/equipe');
  await expect(page).toHaveURL(/atendimento\/indisponivel/);
  await page.getByRole('link', { name: 'Voltar à demonstração' }).click();
  await expect(page.getByRole('heading', { name: 'Escolha uma situação' })).toBeVisible();
});

test('menu compacto e etapas do Tutor levam ao conteúdo escolhido no celular', async ({ page }) => {
  await page.goto('/');
  const menu = page.getByRole('button', { name: 'Menu' });
  const firstLink = page.getByRole('link', { name: 'Onde usar', exact: true });
  await menu.click();
  await expect(menu).toHaveAttribute('aria-expanded', 'true');
  await expect(firstLink).toBeVisible();
  await page.keyboard.press('Tab');
  await expect(firstLink).toBeFocused();
  await page.keyboard.press('Escape');
  await expect(menu).toBeFocused();
  await expect(menu).toHaveAttribute('aria-expanded', 'false');
  await menu.click();
  await page.getByTestId('nav-training-link').click();
  await expect(menu).toHaveAttribute('aria-expanded', 'false');
  await page.getByTestId('tutor-lesson-GREETING_HELLO').click();
  await expect(page.getByTestId('tutor-reference-diagram')).toBeInViewport({ ratio: 0.95 });
  await expect(page.getByTestId('tutor-reference-diagram').locator('svg')).toHaveAttribute(
    'aria-label',
    'Postura estática de referência para OLÁ',
  );
  await expect(page.getByRole('button', { name: /Observar/ })).toHaveAttribute(
    'aria-current',
    'step',
  );
  await page.getByRole('button', { name: 'Praticar postura' }).click();
  await expect(page.locator('#lesson-2')).toBeFocused();
  await page.getByRole('button', { name: 'Revisar progresso' }).click();
  await expect(page.locator('#lesson-3')).toBeFocused();
});

test('o exemplo em vídeo fica visível, com retorno à frase e tela cheia quando disponível', async ({
  page,
}) => {
  await page.goto('/translator?webgl=0');
  await expect(page.getByTestId('via2-stop-btn')).toHaveCount(0);
  await page.getByTestId('via2-demo-btn').click();
  const video = page.getByTestId('libras-fallback-video');
  await expect(video).toBeInViewport({ ratio: 0.95 });
  if (await page.evaluate(() => document.fullscreenEnabled)) {
    await page.getByRole('button', { name: 'Tela cheia', exact: true }).click();
    await page.getByRole('button', { name: 'Sair da tela cheia' }).click();
    await expect.poll(() => page.evaluate(() => !!document.fullscreenElement)).toBe(false);
  }
  await page.getByRole('button', { name: 'Editar frase' }).click();
  await expect(page.getByTestId('via2-text-input')).toBeFocused();
});

test('o avatar aparece ao sinalizar e informa a conclusão no celular', async ({ page }) => {
  await page.goto('/translator?api=' + encodeURIComponent(api));
  await expect(page.getByTestId('avatar-ready')).toHaveAttribute('data-ready', 'true', {
    timeout: 20000,
  });
  await page.getByTestId('via2-text-input').fill('quero água');
  await page.getByTestId('via2-translate-btn').click();
  await expect(page.getByTestId('via2-stop-btn')).toBeVisible();
  await expect(page.locator('.sb-canvas-host')).toBeInViewport({ ratio: 0.95 });
  await expect(page.getByTestId('avatar-stage-state')).toHaveText('Sequência concluída', {
    timeout: 20000,
  });
  await expect(page.getByTestId('via2-stop-btn')).toHaveCount(0);
  await page.getByRole('button', { name: 'Ajustar', exact: true }).click();
  await expect(page.getByTestId('avatar-focus-toggle')).toBeVisible();
  await page.getByTestId('stage-repeat-btn').click();
  await page.getByTestId('via2-stop-btn').click();
  await expect(page.getByTestId('via2-stop-btn')).toHaveCount(0);
});
