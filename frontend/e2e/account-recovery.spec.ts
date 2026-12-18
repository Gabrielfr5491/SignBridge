import { createHash } from 'node:crypto';
import { expect, test } from '@playwright/test';

const base = process.env['E2E_FRONTEND_URL'] ?? 'http://127.0.0.1:4200';
test('recuperação PKCE no mesmo navegador e reenvio, sem e-mail real', async ({
  context,
  page,
}) => {
  let challenge = '';
  let updated = false;
  let resent = false;
  await context.addInitScript((url) => {
    Object.assign(window, { __SB_PUBLIC__: { url, key: 'sb_publishable_test' } });
  }, base + '/test-auth');
  await context.route('**/test-auth/**', async (route) => {
    const req = route.request();
    const url = new URL(req.url());
    if (url.pathname.endsWith('/recover')) {
      expect(url.searchParams.get('redirect_to')).toBe(base + '/conta');
      challenge = req.postDataJSON().code_challenge;
      expect(challenge).toMatch(/^[A-Za-z0-9_-]{43}$/);
    } else if (url.pathname.endsWith('/token')) {
      expect(url.searchParams.get('grant_type')).toBe('pkce');
      expect(req.postDataJSON().auth_code).toBe('test-code');
      expect(
        createHash('sha256').update(req.postDataJSON().code_verifier).digest('base64url'),
      ).toBe(challenge);
      return route.fulfill({ json: { access_token: 'reset-only' } });
    } else if (url.pathname.endsWith('/user')) {
      expect(req.method()).toBe('PUT');
      expect(req.headers()['authorization']).toBe('Bearer reset-only');
      expect(req.postDataJSON().password).toBe('senha-nova-ficticia');
      updated = true;
    } else if (url.pathname.endsWith('/resend')) {
      expect(req.postDataJSON()).toEqual({ type: 'signup', email: 'teste@example.invalid' });
      expect(req.headers()['authorization']).toBeUndefined();
      resent = true;
    }
    return route.fulfill({ json: {} });
  });
  await page.goto(base + '/conta');
  await expect(page.getByTestId('api-health-pill')).toHaveCount(0);
  await page.getByRole('button', { name: 'Esqueci minha senha' }).click();
  await expect(page.getByRole('heading', { name: 'Recuperar senha' })).toBeVisible();
  const recoveryEmail = page.getByLabel('E-mail');
  await recoveryEmail.fill('teste@example.invalid');
  await expect(recoveryEmail).toHaveValue('teste@example.invalid');
  const recoveryRequested = page.waitForRequest(
    (request) =>
      request.method() === 'POST' && new URL(request.url()).pathname.endsWith('/recover'),
  );
  await recoveryEmail.press('Enter');
  await recoveryRequested;
  await expect(page.getByText(/abra o link recebido neste mesmo navegador/)).toBeVisible();
  const callback = await context.newPage();
  await callback.goto(base + '/conta?code=test-code');
  await expect(callback.getByRole('heading', { name: 'Crie uma nova senha' })).toBeVisible();
  await expect(callback).toHaveURL(base + '/conta');
  await callback.getByLabel('Nova senha', { exact: true }).fill('senha-nova-ficticia');
  await callback.getByLabel('Repita a nova senha').fill('senha-nova-ficticia');
  await callback.getByRole('button', { name: 'Salvar nova senha' }).click();
  await expect(callback.getByText('Senha atualizada. Entre com a nova senha.')).toBeVisible();
  expect(updated).toBe(true);
  await callback.getByRole('button', { name: 'Reenviar confirmação' }).click();
  await expect(callback.getByRole('heading', { name: 'Reenviar confirmação' })).toBeVisible();
  await callback.getByLabel('E-mail').fill('teste@example.invalid');
  await expect(callback.getByLabel('E-mail')).toHaveValue('teste@example.invalid');
  await callback.getByLabel('E-mail').press('Enter');
  await expect(callback.getByText(/conta aguardando confirmação/)).toBeVisible();
  expect(resent).toBe(true);
});
