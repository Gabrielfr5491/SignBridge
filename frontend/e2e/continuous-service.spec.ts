import { expect, test } from '@playwright/test';

const url = process.env['E2E_FRONTEND_URL'] ?? 'http://127.0.0.1:4200';

for (const scenario of ['recepcao', 'loja', 'faculdade']) {
  test('mantém o contexto até trocar de situação — ' + scenario, async ({ page }) => {
    await page.goto(url + '/demonstracao?cenario=' + scenario);
    const confirm = page.getByRole('button', { name: 'Confirmar e ver resposta' });
    const history = page.getByRole('log', { name: 'Conversa simulada' });
    await confirm.click();
    await expect(history.locator('.answer')).toHaveCount(1);
    for (const index of [1, 2]) {
      const follow = page.locator('button.follow').nth(index);
      const question = await follow.innerText();
      await follow.click();
      await expect(history.locator('.answer')).toHaveCount(index);
      await page.getByRole('button', { name: 'Descartar' }).click();
      await follow.click();
      await confirm.click();
      await expect(history.locator('.answer')).toHaveCount(index + 1);
      await expect(history).toContainText(question);
    }
    await page.getByRole('button', { name: 'Fazer outra pergunta' }).click();
    await expect(history).toHaveCount(0);
  });
}
