# Spike A — MediaPipe `HolisticLandmarker` em Web Worker com `OffscreenCanvas`

- **Data:** 2026-11-19
- **Branch:** `chore/etapa-0-spikes`
- **Veredito:** **`SEGUE`**

## 1. Descoberta de API (`@mediapipe/tasks-vision@1.2.3`)

Inspecionados `spikes/node_modules/@mediapipe/tasks-vision/vision.d.ts` e `vision_bundle.mjs`:

1. **`HolisticLandmarker` existe nativamente na v1.2.3** (não é necessário combinar 3 landmarkers separados).
2. **`HolisticLandmarkerOptions`** aceita `outputFaceBlendshapes: true` (camelCase no JS/TS) com `runningMode: 'VIDEO'`.
3. **`HolisticLandmarkerResult`** entrega diretamente:
   - `poseWorldLandmarks: Landmark[][]` e `poseLandmarks: NormalizedLandmark[][]`
   - `leftHandWorldLandmarks: Landmark[][]` e `leftHandLandmarks: NormalizedLandmark[][]`
   - `rightHandWorldLandmarks: Landmark[][]` e `rightHandLandmarks: NormalizedLandmark[][]`
   - `faceLandmarks: NormalizedLandmark[][]` e `faceBlendshapes: Classifications[]` (52 categorias Apple ARKit)
4. **Detalhe crítico para ES Module Web Worker (`{ type: 'module' }`):**
   `FilesetResolver.forVisionTasks(basePath, useModule)` recebe um segundo parâmetro `useModule` (padrão `false`). Passando **`useModule = true`**, ele seleciona `vision_wasm_module_internal.js` + `vision_wasm_module_internal.wasm`, evitando dependência de `<script>` DOM ou `importScripts()` em Worker clássico.

## 2. Evidência Executável no Chromium (`OffscreenCanvas` → `ImageBitmap` → Module Worker)

Testado via `spikes/spike-a-mediapipe-worker/index.html` + `worker.js` em Chromium headless (`156.0.8078.47`) com resolução `640×480` e transferência zero-copy de `ImageBitmap` (`bitmap.close()` no `finally` do Worker):

| Métrica | Delegate `GPU` (60 frames) | Delegate `CPU` (30 frames) |
|---|---|---|
| Inicialização WASM + modelo (`initTimeMs`) | **425,45 ms** | **494,89 ms** |
| Cold start 1º frame (`coldStartFirstFrameMs`) | **1.204,49 ms** | **364,66 ms** |
| Tempo médio steady-state (`detectAvgMs`, após 3 frames) | **15,27 ms (~65,5 FPS)** | **29,07 ms (~34,4 FPS)** |
| Latência `p50` (`detectP50Ms`) | **14,55 ms** | **29,40 ms** |
| Latência `p95` (`detectP95Ms`) | **21,71 ms** | **34,31 ms** |
| Latência E2E `p95` Worker ↔ Thread principal (`e2eP95Ms`) | **22,00 ms** | **34,52 ms** |
| FPS efetivo incluindo cold start (`effectiveFps`) | 27,54 FPS (em 60 frames) | 24,51 FPS (em 30 frames) |
| Erros JS / Worker (`errors`) | `[]` (0 erros) | `[]` (0 erros) |

## 3. Limitações do Teste e Mitigações Obrigatórias

1. **Frame sintético vs. pessoa real:** Os frames gerados em `OffscreenCanvas` no Spike A não continham rosto/mãos reais (`lastSampleCounts` = `0`), exercitando a etapa de detecção inicial do grafo sem acionar os subgrafos completos de malha facial (468 pontos) + 2 mãos simultâneas. O custo real com sinalizador humano em câmera será medido novamente na **Etapa 2 (Walking skeleton)** e na **Etapa 9 (Perfil de desempenho em dois dispositivos)**.
2. **Cold start do shader WebGL (~1,2 s):** O primeiro `detectForVideo` no delegate `GPU` compila shaders e inicializa buffers. **Decisão operacional:** executar 1 frame dummy de aquecimento (`warm-up`) logo após `createFromOptions` antes de liberar o botão de captura ou contagem regressiva do `/training`.
3. **Fallback automático `GPU` → `CPU`:** Manter fallback automático caso a criação do contexto WebGL2 no `OffscreenCanvas` falhe em algum driver/dispositivo.
4. **Plano B preservado:** Se em pessoa real o Worker cair abaixo de `20 FPS`, aplicar o Plano B documentado (captura com `requestVideoFrameCallback` na thread principal em resolução reduzida `480×360` ou Worker dedicado apenas ao cálculo de ossos).
