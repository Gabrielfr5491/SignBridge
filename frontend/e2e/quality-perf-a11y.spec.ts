import AxeBuilder from '@axe-core/playwright';
import { expect, Page, test } from '@playwright/test';

interface ContrastViolation {
  tag: string;
  text: string;
  color: string;
  background: string;
  ratio: number;
  required: number;
}

interface SemanticAuditResult {
  lang: string;
  title: string;
  mainCount: number;
  h1Count: number;
  hasSkipLink: boolean;
  hasActiveAriaCurrent: boolean;
  duplicateIds: string[];
  unlabeledControls: string[];
  contrastViolations: ContrastViolation[];
}

async function auditRouteSemanticsAndContrast(page: Page): Promise<SemanticAuditResult> {
  return page.evaluate(() => {
    function parseRgba(raw: string): [number, number, number, number] {
      const m = raw.match(/rgba?\((\d+),\s*(\d+),\s*(\d+)(?:,\s*([0-9.]+))?\)/);
      if (!m) {
        return [15, 17, 26, 1];
      }
      return [Number(m[1]), Number(m[2]), Number(m[3]), m[4] === undefined ? 1 : Number(m[4])];
    }

    function compositeOver(
      fg: [number, number, number, number],
      bg: [number, number, number],
    ): [number, number, number] {
      const a = fg[3];
      return [
        Math.round(fg[0] * a + bg[0] * (1 - a)),
        Math.round(fg[1] * a + bg[1] * (1 - a)),
        Math.round(fg[2] * a + bg[2] * (1 - a)),
      ];
    }

    function resolveBackground(el: Element): [number, number, number] {
      const chain: Element[] = [];
      let cur: Element | null = el;
      while (cur) {
        chain.push(cur);
        cur = cur.parentElement;
      }
      let rgb: [number, number, number] = [15, 17, 26];
      for (let i = chain.length - 1; i >= 0; i--) {
        const parsed = parseRgba(getComputedStyle(chain[i]).backgroundColor);
        if (parsed[3] > 0) {
          rgb = compositeOver(parsed, rgb);
        }
      }
      return rgb;
    }

    function luminance(rgb: [number, number, number]): number {
      const lin = rgb.map((v) => {
        const s = v / 255;
        return s <= 0.03928 ? s / 12.92 : Math.pow((s + 0.055) / 1.055, 2.4);
      });
      return 0.2126 * lin[0] + 0.7152 * lin[1] + 0.0722 * lin[2];
    }

    function contrastRatio(a: [number, number, number], b: [number, number, number]): number {
      const la = luminance(a);
      const lb = luminance(b);
      return (Math.max(la, lb) + 0.05) / (Math.min(la, lb) + 0.05);
    }

    const idCounts = new Map<string, number>();
    document.querySelectorAll('[id]').forEach((el) => {
      idCounts.set(el.id, (idCounts.get(el.id) ?? 0) + 1);
    });
    const duplicateIds = [...idCounts.entries()].filter(([, count]) => count > 1).map(([id]) => id);

    const unlabeledControls: string[] = [];
    document.querySelectorAll('button, input, select, textarea, a[href]').forEach((el) => {
      const htmlEl = el as HTMLElement;
      const rect = htmlEl.getBoundingClientRect();
      if (rect.width === 0 || rect.height === 0 || htmlEl.classList.contains('skip-link')) {
        return;
      }

      const id = htmlEl.id;
      const explicitLabel = id ? document.querySelector(`label[for="${CSS.escape(id)}"]`) : null;
      const wrappingLabel = htmlEl.closest('label');
      const ariaLabel = htmlEl.getAttribute('aria-label')?.trim() ?? '';
      const ariaLabelledBy = htmlEl.getAttribute('aria-labelledby')?.trim() ?? '';
      const text = htmlEl.textContent?.trim() ?? '';
      if (!text && !ariaLabel && !ariaLabelledBy && !explicitLabel && !wrappingLabel) {
        unlabeledControls.push(
          `${htmlEl.tagName.toLowerCase()}[data-testid="${htmlEl.getAttribute('data-testid') ?? ''}"]`,
        );
      }
    });

    const contrastViolations: ContrastViolation[] = [];
    const walker = document.createTreeWalker(document.body, NodeFilter.SHOW_TEXT);
    let node = walker.nextNode();
    while (node) {
      const parent = node.parentElement;
      const txt = node.textContent?.trim() ?? '';
      if (parent && txt.length > 0 && !parent.closest('.skip-link')) {
        const disabledParent = parent.closest('button:disabled, input:disabled, select:disabled');
        const style = getComputedStyle(parent);
        const rect = parent.getBoundingClientRect();
        if (!disabledParent && style.visibility !== 'hidden' && rect.width > 0 && rect.height > 0) {
          const bg = resolveBackground(parent);
          const fgParsed = parseRgba(style.color);
          const fg = compositeOver(fgParsed, bg);
          const ratio = contrastRatio(fg, bg);
          const fontSize = parseFloat(style.fontSize);
          const fontWeight = parseInt(style.fontWeight, 10) || 400;
          const isLarge = fontSize >= 24 || (fontSize >= 18.66 && fontWeight >= 700);
          const required = isLarge ? 3.0 : 4.5;
          if (ratio < required) {
            contrastViolations.push({
              tag: parent.tagName.toLowerCase(),
              text: txt.slice(0, 40),
              color: `rgb(${fg.join(',')})`,
              background: `rgb(${bg.join(',')})`,
              ratio: Number(ratio.toFixed(2)),
              required,
            });
          }
        }
      }
      node = walker.nextNode();
    }

    return {
      lang: document.documentElement.lang,
      title: document.title,
      mainCount: document.querySelectorAll('main#main-content').length,
      h1Count: document.querySelectorAll('h1').length,
      hasSkipLink: document.querySelector('a.skip-link[href="#main-content"]') !== null,
      hasActiveAriaCurrent: document.querySelector('nav a[aria-current="page"]') !== null,
      duplicateIds,
      unlabeledControls,
      contrastViolations,
    };
  });
}

