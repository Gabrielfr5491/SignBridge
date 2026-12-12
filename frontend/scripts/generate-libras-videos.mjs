import fs from 'node:fs/promises';
import path from 'node:path';
import { chromium } from '@playwright/test';

const OUT_DIR = path.resolve(process.cwd(), 'public/assets/videos/libras');

const CLIPS = [
  {
    slug: 'intro-como-comecar',
    title: 'Como começar no SignBridge',
    durationMs: 2800,
    steps: [
      { label: '1. Escolha uma frase', hands: 'open', face: 'smile', rightY: 0.48, leftY: 0.62, dx: 0.14 },
      { label: '2. Veja o exemplo ilustrado', hands: 'present', face: 'neutral', rightY: 0.44, leftY: 0.46, dx: 0.22 },
      { label: '3. Toque em um sinal para praticar', hands: 'point', face: 'smile', rightY: 0.42, leftY: 0.64, dx: 0.12 },
    ],
    vtt: [
      { start: '00:00.000', end: '00:01.000', text: '1. Escolha uma frase de campus ou atendimento.' },
      { start: '00:01.000', end: '00:02.000', text: '2. Veja o exemplo ilustrado. Ele funciona sem ativar o 3D.' },
      { start: '00:02.000', end: '00:02.800', text: '3. Toque em um sinal para praticar no Tutor.' },
    ],
  },
  {
    slug: 'ola-onde-fica-o-banheiro',
    title: 'Olá, onde fica o banheiro?',
    durationMs: 2600,
    steps: [
      { label: 'OLÁ', hands: 'wave', face: 'smile', rightY: 0.34, leftY: 0.66, dx: 0.24 },
      { label: 'BANHEIRO', hands: 't-shape', face: 'question', rightY: 0.48, leftY: 0.56, dx: 0.12 },
      { label: 'ONDE? (sobrancelhas elevadas)', hands: 'question', face: 'question', rightY: 0.44, leftY: 0.44, dx: 0.2 },
    ],
    vtt: [
      { start: '00:00.000', end: '00:00.900', text: 'OLÁ — aceno aberto com expressão acolhedora' },
      { start: '00:00.900', end: '00:01.800', text: 'BANHEIRO — configuração de mão à frente do tronco' },
      { start: '00:01.800', end: '00:02.600', text: 'Pergunta (ONDE?) — sobrancelhas elevadas' },
    ],
  },
  {
    slug: 'preciso-de-ajuda-na-aula',
    title: 'Sou aluno e preciso de ajuda na aula',
    durationMs: 2600,
    steps: [
      { label: 'ALUNO', hands: 'present', face: 'neutral', rightY: 0.46, leftY: 0.48, dx: 0.14 },
      { label: 'PRECISAR', hands: 'claw', face: 'neutral', rightY: 0.46, leftY: 0.64, dx: 0.15 },
      { label: 'AJUDAR', hands: 'help', face: 'smile', rightY: 0.44, leftY: 0.5, dx: 0.08 },
    ],
    vtt: [
      { start: '00:00.000', end: '00:00.900', text: 'ALUNO — sinalização em espaço neutro' },
      { start: '00:00.900', end: '00:01.700', text: 'PRECISAR — movimento firme para frente' },
      { start: '00:01.700', end: '00:02.600', text: 'AJUDAR — apoio entre as duas mãos' },
    ],
  },
  {
    slug: 'quero-agua-por-favor',
    title: 'Quero água, por favor',
    durationMs: 2600,
    steps: [
      { label: 'QUERER', hands: 'claw', face: 'neutral', rightY: 0.48, leftY: 0.48, dx: 0.18 },
      { label: 'ÁGUA', hands: 'w-chin', face: 'neutral', rightY: 0.34, leftY: 0.66, dx: 0.1 },
      { label: 'POR FAVOR', hands: 'open', face: 'smile', rightY: 0.46, leftY: 0.66, dx: 0.09 },
    ],
    vtt: [
      { start: '00:00.000', end: '00:00.900', text: 'QUERER — mãos em garra puxando suavemente para o corpo' },
      { start: '00:00.900', end: '00:01.800', text: 'ÁGUA — polegar/L próximo ao queixo' },
      { start: '00:01.800', end: '00:02.600', text: 'POR FAVOR — palma suave no centro do peito' },
    ],
  },
  {
    slug: 'nao-quero-agua',
    title: 'Não quero água',
    durationMs: 2600,
    steps: [
      { label: 'NÃO (negação facial)', hands: 'point', face: 'negation', rightY: 0.38, leftY: 0.66, dx: 0.18 },
      { label: 'QUERER (com negação)', hands: 'claw', face: 'negation', rightY: 0.48, leftY: 0.48, dx: 0.18 },
      { label: 'ÁGUA', hands: 'w-chin', face: 'negation', rightY: 0.35, leftY: 0.66, dx: 0.1 },
    ],
    vtt: [
      { start: '00:00.000', end: '00:00.900', text: 'NÃO — movimento lateral do indicador e cabeça' },
      { start: '00:00.900', end: '00:01.800', text: 'QUERER — mantendo expressão facial de negação' },
      { start: '00:01.800', end: '00:02.600', text: 'ÁGUA — concluindo a frase negativa' },
    ],
  },
  {
    slug: 'eu-te-ajudo',
    title: 'Eu te ajudo',
    durationMs: 2200,
    steps: [
      { label: 'Início: próximo ao corpo', hands: 'help', face: 'smile', rightY: 0.5, leftY: 0.52, dx: 0.08 },
      { label: 'Movimento: Eu → Você', hands: 'help', face: 'smile', rightY: 0.44, leftY: 0.46, dx: 0.07 },
      { label: 'Término: direcionado ao interlocutor', hands: 'help', face: 'smile', rightY: 0.4, leftY: 0.42, dx: 0.06 },
    ],
    vtt: [
      { start: '00:00.000', end: '00:00.800', text: 'Início: mãos unidas próximas ao tronco' },
      { start: '00:00.800', end: '00:01.500', text: 'Movimento: deslocamento firme em direção a você' },
      { start: '00:01.500', end: '00:02.200', text: 'Término: direção Eu → Você concluída' },
    ],
  },
  {
    slug: 'sinal-ola',
    title: 'Sinal: OLÁ',
    durationMs: 2000,
    steps: [
      { label: 'Início: mão aberta à altura do rosto', hands: 'wave', face: 'smile', rightY: 0.34, leftY: 0.68, dx: 0.22 },
      { label: 'Movimento: aceno lateral suave', hands: 'wave', face: 'smile', rightY: 0.32, leftY: 0.68, dx: 0.28 },
      { label: 'Término: retorna neutro com sorriso', hands: 'open', face: 'smile', rightY: 0.44, leftY: 0.68, dx: 0.2 },
    ],
    vtt: [
      { start: '00:00.000', end: '00:00.700', text: 'Início: palma aberta próxima ao ombro/rosto' },
      { start: '00:00.700', end: '00:01.400', text: 'Movimento: aceno lateral suave' },
      { start: '00:01.400', end: '00:02.000', text: 'Término: retorno controlado à posição neutra' },
    ],
  },
  {
    slug: 'sinal-obrigado',
    title: 'Sinal: OBRIGADO',
    durationMs: 2000,
    steps: [
      { label: 'Início: dedos próximos à testa/queixo', hands: 'open', face: 'smile', rightY: 0.28, leftY: 0.68, dx: 0.1 },
      { label: 'Movimento: mão desce para frente', hands: 'open', face: 'smile', rightY: 0.38, leftY: 0.68, dx: 0.14 },
      { label: 'Término: palma aberta voltada à frente', hands: 'present', face: 'smile', rightY: 0.46, leftY: 0.68, dx: 0.16 },
    ],
    vtt: [
      { start: '00:00.000', end: '00:00.700', text: 'Início: mão aberta tocando suavemente a testa' },
      { start: '00:00.700', end: '00:01.400', text: 'Movimento: arco suave para frente' },
      { start: '00:01.400', end: '00:02.000', text: 'Término: leve inclinação de cabeça e palma à frente' },
    ],
  },
  {
    slug: 'sinal-querer',
    title: 'Sinal: QUERER',
    durationMs: 2000,
    steps: [
      { label: 'Início: mãos abertas à frente', hands: 'claw', face: 'neutral', rightY: 0.46, leftY: 0.46, dx: 0.2 },
      { label: 'Movimento: dedos fecham em garra para o corpo', hands: 'claw', face: 'neutral', rightY: 0.48, leftY: 0.48, dx: 0.15 },
      { label: 'Término: mãos próximas ao tronco', hands: 'claw', face: 'neutral', rightY: 0.52, leftY: 0.52, dx: 0.12 },
    ],
    vtt: [
      { start: '00:00.000', end: '00:00.700', text: 'Início: mãos à frente em formato aberto' },
      { start: '00:00.700', end: '00:01.400', text: 'Movimento: retração em garra em direção ao tronco' },
      { start: '00:01.400', end: '00:02.000', text: 'Término: pausa breve junto ao peito' },
    ],
  },
  {
    slug: 'sinal-agua',
    title: 'Sinal: ÁGUA',
    durationMs: 2000,
    steps: [
      { label: 'Início: mão em L próximo ao queixo', hands: 'w-chin', face: 'neutral', rightY: 0.34, leftY: 0.68, dx: 0.1 },
      { label: 'Movimento: toque suave e repetido no queixo', hands: 'w-chin', face: 'neutral', rightY: 0.36, leftY: 0.68, dx: 0.11 },
      { label: 'Término: retorno controlado', hands: 'w-chin', face: 'neutral', rightY: 0.38, leftY: 0.68, dx: 0.12 },
    ],
    vtt: [
      { start: '00:00.000', end: '00:00.700', text: 'Início: configuração em L com polegar junto ao queixo' },
      { start: '00:00.700', end: '00:01.400', text: 'Movimento: oscilação curta do indicador/punho' },
      { start: '00:01.400', end: '00:02.000', text: 'Término: pausa breve no ponto de articulação' },
    ],
  },
  {
    slug: 'sinal-ajudar',
    title: 'Sinal: AJUDAR',
    durationMs: 2000,
    steps: [
      { label: 'Início: mão de apoio e mão ativa juntas', hands: 'help', face: 'smile', rightY: 0.5, leftY: 0.52, dx: 0.08 },
      { label: 'Movimento: deslocamento na direção da ação', hands: 'help', face: 'smile', rightY: 0.44, leftY: 0.46, dx: 0.07 },
      { label: 'Término: conclusão direcional', hands: 'help', face: 'smile', rightY: 0.42, leftY: 0.44, dx: 0.06 },
    ],
    vtt: [
      { start: '00:00.000', end: '00:00.700', text: 'Início: punho fechado apoiado na palma aberta' },
      { start: '00:00.700', end: '00:01.400', text: 'Movimento: conjunto avança na direção do receptor' },
      { start: '00:01.400', end: '00:02.000', text: 'Término: postura final estabilizada' },
    ],
  },
];

