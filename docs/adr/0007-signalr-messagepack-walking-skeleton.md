# ADR 0007 — SignalR MessagePack, Worker Auto-Delegate e Telemetria do Walking Skeleton

- **Status:** Aceito (Etapa 2)
- **Data:** 2026-11-19

## Contexto

Na Etapa 2, conectamos o pipeline completo de ponta a ponta: captura de webcam no Angular 19 → extração holística em Web Worker (`@mediapipe/tasks-vision@1.2.3`) → transporte binário via SignalR + MessagePack para `SignHub` (`SignBridge.Api`) → eco em `HolisticEchoDto` → atualização de ossos da mão esquerda e blendshapes no avatar 3D (`three@0.187.0`).

Durante os testes reais ponta a ponta com Playwright + Chromium headless, identificamos dois comportamentos críticos de execução e interoperabilidade:

1. **Disputa de WebGL em rasterizadores por software (`SwiftShader`/`llvmpipe`):** Quando o Three.js renderiza o avatar 3D em WebGL no mesmo processo em que o MediaPipe Worker solicita `delegate: 'GPU'` sobre SwiftShader, os dois competem pelo rasterizador em CPU, derrubando a taxa de quadros para `~1,7 FPS` e causando cold-start de `~21,8 s`.
2. **Interoperabilidade JS ↔ C# no MessagePack (`number[]` vs `Float32Array`):** `@microsoft/signalr-protocol-msgpack@10.0.0` serializa arrays JS `number[]` diretamente como arrays MessagePack compatíveis com `IReadOnlyList<float>` em C#, enquanto `Float32Array` pode ser tratado como blob binário `bin` e rejeitado pelo desserializador.

## Decisões

1. **Hub binário `/hubs/sign` com `MessagePackHubProtocol`:**
   - Servidor em `Microsoft.AspNetCore.SignalR.Protocols.MessagePack@10.0.14`; cliente Angular em `@microsoft/signalr@10.0.0` + `@microsoft/signalr-protocol-msgpack@10.0.0`.
   - Limite `MaximumReceiveMessageSize = 256 KB` e CORS explícito para origens locais (`4200`, `4173` e `SIGNBRIDGE_ALLOWED_ORIGINS`).
   - Arrays de coordenadas e blendshapes trafegam como `number[]` (TypeScript) ↔ `IReadOnlyList<float>` (C#).
2. **Seleção automática de delegate no `vision.worker.ts`:**
   - Antes de criar `HolisticLandmarker`, o Worker sonda o renderer WebGL2 via `OffscreenCanvas` (`WEBGL_debug_renderer_info` / `gl.RENDERER`).
   - Se detectar rasterizador por software (`/swiftshader|llvmpipe|software|basic render/i`), seleciona **`CPU` (XNNPACK)** automaticamente para liberar o WebGL ao Three.js; em GPUs reais usa **`GPU`** com fallback automático para `CPU`.
3. **Separação explícita de telemetria (`Hub RTT` vs `E2E`):**
   - **RTT SignalR (`rttLastMs`, `p50`, `p95`):** mede apenas a ida e volta do contrato binário (`echoFrame` → `HolisticEchoDto`).
   - **Pipeline E2E (`e2eP50`, `e2eP95`):** mede captura → inferência Worker → Hub SignalR → aplicação no Avatar 3D, descartando apenas o 1º frame de cold-start na série steady-state.
4. **Testabilidade do Worker em Jest:**
   - A criação de `new Worker(new URL('./vision.worker', import.meta.url))` fica encapsulada no token `VISION_WORKER_FACTORY`, mapeado para mock leve em `jest.config.ts`.

## Consequências

- O E2E automatizado com câmera simulada roda em ~8,3 s com `RTT p95 = 6,2 ms`, `E2E p95 = 190,2 ms` e `0` erros de página mesmo sem GPU dedicada.
- Em desktop com GPU física, o Worker usa aceleração `GPU` automaticamente.

