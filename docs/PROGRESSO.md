# Progresso do Projeto — SignBridge 3D

Última atualização: **2026-11-19** · Branch atual: **`feat/etapa-2-esqueleto`**

## Quadro Geral das Etapas

| Etapa | Branch | Camada | Status | Evidência / Commit |
|---|---|---|---|---|
| **0. Descoberta e Spikes de Risco** | `chore/etapa-0-spikes` → `main` (`v0.1.0`) | MVP | **Concluída** | [`docs/spikes/`](spikes/) · [`docs/adr/`](adr/) · tag `v0.1.0` |
| **1. Fundação, contratos e qualidade automática** | `feat/etapa-1-fundacao` → `main` (`v0.2.0`) | MVP | **Concluída** | `SignBridge.sln`, `frontend/`, `.githooks/`, CI e contratos MessagePack · tag `v0.2.0` |
| **2. Walking skeleton ponta a ponta** | `feat/etapa-2-esqueleto` | MVP | **Concluída** (aguardando confirmação do usuário) | Webcam → Worker MediaPipe → SignalR MessagePack (`SignHub`) → Avatar 3D (`brunette-t.glb`) + E2E Playwright |
| 3. Motor matemático espacial em TDD | `feat/etapa-3-matematica` | MVP | Pendente | — |
| 4. Pivô Semântico, regionalismos e datilologia | `feat/etapa-4-pivo` | MVP/V1 | Pendente | — |
| 5. Avatar 3D, rigging e Via 2 | `feat/etapa-5-avatar` | MVP | Pendente | — |
| 6. IA e Via 1 (sinal → voz e texto) | `feat/etapa-6-ia` | MVP/V1 | Pendente | — |
| 7. Estúdio `/training` e tutor biomecânico | `feat/etapa-7-estudio` | V1 | Pendente | — |
| 8. Via 3, sala WebRTC e triagem médica | `feat/etapa-8-sala` | V1/V2 | Pendente | — |
| 9. Qualidade, desempenho, acessibilidade e validação | `feat/etapa-9-qualidade` | Todas | Pendente | — |
| 10. Deploy, documentação e material da banca | `feat/etapa-10-entrega` | Todas | Pendente | — |

---

## Resumo da Etapa 2 (Walking Skeleton Ponta a Ponta)

- **Backend (`SignBridge.Api` + `SignBridge.Core`):**
  - Novo contrato binário imutável [`HolisticEchoDto`](../src/SignBridge.Core/Contracts/HolisticEchoDto.cs) validado com round-trip MessagePack e reflexão de imutabilidade.
  - Hub [`SignHub`](/hubs/sign) em [`SignHub.cs`](../src/SignBridge.Api/Hubs/SignHub.cs) com protocolo `MessagePackHubProtocol` e sequência por conexão (`EchoFrame`).
  - Testes de integração em [`SignHubMessagePackIntegrationTests.cs`](../tests/SignBridge.Tests/Hubs/SignHubMessagePackIntegrationTests.cs) via `WebApplicationFactory<Program>`.
- **Frontend Angular 19 (`frontend/`):**
  - Web Worker [`vision.worker.ts`](../frontend/src/app/vision/vision.worker.ts) com `HolisticLandmarker` (`@mediapipe/tasks-vision@1.2.3`) e seleção automática `GPU` vs `CPU` XNNPACK em software renderers.
  - Transporte [`SignHubService`](../frontend/src/app/transport/sign-hub.service.ts) com `@microsoft/signalr@10.0.0` + `@microsoft/signalr-protocol-msgpack@10.0.0`.
  - Palco 3D [`AvatarStageComponent`](../frontend/src/app/avatar/avatar-stage.component.ts) carregando `brunette-t.glb` (`three@0.187.0`), aplicando o eco nos ossos do braço/mão esquerda (`left-hand-kinematics.ts`) e morph targets faciais, além de botão manual de pulso e flag separada de espelhamento selfie.
- **Medição Real no Teste E2E Playwright com Câmera Simulada ([`walking-skeleton.spec.ts`](../frontend/e2e/walking-skeleton.spec.ts)):**
  - Ambiente: Chromium `156.0.8078.47` headless (`--use-fake-device-for-media-stream`, SwiftShader WebGL) ↔ `SignBridge.Api` local (`127.0.0.1:5050`).
  - **Quadros recebidos pelo Avatar:** `15` (em 8,3 s) · **`pageErrors`:** `[]` (`0` erros).
  - **SignalR MessagePack RTT (ida e volta):** `último = 2,4 ms` · **`p50 = 2,6 ms`** · **`p95 = 6,2 ms`** (orçamento ≤ 250 ms).
  - **Pipeline E2E steady-state (Worker MediaPipe CPU + Hub + Avatar):** **`p50 = 147,7 ms`** · **`p95 = 190,2 ms`**.
  - **Worker / Avatar FPS (headless sem GPU física):** `Worker = 6,2 FPS` (`Pronto (CPU)`), `Avatar = 18,8 FPS` (renderização software SwiftShader; validação em GPU de hardware será feita na Etapa 9).

---

## Resumo das Etapas Anteriores

- **Etapa 1 (`v0.2.0`):** `SignBridge.sln` (6 projetos Clean Architecture), `TreatWarningsAsErrors`, `.editorconfig`, Angular 19 strict, hooks `pre-commit`/`pre-push`, CI e contratos binários MessagePack (`HolisticFramePayload`, `UnifiedTranslationResult`, `SignToSignPacketDto`, `TargetAvatarCommandDto`).
- **Etapa 0 (`v0.1.0`):** Spikes A, B, C, D e ADRs `0001`–`0005`.

### ADRs Registrados
- [`0001-runtime-and-library-versions.md`](adr/0001-runtime-and-library-versions.md)
- [`0002-coordinate-system-and-mirroring.md`](adr/0002-coordinate-system-and-mirroring.md)
- [`0003-database-and-semantic-pivot.md`](adr/0003-database-and-semantic-pivot.md)
- [`0004-avatar-selection-and-licensing.md`](adr/0004-avatar-selection-and-licensing.md)
- [`0005-privacy-lgpd-and-medical-triage-ethics.md`](adr/0005-privacy-lgpd-and-medical-triage-ethics.md)
- [`0006-messagepack-binary-wire-contracts.md`](adr/0006-messagepack-binary-wire-contracts.md)
- [`0007-signalr-messagepack-walking-skeleton.md`](adr/0007-signalr-messagepack-walking-skeleton.md)

---

## Decisões / Pendências Abertas
- Escopo integral confirmado pelo usuário (**sem cortes** — MVP + V1 + V2 completos).
- Pendente para etapas futuras: confirmação do revisor surdo (Etapas 4 e 9) e eventual ajuste da identidade Git local (`Gabriel <gabriel@signbridge.local>`).