function buildVttContent(cues) {
  const lines = ['WEBVTT', ''];
  for (const cue of cues) {
    lines.push(`${cue.start} --> ${cue.end}`);
    lines.push(cue.text);
    lines.push('');
  }
  return lines.join('\n');
}

async function main() {
  await fs.mkdir(OUT_DIR, { recursive: true });
  const browser = await chromium.launch({ headless: true, executablePath: process.env.CHROMIUM_PATH });
  const context = await browser.newContext();
  const page = await context.newPage();

  await page.setContent(`<!doctype html>
  <html><body style="margin:0;background:#27384b">
    <canvas id="stage" width="640" height="400"></canvas>
    <script>
      window.renderClip = async function(clip) {
        const canvas = document.getElementById('stage');
        const ctx = canvas.getContext('2d');
        const stream = canvas.captureStream(24);
        const mime = MediaRecorder.isTypeSupported('video/webm;codecs=vp8')
          ? 'video/webm;codecs=vp8'
          : 'video/webm';
        const recorder = new MediaRecorder(stream, { mimeType: mime, videoBitsPerSecond: 320000 });
        const chunks = [];
        recorder.ondataavailable = (ev) => { if (ev.data && ev.data.size > 0) chunks.push(ev.data); };

        const done = new Promise((resolve) => {
          recorder.onstop = async () => {
            const blob = new Blob(chunks, { type: mime });
            const buf = await blob.arrayBuffer();
            const bytes = Array.from(new Uint8Array(buf));
            resolve(bytes);
          };
        });

        function drawHand(cx, cy, style, flip) {
          ctx.save();
          ctx.translate(cx, cy);
          ctx.scale(flip ? -1 : 1, 1);
          ctx.fillStyle = '#E2B89B';
          ctx.strokeStyle = '#0D1420';
          ctx.lineWidth = 2;

          // Palm
          ctx.beginPath();
          ctx.roundRect(-16, -18, 32, 34, 10);
          ctx.fill();
          ctx.stroke();

          // Fingers
          const fingers = style === 'point'
            ? [false, true, false, false, false]
            : style === 'w-chin'
              ? [true, true, false, false, false]
              : [true, true, true, true, true];

          for (let i = 0; i < 5; i++) {
            const x = -14 + i * 7;
            const len = fingers[i] ? (i === 0 ? 16 : 24) : 9;
            const angle = i === 0 ? -0.55 : (i - 2) * (style === 'claw' ? 0.14 : 0.08);
            ctx.save();
            ctx.translate(x, i === 0 ? 4 : -16);
            ctx.rotate(angle);
            ctx.beginPath();
            ctx.roundRect(-3, -len, 6, len, 3);
            ctx.fill();
            ctx.stroke();
            ctx.restore();
          }
          ctx.restore();
        }

        function drawFrame(tNorm) {
          const W = canvas.width;
          const H = canvas.height;
          ctx.fillStyle = '#27384B';
          ctx.fillRect(0, 0, W, H);

          const stepCount = clip.steps.length;
          const scaled = Math.min(stepCount - 1, Math.floor(tNorm * stepCount));
          const nextIdx = Math.min(stepCount - 1, scaled + 1);
          const localT = (tNorm * stepCount) - scaled;
          const cur = clip.steps[scaled];
          const nxt = clip.steps[nextIdx];
          const lerp = (a, b) => a + (b - a) * localT;

          // Studio badge
          ctx.fillStyle = '#151F2E';
          ctx.beginPath();
          ctx.roundRect(16, 14, W - 32, 36, 8);
          ctx.fill();
          ctx.fillStyle = '#a0bedb';
          ctx.font = 'bold 14px sans-serif';
          ctx.fillText('ILUSTRAÇÃO · NÃO VALIDADA', 28, 37);
          ctx.fillStyle = '#CBD5E1';
          ctx.font = '600 13px sans-serif';
          ctx.fillText(clip.title, 315, 37);

          // Torso
          const cx = W * 0.5;
          ctx.fillStyle = '#151F2E';
          ctx.beginPath();
          ctx.moveTo(cx - 110, H - 30);
          ctx.quadraticCurveTo(cx - 102, H * 0.44, cx - 55, H * 0.42);
          ctx.lineTo(cx + 55, H * 0.42);
          ctx.quadraticCurveTo(cx + 102, H * 0.44, cx + 110, H - 30);
          ctx.closePath();
          ctx.fill();
          ctx.strokeStyle = '#3D526E';
          ctx.lineWidth = 2;
          ctx.stroke();

          // Neck & Head
          ctx.fillStyle = '#E2B89B';
          ctx.fillRect(cx - 14, H * 0.33, 28, 38);
          const yawShift = cur.face === 'negation' ? Math.sin(tNorm * Math.PI * 6) * 8 : 0;
          ctx.beginPath();
          ctx.ellipse(cx + yawShift, H * 0.25, 42, 50, 0, 0, Math.PI * 2);
          ctx.fill();
          ctx.strokeStyle = '#0D1420';
          ctx.lineWidth = 2;
          ctx.stroke();

          // Hair cap
          ctx.fillStyle = '#1A2433';
          ctx.beginPath();
          ctx.ellipse(cx + yawShift, H * 0.16, 44, 24, 0, Math.PI, Math.PI * 2);
          ctx.fill();

          // Eyes & brows (explicit grammatical non-manual marker)
          const browOffset = cur.face === 'question' ? -6 : cur.face === 'negation' ? 4 : 0;
          ctx.strokeStyle = '#0D1420';
          ctx.lineWidth = 3;
          ctx.beginPath();
          ctx.moveTo(cx - 22 + yawShift, H * 0.21 + browOffset);
          ctx.lineTo(cx - 8 + yawShift, H * 0.21 + browOffset);
          ctx.moveTo(cx + 8 + yawShift, H * 0.21 + browOffset);
          ctx.lineTo(cx + 22 + yawShift, H * 0.21 + browOffset);
          ctx.stroke();

          ctx.fillStyle = '#0D1420';
          ctx.beginPath();
          ctx.arc(cx - 15 + yawShift, H * 0.24, 3.2, 0, Math.PI * 2);
          ctx.arc(cx + 15 + yawShift, H * 0.24, 3.2, 0, Math.PI * 2);
          ctx.fill();

          // Mouth
          ctx.beginPath();
          ctx.lineWidth = 2.5;
          if (cur.face === 'smile') {
            ctx.arc(cx + yawShift, H * 0.30, 10, 0.15 * Math.PI, 0.85 * Math.PI);
          } else if (cur.face === 'question') {
            ctx.ellipse(cx + yawShift, H * 0.31, 6, 4, 0, 0, Math.PI * 2);
          } else {
            ctx.moveTo(cx - 9 + yawShift, H * 0.31);
            ctx.lineTo(cx + 9 + yawShift, H * 0.31);
          }
          ctx.stroke();

          // Arms & Hands
          const dx = lerp(cur.dx, nxt.dx) * W;
          const rY = lerp(cur.rightY, nxt.rightY) * H;
          const lY = lerp(cur.leftY, nxt.leftY) * H;
          const waveX = cur.hands === 'wave' ? Math.sin(tNorm * Math.PI * 6) * 16 : 0;

          ctx.strokeStyle = '#a0bedb';
          ctx.lineWidth = 10;
          ctx.lineCap = 'round';
          // Right arm (viewer left)
          ctx.beginPath();
          ctx.moveTo(cx - 72, H * 0.48);
          ctx.quadraticCurveTo(cx - 96, H * 0.66, cx - dx + waveX, rY);
          ctx.stroke();
          // Left arm (viewer right)
          ctx.beginPath();
          ctx.moveTo(cx + 72, H * 0.48);
          ctx.quadraticCurveTo(cx + 96, H * 0.66, cx + dx, lY);
          ctx.stroke();

          drawHand(cx - dx + waveX, rY, cur.hands, false);
          drawHand(cx + dx, lY, cur.hands, true);

          // Step caption strip
          ctx.fillStyle = '#0D1420';
          ctx.fillRect(0, H - 46, W, 46);
          ctx.fillStyle = '#F8FAFC';
          ctx.font = 'bold 16px sans-serif';
          ctx.textAlign = 'center';
          ctx.fillText(cur.label, W * 0.5, H - 17);
          ctx.textAlign = 'left';
        }

        recorder.start(100);
        const start = performance.now();
        while (true) {
          const elapsed = performance.now() - start;
          const tNorm = Math.min(1, elapsed / clip.durationMs);
          drawFrame(tNorm);
          if (elapsed >= clip.durationMs) break;
          await new Promise((r) => setTimeout(r, 40));
        }
        recorder.stop();
        return await done;
      };
    </script>
  </body></html>`);

  for (const clip of CLIPS) {
    const bytes = await page.evaluate((c) => window.renderClip(c), clip);
    const webmPath = path.join(OUT_DIR, `${clip.slug}.webm`);
    const vttPath = path.join(OUT_DIR, `${clip.slug}.vtt`);
    await fs.writeFile(webmPath, Buffer.from(bytes));
    await fs.writeFile(vttPath, buildVttContent(clip.vtt), 'utf8');
    console.log(`Generated ${clip.slug}.webm (${bytes.length} bytes)`);
  }

  await browser.close();
}

main().catch((err) => {
  console.error(err);
  process.exit(1);
});
