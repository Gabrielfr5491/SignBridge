# Progresso do Projeto — SignBridge 3D

Última atualização: **2026-11-19** · Branch atual: **`feat/etapa-3-matematica`**

## Quadro Geral das Etapas

| Etapa | Branch | Camada | Status | Evidência / Commit |
|---|---|---|---|---|
| **0. Descoberta e Spikes de Risco** | `chore/etapa-0-spikes` → `main` (`v0.1.0`) | MVP | **Concluída** | [`docs/spikes/`](spikes/) · [`docs/adr/`](adr/) · tag `v0.1.0` |
| **1. Fundação, contratos e qualidade automática** | `feat/etapa-1-fundacao` → `main` (`v0.2.0`) | MVP | **Concluída** | `SignBridge.sln`, `frontend/`, `.githooks/`, CI e contratos MessagePack · tag `v0.2.0` |
| **2. Walking skeleton ponta a ponta** | `feat/etapa-2-esqueleto` → `main` (`v0.3.0`) | MVP | **Concluída** | Webcam → Worker MediaPipe → SignalR MessagePack (`SignHub`) → Avatar 3D (`brunette-t.glb`) + E2E Playwright · tag `v0.3.0` |
| **3. Motor matemático espacial em TDD** | `feat/etapa-3-matematica` | MVP | **Concluída** (aguardando confirmação do usuário) | 5 módulos em [`SignBridge.Core/Geometry/`](../src/SignBridge.Core/Geometry/), `65/65` testes (incl. FsCheck) e **98,68% de linhas** (`93,72%` branches) em `SignBridge.Core` |
| 4. Pivô Semântico, regionalismos e datilologia | `feat/etapa-4-pivo` | MVP/V1 | Pendente | — |
| 5. Avatar 3D, rigging e Via 2 | `feat/etapa-5-avatar` | MVP | Pendente | — |
| 6. IA e Via 1 (sinal → voz e texto) | `feat/etapa-6-ia` | MVP/V1 | Pendente | — |
| 7. Estúdio `/training` e tutor biomecânico | `feat/etapa-7-estudio` | V1 | Pendente | — |
| 8. Via 3, sala WebRTC e triagem médica | `feat/etapa-8-sala` | V1/V2 | Pendente | — |
| 9. Qualidade, desempenho, acessibilidade e validação | `feat/etapa-9-qualidade` | Todas | Pendente | — |
| 10. Deploy, documentação e material da banca | `feat/etapa-10-entrega` | Todas | Pendente | — |

---

## Resumo da Etapa 3 (Motor Matemático Espacial em TDD)

Todos os módulos foram implementados por TDD estrito (RED → GREEN → REFACTOR) em `SignBridge.Core`, sem alterações em `frontend/`:

1. **`feat(core): scale-invariant normalizer and axis converter`** ([`CoordinateAxisConverter.cs`](../src/SignBridge.Core/Geometry/CoordinateAxisConverter.cs), [`AnatomicalNormalizer.cs`](../src/SignBridge.Core/Geometry/AnatomicalNormalizer.cs), [`AnatomicalNormalizerAndAxisConverterTests.cs`](../tests/SignBridge.Tests/Geometry/AnatomicalNormalizerAndAxisConverterTests.cs)):
   - Conversão MediaPipe world → glTF 2.0 (`det = +1`, Y para cima, Z para frente) com flag de espelhamento horizontal separada (ADR 0002).
   - Normalização anatômica centrada no ponto médio dos ombros e escalada pela distância biacromial (guarda `D >= 1e-4 m`), mais propriedade FsCheck (`MaxTest = 200`) provando invariância afim sob escala e translação.
2. **`feat(core): 3D One-Euro filter`** ([`OneEuroFilterOptions.cs`](../src/SignBridge.Core/Geometry/OneEuroFilterOptions.cs), [`OneEuroFilter3D.cs`](../src/SignBridge.Core/Geometry/OneEuroFilter3D.cs), [`OneEuroQuaternionFilter.cs`](../src/SignBridge.Core/Geometry/OneEuroQuaternionFilter.cs), [`OneEuroFilterTests.cs`](../tests/SignBridge.Tests/Geometry/OneEuroFilterTests.cs)):
   - Filtro 1€ com padrões `fcmin = 1,0 Hz`, `beta = 0,007` e `dcutoff = 1,0 Hz` para `Vector3` e `Quaternion` (via `Slerp`, alinhamento de hemisfério antipodal e normalização).
   - Testes comprovando redução de jitter em trajetórias senoidais ruidosas e menor atraso de fase em movimentos rápidos frente a filtro passa-baixa estático.
