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
  await expect(main.getByRole('link', { name: 'Área da equipe' })).toHaveAttribute(
    'href',
    '/conta',
  );
  await expect(main.locator('video')).toHaveCount(0);
  await main.getByRole('link', { name: 'Testar sozinho' }).click();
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
