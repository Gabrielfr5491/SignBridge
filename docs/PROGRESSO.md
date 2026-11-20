# Progresso do Projeto — SignBridge 3D

Última atualização: **2026-11-19** · Branch atual: **`feat/etapa-1-fundacao`**

## Quadro Geral das Etapas

| Etapa | Branch | Camada | Status | Evidência / Commit |
|---|---|---|---|---|
| **0. Descoberta e Spikes de Risco** | `chore/etapa-0-spikes` → `main` (`v0.1.0`) | MVP | **Concluída** | [`docs/spikes/`](spikes/) · [`docs/adr/`](adr/) · tag `v0.1.0` |
| **1. Fundação, contratos e qualidade automática** | `feat/etapa-1-fundacao` | MVP | **Concluída** (aguardando confirmação do usuário) | `SignBridge.sln`, `frontend/`, `.githooks/`, CI e contratos MessagePack |
| 2. Walking skeleton ponta a ponta | `feat/etapa-2-esqueleto` | MVP | Pendente | — |
| 3. Motor matemático espacial em TDD | `feat/etapa-3-matematica` | MVP | Pendente | — |
| 4. Pivô Semântico, regionalismos e datilologia | `feat/etapa-4-pivo` | MVP/V1 | Pendente | — |
| 5. Avatar 3D, rigging e Via 2 | `feat/etapa-5-avatar` | MVP | Pendente | — |
| 6. IA e Via 1 (sinal → voz e texto) | `feat/etapa-6-ia` | MVP/V1 | Pendente | — |
| 7. Estúdio `/training` e tutor biomecânico | `feat/etapa-7-estudio` | V1 | Pendente | — |
| 8. Via 3, sala WebRTC e triagem médica | `feat/etapa-8-sala` | V1/V2 | Pendente | — |
| 9. Qualidade, desempenho, acessibilidade e validação | `feat/etapa-9-qualidade` | Todas | Pendente | — |
| 10. Deploy, documentação e material da banca | `feat/etapa-10-entrega` | Todas | Pendente | — |

---

## Resumo da Etapa 1 (Fundação e Contratos)

- **Clean Architecture `.NET 10`:** solution `SignBridge.sln` com os 6 projetos (`Core`, `ML`, `Rigging3D`, `Nlp`, `Api`, `Tests`), `TreatWarningsAsErrors=true`, analisadores Roslyn (`latest-recommended`), `.editorconfig` e testes verificando que `Core` não depende das camadas externas.
- **Contratos Binários Imutáveis (`SignBridge.Core.Contracts`):** `HolisticFramePayload`, `UnifiedTranslationResult`, `SignToSignPacketDto` e `TargetAvatarCommandDto` como `sealed record` imutáveis (`init`-only) com `[MessagePackObject]` e chaves `camelCase` ([ADR 0006](adr/0006-messagepack-binary-wire-contracts.md)), validados com testes de round-trip.
- **Frontend Angular 19 Strict:** aplicação standalone em `frontend/` (`ChangeDetectionStrategy.OnPush`, Signals, TypeScript `strict: true`, proibido `any`), tokens do design system escuro (`#0F111A`, `#181B28`, paleta do tutor `#10B981`/`#F59E0B`/`#EF4444`), ESLint flat config + Prettier + Jest.
- **Qualidade Automática e CI:** hooks `.githooks/pre-commit` (rápido) e `.githooks/pre-push` (Release + cobertura + formatação + build produção), com pipeline espelhado em `.github/workflows/ci.yml`; comprovado que o `pre-commit` bloqueia commits quando o build falha.

### ADRs Registrados
- [`0001-runtime-and-library-versions.md`](adr/0001-runtime-and-library-versions.md)
- [`0002-coordinate-system-and-mirroring.md`](adr/0002-coordinate-system-and-mirroring.md)
- [`0003-database-and-semantic-pivot.md`](adr/0003-database-and-semantic-pivot.md)
- [`0004-avatar-selection-and-licensing.md`](adr/0004-avatar-selection-and-licensing.md)
- [`0005-privacy-lgpd-and-medical-triage-ethics.md`](adr/0005-privacy-lgpd-and-medical-triage-ethics.md)
- [`0006-messagepack-binary-wire-contracts.md`](adr/0006-messagepack-binary-wire-contracts.md)

---

## Resumo da Etapa 0 (Concluída — Tag `v0.1.0`)

| Spike | Veredito | Evidência Principal | Relatório |
|---|---|---|---|
| **A — Visão no Worker** | **`SEGUE`** | `@mediapipe/tasks-vision@1.2.3` (`HolisticLandmarker`, `useModule=true`) em Module Web Worker + `OffscreenCanvas`: `detectP50Ms=14,55 ms`, `detectP95Ms=21,71 ms` (~65,5 FPS steady-state em `GPU`) e `detectP50Ms=29,40 ms` (~34,4 FPS steady-state em `CPU`) | [`spike-a-mediapipe-worker.md`](spikes/spike-a-mediapipe-worker.md) |
| **B — Avatar 3D** | **`SEGUE`** | `brunette-t.glb` (CC BY-NC 4.0, 2,74 MiB): `67` ossos, **`15/15` ossos/mão**, **`52/52` ARKit blendshapes**, `0` erros no `gltf-validator`, dedo rotacionado `45,837°` + morph targets aplicados no Three.js | [`spike-b-avatar.md`](spikes/spike-b-avatar.md) |
| **C — Rigging em C#** | **`SEGUE`** | `SharpGLTF.Toolkit@1.0.7` (.NET 10, `TreatWarningsAsErrors=true`) gerou `rotating-bone.glb` (4.020 bytes) com **`0` erros e `0` avisos** no Khronos `gltf-validator`; rotação exata de `90°` no Three.js | [`spike-c-sharpgltf.md`](spikes/spike-c-sharpgltf.md) |
| **D — Datasets & Vocabulário** | **`SEGUE COM PLANO B PREVISTO`** | Inventário verificado (`MINDS-Libras` CC BY 4.0 LIVE, `ASL Citizen` LIVE, `MALTA-LIBRAS` LIVE, `SignBank/Corpus UFSC` LIVE); **40 `ConceptId`s** definidos com itens linguísticos marcados como `PENDENTE_VALIDACAO` | [`spike-d-datasets-vocab.md`](spikes/spike-d-datasets-vocab.md) |

---

## Decisões / Observações Registradas pelo Usuário
- **Escopo integral confirmado:** usuário confirmou que **não há necessidade de corte de funcionalidades** (entregar MVP + V1 + V2 completos).
- **Decisões em aberto para as etapas futuras (não bloqueiam a Etapa 2):**
  1. Confirmar disponibilidade do revisor surdo antes da Etapa 4/Etapa 9 para validar glosas, regionalismos e datilologia.
  2. Ajustar `git config user.name/email` definitivo se desejar substituir `Gabriel <gabriel@signbridge.local>`.
