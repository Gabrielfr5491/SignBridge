import AxeBuilder from '@axe-core/playwright';
import { expect, test } from '@playwright/test';

const base = process.env['E2E_FRONTEND_URL'] ?? 'http://127.0.0.1:4200';
const id = '0123456789abcdef0123456789abcdef';

test('home separa convite, simulação e equipe, com entrada segura pelo celular', async ({
  page,
}) => {
  await page.setViewportSize({ width: 390, height: 844 });
  await page.goto(base);
  const main = page.getByRole('main');
  await expect(main.getByRole('link', { name: 'Tenho um convite' })).toBeInViewport();
  await expect(main.getByRole('link', { name: 'Área da equipe' })).toBeInViewport();
  await expect(main.getByRole('link', { name: 'Área da equipe' })).toHaveAttribute(
    'href',
    '/conta',
  );
  await expect(main.locator('video')).toHaveJSProperty('paused', true);
  await expect(
    main.locator('.hero').getByRole('link', { name: 'Simular atendimento' }),
  ).toHaveCount(0);
  await expect(main.getByRole('link', { name: 'Simular atendimento' })).toBeVisible();
  expect(
    (await main.getByRole('link', { name: 'Simular atendimento' }).boundingBox())?.y,
  ).toBeGreaterThan(
    (await main.getByRole('link', { name: 'Tenho um convite' }).boundingBox())?.y ?? 0,
  );
  await main.getByRole('link', { name: 'Simular atendimento' }).click();
  await expect(page.getByRole('heading', { name: 'Teste o atendimento sozinho' })).toBeVisible();
  await expect(page.getByRole('main').getByRole('link', { name: 'Área do atendente' })).toHaveCount(
    0,
  );
  await expect(page.getByRole('main').getByRole('button', { name: /câmera/ })).toHaveCount(0);
  await page.getByRole('link', { name: 'Voltar ao início' }).click();
  await main.getByRole('link', { name: 'Tenho um convite' }).click();
  const field = page.getByLabel('Link do convite');
  const submit = page.getByRole('button', { name: 'Abrir convite' });
  await field.fill(
    'https://exemplo.invalid/demonstracao/ao-vivo?cenario=loja&papel=visitante#sb-' + id,
  );
  await submit.click();
  await expect(page.getByText(/não é um convite válido/)).toBeVisible();
  await expect(field).toBeFocused();
  await field.fill(
    base +
      '/demonstracao/ao-vivo?cenario=loja&papel=visitante&api=https://exemplo.invalid#sb-' +
      id,
  );
  await submit.click();
  await expect(page).toHaveURL(
    base + '/demonstracao/ao-vivo?cenario=loja&papel=visitante#sb-' + id,
  );
  await expect(page.getByRole('button', { name: 'Entrar na conversa' })).toBeInViewport();
  await expect(page.locator('video')).toHaveCount(0);
});

for (const width of [320, 390, 1280]) {
  test(`convite organiza o link, o código da unidade e o teste em ${width}px`, async ({ page }) => {
    await page.setViewportSize({ width, height: 844 });
    await page.goto(base + '/convite');
    const field = page.getByLabel('Link do convite');
    const submit = page.getByRole('button', { name: 'Abrir convite' });
    const code = page.getByRole('link', { name: 'Testar com um código' });
    const trial = page.getByRole('link', { name: 'Criar convite de teste' });

    await expect(submit).toBeInViewport();
    for (const control of [submit, code]) {
      expect((await control.boundingBox())?.height).toBeGreaterThanOrEqual(48);
    }
    expect((await code.boundingBox())?.y).toBeLessThan((await trial.boundingBox())?.y ?? 0);
    expect(await page.evaluate(() => document.documentElement.scrollWidth)).toBeLessThanOrEqual(
      width,
    );
    const a11y = await new AxeBuilder({ page }).include('main').analyze();
    expect(a11y.violations).toEqual([]);

    await field.focus();
    await page.keyboard.press('Tab');
    await expect(submit).toBeFocused();
    await page.keyboard.press('Tab');
    await expect(code).toBeFocused();
    await expect(code).toHaveAttribute('href', '/atendimento/recepcao');
    await page.keyboard.press('Tab');
    await expect(trial).toBeFocused();
    await page.keyboard.press('Enter');
    await expect(page.getByRole('heading', { name: 'Teste uma chamada em Libras' })).toBeVisible();
    await expect(page.getByRole('button', { name: 'Criar convite' })).toBeInViewport();
    await expect(page.locator('video')).toHaveCount(0);
  });
}

test('o código de teste abre uma recepção fictícia identificada antes de pedir dados', async ({
  page,
}) => {
  await page.route('**/api/atendimento/config', (route) =>
    route.fulfill({ json: { enabled: true } }),
  );
  await page.route('**/api/atendimento/unidades/demo', (route) =>
    route.fulfill({
      json: {
        id: 'demo',
        organization: 'SignBridge',
        name: 'Recepção fictícia',
        simulation: true,
        camera: false,
        status: 'open',
        items: [
          {
            id: 'retirar-documento',
            question: 'Onde retiro meu documento?',
            reply: 'balcao-2',
            answer: 'No balcão 2.',
          },
        ],
      },
    }),
  );
  await page.goto(base + '/convite');
  await page.getByRole('link', { name: 'Testar com um código' }).click();
  await expect(page.getByRole('heading', { name: 'Simulação em texto', level: 1 })).toBeVisible();
  await expect(page).toHaveTitle('Simulação em texto | SignBridge');
  await expect(page.getByRole('heading', { name: 'Entre com o código de teste' })).toBeVisible();
  await expect(page.getByLabel('Código informado pelo atendente')).toBeVisible();
  await expect(page.getByRole('heading', { name: /atendimento em libras/i })).toHaveCount(0);
  await expect(page.locator('video')).toHaveCount(0);
});

test('a home mantém os links inferiores sem duplicar o marco de rodapé', async ({ page }) => {
  await page.goto(base);
  await expect(page.getByRole('contentinfo')).toHaveCount(1);
  await expect(
    page.getByRole('navigation', { name: 'Outros acessos' }).getByRole('link', { name: 'Início' }),
  ).toBeVisible();
  const a11y = await new AxeBuilder({ page })
    .withRules(['landmark-no-duplicate-contentinfo', 'landmark-unique'])
    .analyze();
  expect(a11y.violations).toEqual([]);
});