test.describe('Etapa 9: Qualidade, Desempenho em Dois Dispositivos e Auditoria WCAG 2.2 AA', () => {
  test('aprova axe WCAG 2.2 AA, contraste >= 4.5:1, navegação por teclado e reflow 390px em /, /training e /room', async ({
    page,
  }) => {
    const pageErrors: string[] = [];
    page.on('pageerror', (err) => {
      pageErrors.push(err.message);
    });

    const frontendUrl = process.env['E2E_FRONTEND_URL'] ?? 'http://127.0.0.1:4200';
    const apiUrl = process.env['E2E_API_URL'] ?? 'http://127.0.0.1:5050';
    const routesToAudit = ['/', '/translator', '/training', '/room'];

    for (const route of routesToAudit) {
      await page.setViewportSize({ width: 1280, height: 800 });
      await page.goto(`${frontendUrl}${route}?api=${encodeURIComponent(apiUrl)}`);
      await expect(page.locator('main#main-content')).toBeVisible({ timeout: 15_000 });
      if (route === '/') {
        await expect(page.getByTestId('landing-demo-journey')).toBeVisible({ timeout: 15_000 });
      } else if (route === '/translator') {
        await expect(page.getByTestId('avatar-ready')).toHaveAttribute('data-ready', 'true');
      } else if (route === '/training') {
        await expect(page.getByTestId('tutor-show-correction-btn')).toBeVisible();
      } else if (route === '/room') {
        await expect(page.getByTestId('room-lobby-preview')).toBeVisible();
      }

      const axeResults = await new AxeBuilder({ page })
        .withTags(['wcag2a', 'wcag2aa', 'wcag21aa', 'wcag22aa'])
        .analyze();
      expect(
        axeResults.violations,
        `Violacoes axe em ${route}: ${JSON.stringify(axeResults.violations, null, 2)}`,
      ).toEqual([]);

      const semantic = await auditRouteSemanticsAndContrast(page);
      expect(semantic.lang).toBe('pt-BR');
      expect(semantic.title.length).toBeGreaterThan(0);
      expect(semantic.mainCount).toBe(1);
      expect(semantic.h1Count).toBe(1);
      expect(semantic.hasSkipLink).toBe(true);
      expect(semantic.hasActiveAriaCurrent).toBe(true);
      expect(semantic.duplicateIds).toEqual([]);
      expect(semantic.unlabeledControls).toEqual([]);
      expect(
        semantic.contrastViolations,
        `Contrast violations em ${route}: ${JSON.stringify(semantic.contrastViolations)}`,
      ).toEqual([]);

      // WCAG 2.2 AA 1.4.10 Reflow em 390px, 360px e 360x480 (simulando teclado virtual aberto)
      for (const vp of [
        { width: 390, height: 844 },
        { width: 360, height: 800 },
        { width: 360, height: 480 },
      ]) {
        await page.setViewportSize(vp);
        await page.waitForTimeout(150);
        const overflowPx = await page.evaluate(
          () => document.documentElement.scrollWidth - window.innerWidth,
        );
        expect(
          overflowPx,
          `Overflow horizontal em ${route} (${vp.width}x${vp.height})`,
        ).toBeLessThanOrEqual(1);
      }
    }

    // Validar ordem 1-coluna e alvo de toque (>= 44px) no Tradutor em 360px
    await page.setViewportSize({ width: 360, height: 800 });
    await page.goto(`${frontendUrl}/translator?api=${encodeURIComponent(apiUrl)}`);
    await expect(page.getByTestId('avatar-ready')).toHaveAttribute('data-ready', 'true', {
      timeout: 15_000,
    });
    const mobileTouchOk = await page.evaluate(() => {
      const btn = document.querySelector('[data-testid="via2-translate-btn"]') as HTMLElement;
      const modeTab = document.querySelector('[data-testid="mode-text-to-sign"]') as HTMLElement;
      const input = document.querySelector('[data-testid="via2-text-input"]') as HTMLElement;
      const avatar = document.querySelector('[data-testid="avatar-ready"]') as HTMLElement;
      return {
        btnHeight: btn.getBoundingClientRect().height,
        btnWidth: btn.getBoundingClientRect().width,
        tabHeight: modeTab.getBoundingClientRect().height,
        inputTop: input.getBoundingClientRect().top,
        btnTop: btn.getBoundingClientRect().top,
        avatarTop: avatar.getBoundingClientRect().top,
      };
    });
    expect(mobileTouchOk.btnHeight).toBeGreaterThanOrEqual(44);
    expect(mobileTouchOk.btnWidth).toBeGreaterThanOrEqual(300);
    expect(mobileTouchOk.tabHeight).toBeGreaterThanOrEqual(44);
    expect(mobileTouchOk.inputTop).toBeLessThan(mobileTouchOk.btnTop);
    expect(mobileTouchOk.btnTop).toBeLessThan(mobileTouchOk.avatarTop);

    // Fluxo completo somente por teclado (Skip link + Tab + Enter entre rotas)
    await page.setViewportSize({ width: 1280, height: 800 });
    await page.goto(`${frontendUrl}/?api=${encodeURIComponent(apiUrl)}`);
    await page.keyboard.press('Tab');
    await expect(page.locator('a.skip-link')).toBeFocused();
    await page.keyboard.press('Enter');

    await page.getByTestId('nav-training-link').focus();
    await page.keyboard.press('Enter');
    await expect(page).toHaveURL(/\/training/);
    await expect(page.getByTestId('nav-training-link')).toHaveAttribute('aria-current', 'page');

    await page.getByTestId('nav-room-link').focus();
    await page.keyboard.press('Enter');
    await expect(page).toHaveURL(/\/room/);
    await expect(page.getByTestId('nav-room-link')).toHaveAttribute('aria-current', 'page');

    expect(pageErrors).toEqual([]);
  });

  test('coleta perfil de desempenho (FPS + latência p50/p95) em dois perfis de dispositivo (Desktop e Mobile)', async ({
    browser,
  }) => {
    const frontendUrl = process.env['E2E_FRONTEND_URL'] ?? 'http://127.0.0.1:4200';
    const apiUrl = process.env['E2E_API_URL'] ?? 'http://127.0.0.1:5050';

    const profiles = [
      { name: 'desktop-1280x720', viewport: { width: 1280, height: 720 }, isMobile: false },
      { name: 'mobile-390x844', viewport: { width: 390, height: 844 }, isMobile: true },
    ];

    for (const profile of profiles) {
      const context = await browser.newContext({
        viewport: profile.viewport,
        isMobile: profile.isMobile,
      });
      const page = await context.newPage();
      const pageErrors: string[] = [];
      page.on('pageerror', (err) => {
        pageErrors.push(err.message);
      });

      try {
        await page.goto(`${frontendUrl}/?mode=sign-to-text&api=${encodeURIComponent(apiUrl)}`);
        await page.getByTestId('start-btn').click();
        await expect(page.getByTestId('connection-status')).toContainText('Conectado', {
          timeout: 20_000,
        });
        await expect(page.getByTestId('avatar-ready')).toHaveAttribute('data-ready', 'true', {
          timeout: 20_000,
        });

        await expect
          .poll(
            async () =>
              Number((await page.getByTestId('avatar-frames-count').textContent())?.trim() ?? '0'),
            {
              message: `Expected >= 15 echoed frames on ${profile.name}`,
              timeout: 35_000,
              intervals: [300],
            },
          )
          .toBeGreaterThanOrEqual(15);

        const metrics = {
          profile: profile.name,
          framesReceived: Number(
            (await page.getByTestId('avatar-frames-count').textContent())?.trim(),
          ),
          workerStatus: (await page.getByTestId('worker-status').textContent())?.trim(),
          workerFps: Number((await page.getByTestId('worker-fps').textContent())?.trim()),
          avatarFps: Number((await page.getByTestId('avatar-fps').textContent())?.trim()),
          rttP50Ms: Number((await page.getByTestId('rtt-p50-ms').textContent())?.trim()),
          rttP95Ms: Number((await page.getByTestId('rtt-p95-ms').textContent())?.trim()),
          e2eP50Ms: Number((await page.getByTestId('e2e-p50-ms').textContent())?.trim()),
          e2eP95Ms: Number((await page.getByTestId('e2e-p95-ms').textContent())?.trim()),
        };

        console.log(`PERF_PROFILE ${JSON.stringify(metrics)}`);

        expect(pageErrors).toEqual([]);
        expect(metrics.framesReceived).toBeGreaterThanOrEqual(15);
        expect(metrics.workerFps).toBeGreaterThan(0);
        expect(metrics.avatarFps).toBeGreaterThan(0);
        expect(metrics.rttP95Ms).toBeLessThan(250);
        expect(metrics.e2eP95Ms).toBeLessThan(250);
      } finally {
        await context.close();
      }
    }
  });
});