3. **`feat(core): directional verb analyzer`** ([`DirectionalVerbDirection.cs`](../src/SignBridge.Core/Geometry/DirectionalVerbDirection.cs), [`DirectionalVerbAnalyzer.cs`](../src/SignBridge.Core/Geometry/DirectionalVerbAnalyzer.cs), [`DirectionalVerbAnalyzerTests.cs`](../tests/SignBridge.Tests/Geometry/DirectionalVerbAnalyzerTests.cs)):
   - Classificação do deslocamento `ΔV = P_final − P_inicial` nos códigos `1S_TO_2S`, `2S_TO_1S`, `LEFT_TO_RIGHT`, `RIGHT_TO_LEFT` e `NONE` nos eixos X, Y e Z, com limiar mínimo (`0,25`) e banda de histerese (`0,15`).
4. **`feat(core): medical collision detector`** ([`AnatomicalRegion.cs`](../src/SignBridge.Core/Geometry/AnatomicalRegion.cs), [`AnatomicalCollisionModels.cs`](../src/SignBridge.Core/Geometry/AnatomicalCollisionModels.cs), [`AnatomicalCollisionDetector.cs`](../src/SignBridge.Core/Geometry/AnatomicalCollisionDetector.cs), [`AnatomicalCollisionDetectorTests.cs`](../tests/SignBridge.Tests/Geometry/AnatomicalCollisionDetectorTests.cs)):
   - Colisão mão-região (`Head`, `LeftChest`, `RightChest`, `Abdomen`), pontuação facial de dor em `[0, 1]` via `browDown`, `eyeSquint` e `mouthStretch`, e avaliação de apoio à comunicação sempre acompanhada de aviso não diagnóstico e confirmação humana obrigatória (ADR 0005).
5. **`feat(core): biomechanical tutor evaluator`** ([`TutorFeedbackModels.cs`](../src/SignBridge.Core/Geometry/TutorFeedbackModels.cs), [`BiomechanicalTutorEvaluator.cs`](../src/SignBridge.Core/Geometry/BiomechanicalTutorEvaluator.cs), [`BiomechanicalTutorEvaluatorTests.cs`](../tests/SignBridge.Tests/Geometry/BiomechanicalTutorEvaluatorTests.cs)):
   - Erro geodésico angular normalizado e avaliado em precisão `double` (`0,0°` na identidade `q` vs `q` e `q` vs `-q` dentro de `1e-3°`), três faixas (`< 15°` `#10B981`, `15–25°` `#F59E0B`, `> 25°` `#EF4444` com dica textual em português), suporte a canhoto e propriedade FsCheck (`MaxTest = 200`) para axiomas métricos.

- **Evidência de Testes e Cobertura (`Release`, Coverlet XPlat):**
  - **Build (`SignBridge.sln`, `Release`):** `0` avisos, `0` erros.
  - **Testes .NET (`SignBridge.Tests`):** **`65/65` aprovados** (`0` falhas, `0` ignorados).
  - **Cobertura `SignBridge.Core`:** **`98,68%` de linhas (`524/531`)** e **`93,72%` de branches** (meta ≥ 90%).

---

## Resumo das Etapas Anteriores

- **Etapa 2 (`v0.3.0`):** Walking skeleton ponta a ponta (`HolisticEchoDto`, `SignHub` MessagePack, `vision.worker.ts`, `SignHubService`, `AvatarStageComponent` com `brunette-t.glb` e Playwright E2E com `Hub RTT p50 = 2,6 ms / p95 = 6,2 ms`, `Pipeline E2E p50 = 147,7 ms / p95 = 190,2 ms`, `15` quadros entregues e `0` erros).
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
- Coleta de cobertura Coverlet em Linux exige permissão para `Mutex` nomeado do .NET (fora de sandbox restrito que bloqueie `/dev/shm` ou mutex de IPC).
- Pendente para etapas futuras: confirmação do revisor surdo (Etapas 4 e 9) e eventual ajuste da identidade Git local (`Gabriel <gabriel@signbridge.local>`).
