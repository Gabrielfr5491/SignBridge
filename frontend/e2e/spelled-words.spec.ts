import { expect, test } from '@playwright/test';
import AxeBuilder from '@axe-core/playwright';
import { fakeTranslator } from './support/fake-translator';

for (const [device, viewport] of [
  ['computador', { width: 1280, height: 800 }],
  ['celular', { width: 390, height: 844 }],
] as const)
  test(`no ${device}, a pessoa escolhe ou escreve o nome que soletrou`, async ({ page }) => {
    test.setTimeout(90_000);
    await page.setViewportSize(viewport);
    const { asked, visit, sign, spell } = await fakeTranslator(page);
    await visit();
    const message = page.getByTestId('via1-draft-input');
    const choose = (text: string) => page.getByRole('button', { name: text, exact: true }).click();

    // The names closest to the letters are one touch away.
    await sign();
    await choose('Conta');
    await spell('AMA', ['Ana', 'Ema', 'Ama', 'Ada', 'Ana Paula']);
    await expect(page.getByRole('button', { name: 'Ana Paula' })).toBeHidden();
    const results = await new AxeBuilder({ page })
      .include('sb-read-signs')
      .withTags(['wcag2a', 'wcag2aa', 'wcag21aa', 'wcag22aa'])
      .analyze();
    expect(results.violations.map((v) => [v.id, v.nodes.map((n) => n.target)])).toEqual([]);
    expect(await page.evaluate(() => document.documentElement.scrollWidth)).toBeLessThanOrEqual(
      viewport.width,
    );
    await choose('Ana');
    await expect(page.getByRole('button', { name: 'Ana. Trocar' })).toBeVisible();
    await expect(message).toHaveValue('Conta Ana');

    // Any other name can be written, and Enter is enough.
    await spell('WALDINEIA', ['Valdineia']);
    await page.getByLabel('Escrever a palavra que você soletrou').fill('Waldinéia');
    await expect(page.getByRole('button', { name: 'Escrever “Waldinéia”' })).toBeVisible();
    await page.getByLabel('Escrever a palavra que você soletrou').press('Enter');
    await expect(message).toHaveValue('Conta Ana Waldinéia');
    expect(asked.filter(([target]) => target === 'ChooseWord')).toEqual([
      ['ChooseWord', 2, 'Ana', 'pt-BR'],
      ['ChooseWord', 3, 'Waldinéia', 'pt-BR'],
    ]);

    // A hand that only looked like letters leaves nothing in the message.
    await spell('OIO', ['Olivia']);
    await choose('Não soletrei');
    await expect(page.getByText('Qual palavra você soletrou?')).toBeHidden();
    await expect(message).toHaveValue('Conta Ana Waldinéia');
    expect(asked.at(-1)?.slice(0, 2)).toEqual(['RemoveSign', 4]);
  });
