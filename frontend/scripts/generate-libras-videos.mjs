/**
 * Grava os vídeos de demonstração (usados quando não há 3D ou API) com o próprio avatar do site.
 * Precisa do ffmpeg, da API em execução e de `npm run build`:
 *
 *   dotnet run --project ../src/SignBridge.Api -- --urls http://127.0.0.1:5050
 *   node e2e/serve-dist.mjs
 *   node scripts/generate-libras-videos.mjs [nome-do-vídeo ...]
 */
import { spawn } from 'node:child_process';
import fs from 'node:fs/promises';
import path from 'node:path';
import { chromium } from '@playwright/test';
import { build } from 'esbuild';

const SITE = process.env.E2E_FRONTEND_URL ?? 'http://127.0.0.1:4200';
const API = process.env.E2E_API_URL ?? 'http://127.0.0.1:5050';
const OUT_DIR = path.resolve(import.meta.dirname, '../public/assets/videos/sinais');
const FPS = 25;
const WIDTH = 800;
const HEIGHT = 500;
const BACKGROUND = '#e5edff';
const REST_FRAMES = 0.4 * FPS;
const MAX_FRAMES = 20 * FPS;

async function importTs(file) {
  const result = await build({
    entryPoints: [path.resolve(import.meta.dirname, '../src/app', file)],
    bundle: true,
    format: 'esm',
    write: false,
  });
  return import(`data:text/javascript;base64,${Buffer.from(result.outputFiles[0].contents).toString('base64')}`);
}

async function listVideos() {
  const { LOCAL_LIBRAS_DEMO_ENTRIES } = await importTs('translation/libras-demo-catalog.ts');
  const { TUTOR_REVIEWED_LESSONS } = await importTs('training/tutor-lessons.catalog.ts');
  const item = Object.values(LOCAL_LIBRAS_DEMO_ENTRIES)[0].items[0];
  return [
    ...Object.values(LOCAL_LIBRAS_DEMO_ENTRIES),
    ...TUTOR_REVIEWED_LESSONS.map((lesson) => ({
      ...lesson,
      items: [
        {
          ...item,
          conceptId: lesson.conceptId,
          gloss: lesson.title,
          clipUrl: `/api/clips/concepts/${lesson.conceptId.toLowerCase()}.glb?locale=LIBRAS-BR`,
        },
      ],
    })),
  ].map(({ videoUrl, posterUrl, items }) => ({
    slug: path.basename(videoUrl, '.webm'),
    poster: path.basename(posterUrl),
    items,
  }));
}

/** Troca o relógio da animação por um que só anda quando o script pede, para nenhum quadro se perder. */
function installSteppedClock() {
  let now = 1;
  let callbacks = [];
  window.requestAnimationFrame = (callback) => callbacks.push(callback);
  window.cancelAnimationFrame = () => undefined;
  window.stepFrame = (milliseconds) => {
    now += milliseconds;
    const due = callbacks;
    callbacks = [];
    due.forEach((callback) => callback(now));
  };
}

function captureFrame({ width, height, background }) {
  window.stepFrame(1000 / 25);
  const stage = document.querySelector('.sb-canvas-host canvas');
  const frame = (window.frameCanvas ??= Object.assign(document.createElement('canvas'), {
    width,
    height,
  }));
  const context = frame.getContext('2d');
  context.fillStyle = background;
  context.fillRect(0, 0, width, height);
  context.drawImage(stage, 0, 0, width, height);
  return {
    jpeg: frame.toDataURL('image/jpeg', 0.95).split(',')[1],
    sign: document.querySelector('[data-testid=via2-active-item]').textContent.trim(),
    done: Number(document.querySelector('[data-testid=via2-played-count]').textContent),
  };
}

function timestamp(frame) {
  return `00:${(frame / FPS).toFixed(3).padStart(6, '0')}`;
}

function buildVtt(items, starts, end) {
  const cues = items.map((item, i) => {
    const text = item.gloss.replaceAll('_', ' ');
    return `${timestamp(starts[i])} --> ${timestamp(starts[i + 1] ?? end)}\n${text}\n`;
  });
  return ['WEBVTT\n', ...cues].join('\n');
}

function encode(frames, file) {
  const args = `-y -loglevel error -f image2pipe -c:v mjpeg -r ${FPS} -i - -c:v libvpx -deadline good -cpu-used 1 -b:v 330k -crf 24 -g ${FPS} -pix_fmt yuv420p`;
  const ffmpeg = spawn('ffmpeg', [...args.split(' '), file], {
    stdio: ['pipe', 'inherit', 'inherit'],
  });
  frames.forEach((frame) => ffmpeg.stdin.write(frame));
  ffmpeg.stdin.end();
  return new Promise((resolve, reject) => {
    ffmpeg.on('error', reject);
    ffmpeg.on('close', (code) => (code ? reject(new Error(`ffmpeg: ${code}`)) : resolve()));
  });
}

async function record(browser, { slug, poster, items }) {
  // A API monta cada clipe na primeira vez; adiantar isso evita pausas entre os sinais do vídeo.
  await Promise.all(items.map((item) => fetch(API + item.clipUrl)));

  const page = await browser.newPage({ viewport: { width: 1280, height: 900 } });
  await page.addInitScript(installSteppedClock);
  await page.route('**/api/translate/text-to-sign', async (route) => {
    const response = await route.fetch();
    await route.fulfill({ response, json: { ...(await response.json()), items } });
  });
  await page.goto(`${SITE}/translator?api=${encodeURIComponent(API)}`);
  await page.addStyleTag({
    content: `.sb-canvas-host { width: ${WIDTH}px !important; height: ${HEIGHT}px !important; }`,
  });
  await page.locator('[data-testid=avatar-ready][data-ready=true]').waitFor({ state: 'attached' });

  await page.getByTestId('via2-text-input').fill('oi');
  await page.getByTestId('via2-translate-btn').click();
  await page.getByTestId('via2-gloss-list').waitFor();

  const frames = [];
  const starts = [];
  let last = '';
  let resting = 0;
  while (resting < REST_FRAMES + 0.5 * FPS) {
    if (frames.length > MAX_FRAMES) throw new Error(`${slug}: a sequência não terminou`);
    const { jpeg, sign, done } = await page.evaluate(captureFrame, {
      width: WIDTH,
      height: HEIGHT,
      background: BACKGROUND,
    });
    const playing = done < items.length;
    if (playing && sign !== last && starts.length === done) {
      starts.push(frames.length);
      last = sign;
    }
    if (starts.length > 0) frames.push(Buffer.from(jpeg, 'base64'));
    resting = playing ? 0 : resting + 1;
  }
  await page.close();

  const middle = Math.round(((starts[1] ?? frames.length - resting) + starts[0]) / 2);
  await fs.writeFile(path.join(OUT_DIR, poster), frames[middle]);
  await fs.writeFile(path.join(OUT_DIR, `${slug}.vtt`), buildVtt(items, starts, frames.length));
  await encode(frames, path.join(OUT_DIR, `${slug}.webm`));
  console.log(`${slug}: ${(frames.length / FPS).toFixed(1)} s`);
}

const only = process.argv.slice(2);
const videos = (await listVideos()).filter(({ slug }) => !only.length || only.includes(slug));
const browser = await chromium.launch({
  executablePath: process.env.CHROMIUM_PATH,
  args: ['--enable-webgl', '--use-gl=angle', '--use-angle=swiftshader'],
});
try {
  for (const video of videos) await record(browser, video);
} finally {
  await browser.close();
}
