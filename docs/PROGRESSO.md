# Progresso do Projeto — SignBridge 3D

Última atualização: **2026-11-21** · Branch atual: **`feat/etapa-10-entrega`**

## Quadro Geral das Etapas

| Etapa | Branch | Camada | Status | Evidência / Commit |
|---|---|---|---|---|
| **0. Descoberta e Spikes de Risco** | `chore/etapa-0-spikes` → `main` (`v0.1.0`) | MVP | **Concluída** | [`docs/spikes/`](spikes/) · [`docs/adr/`](adr/) · tag `v0.1.0` |
| **1. Fundação, contratos e qualidade automática** | `feat/etapa-1-fundacao` → `main` (`v0.2.0`) | MVP | **Concluída** | `SignBridge.sln`, `frontend/`, `.githooks/`, CI e contratos MessagePack · tag `v0.2.0` |
| **2. Walking skeleton ponta a ponta** | `feat/etapa-2-esqueleto` → `main` (`v0.3.0`) | MVP | **Concluída** | Webcam → Worker MediaPipe → SignalR MessagePack (`SignHub`) → Avatar 3D (`brunette-t.glb`) + E2E Playwright · tag `v0.3.0` |
| **3. Motor matemático espacial em TDD** | `feat/etapa-3-matematica` → `main` (`v0.4.0`) | MVP | **Concluída** | 5 módulos em [`SignBridge.Core/Geometry/`](../src/SignBridge.Core/Geometry/), `65/65` testes (incl. FsCheck) e `98,68%` linhas em `Core` · tag `v0.4.0` |
| **4. Pivô Semântico, regionalismos e datilologia** | `feat/etapa-4-pivo` → `main` (`v0.5.0`) | MVP/V1 | **Concluída** | PostgreSQL/EF Core + migration `InitialSemanticPivot`, cache `FrozenDictionary`, `CrossSignTranslationService`, `89/89` testes e `96,15%` linhas em `Core` · tag `v0.5.0` |
| **5. Avatar 3D, rigging e Via 2** | `feat/etapa-5-avatar` → `main` (`v0.6.0`) | MVP | **Concluída** | `BoneKinematicsCalculator`, `AvatarAnimationBuilder` (`66/66` clipes no `gltf-validator` com `0` erros), `SignBridge.Nlp`, `AvatarViewerComponent`, `110/110` .NET, `18/18` Jest e `3/3` Playwright E2E · tag `v0.6.0` |
| **6. IA e Via 1 (sinal → voz e texto)** | `feat/etapa-6-ia` → `main` (`v0.7.0`) | MVP/V1 | **Concluída** | Pipeline Python 3.12 (`uv`) + ONNX BiGRU (`libras.onnx`/`asl.onnx` `bootstrap-synthetic`), `OnnxSignClassifier` (`0 B` alocados no `BenchmarkDotNet`), `KineticActionSpotter`, `DeterministicGlossToSentenceService`, `SignHub.StreamHolisticFrame`, `124/124` .NET, `24/24` Jest e `4/4` Playwright E2E · tag `v0.7.0` |
| **7. Estúdio `/training` e tutor biomecânico** | `feat/etapa-7-estudio` → `main` (`v0.8.0`) | V1 | **Concluída** | Endpoints LGPD `/api/training` e `/api/tutor`, rota lazy `/training`, overlay 3 faixas + modo canhoto, `128/128` .NET, `28/28` Jest e `5/5` Playwright E2E · tag `v0.8.0` |
| **8. Via 3, sala WebRTC e triagem médica** | `feat/etapa-8-sala` → `main` (`v0.9.0`) | V1/V2 | **Concluída** | Hub `/hubs/room` (WebRTC + PiP + Zero-LLM `LIBRAS ↔ ASL`), `/api/room/ice-config`, `/api/triage/evaluate`, `132/132` .NET, `35/35` Jest e `6/6` Playwright E2E · tag `v0.9.0` |
| **9. Qualidade, desempenho, acessibilidade e validação** | `feat/etapa-9-qualidade` → `main` (`v0.10.0-rc1`) | Todas | **Concluída** | [`docs/QUALIDADE.md`](QUALIDADE.md), [`docs/validacao/`](validacao/), carga `20` salas (`p95 = 112,75 ms`), auditoria LGPD, `@axe-core/playwright` (`0` violações WCAG 2.2 AA), `138/138` .NET (`96,30%` `Core`), `35/35` Jest e `8/8` Playwright E2E · tag `v0.10.0-rc1` |
| **10. Deploy, documentação e material da banca** | `feat/etapa-10-entrega` | Todas | **Concluída** (aguardando confirmação do usuário para merge final e `v1.0.0`) | `docker-compose.yml` (`api` + `frontend` Nginx + `postgres` auto-migrate + profile `ollama`), `render.yaml`, `frontend/vercel.json`, `config.js`, [`docs/DEPLOY.md`](DEPLOY.md), [`docs/TCC.md`](TCC.md), [`docs/banca/slides.html`](banca/slides.html), [`ROTEIRO_APRESENTACAO.md`](banca/ROTEIRO_APRESENTACAO.md) e [`README.md`](../README.md) |

---

## Resumo da Etapa 10 (Deploy, Empacotamento, Manuscrito do TCC e Material da Banca)

- **Execução em Um Comando & Nuvem (`docker-compose.yml`, `render.yaml`, `frontend/vercel.json`):**
  - [`Dockerfile.api`](../Dockerfile.api) (multi-stage `.NET 10`, usuário não-root `app`, endpoint `/health`) e [`Program.cs`](../src/SignBridge.Api/Program.cs) com suporte opcional a `SIGNBRIDGE_AUTO_MIGRATE=true`.
  - [`Dockerfile.frontend`](../Dockerfile.frontend), [`docker/nginx.conf`](../docker/nginx.conf) (proxy reverso `/api/` e WebSocket `/hubs/`) e [`docker/frontend-entrypoint.sh`](../docker/frontend-entrypoint.sh) injetando `config.js` em runtime; resolvedor centralizado [`api-base-url.ts`](../frontend/src/app/config/api-base-url.ts) (`?api=` → `__SIGNBRIDGE_CONFIG__` → fallback local) coberto por testes unitários.
  - [`docker-compose.yml`](../docker-compose.yml) sobe `postgres:16-alpine` + `api` + `frontend` (`http://localhost:4200`) em `docker compose up --build`, além de perfil opcional `--profile ollama` e variáveis padronizadas em [`.env.example`](../.env.example).
  - Manifestos de produção em nuvem: [`render.yaml`](../render.yaml) (API Render), [`frontend/vercel.json`](../frontend/vercel.json) (SPA Angular na Vercel) e documentação Supabase em [`docs/DEPLOY.md`](DEPLOY.md).
- **Documentação Final & Material da Banca (`docs/` + `README.md`):**
  - [`docs/TCC.md`](TCC.md): manuscrito completo em Português (Problema, Objetivos, Revisão de Literatura, Método Spec-Driven TDD + Pivô Semântico, Resultados Empíricos verificados da Etapa 9, Limitações Honestas e Referências).
  - [`docs/banca/slides.html`](banca/slides.html): apresentação HTML5 autônoma (11 slides com gráficos SVG de cobertura/latência, tema de alto contraste e navegação por teclado sem dependências CDN externas) acompanhada de [`docs/banca/ROTEIRO_APRESENTACAO.md`](banca/ROTEIRO_APRESENTACAO.md) (`8–10 min` conforme Seção 8 + Plano B).
  - [`README.md`](../README.md) atualizado com diagrama Mermaid da arquitetura, comandos de inicialização rápida, métricas consolidadas e aviso explícito sobre LGPD/limitações.

---

## Resumo da Etapa 9 (Qualidade, Desempenho, Acessibilidade WCAG 2.2 AA e Auditoria LGPD) — `v0.10.0-rc1`

- **Auditoria & Relatório Oficial (`docs/QUALIDADE.md` e `docs/validacao/`):**
  - Consolidado [`docs/QUALIDADE.md`](QUALIDADE.md) com medições reais de latência, FPS em dois perfis de dispositivo, acurácia/memória, cobertura Coverlet/Jest, auditoria `axe-core` WCAG 2.2 AA e auditoria LGPD.
  - Estruturados os protocolos de validação humana em campo (mantendo status `PENDENTE_VALIDACAO` sem inventar dados): [`PROTOCOLO_REVISOR_SURDO.md`](validacao/PROTOCOLO_REVISOR_SURDO.md) e [`ROTEIRO_USABILIDADE_SUS.md`](validacao/ROTEIRO_USABILIDADE_SUS.md).
- **Hardening Backend, Carga em 20 Salas, LGPD & ARKit (`src/SignBridge.ML/`, `tests/SignBridge.Tests/`):**
  - Alinhados os índices base-0 ARKit 52 de [`KineticActionSpotter.cs`](../src/SignBridge.ML/KineticActionSpotter.cs) (`10, 11, 23..26, 29, 30, 41..45`) com [`arkit-blendshapes.ts`](../frontend/src/app/contracts/arkit-blendshapes.ts) e ampliados os testes em [`KineticActionSpotterTests.cs`](../tests/SignBridge.Tests/ML/KineticActionSpotterTests.cs).
  - [`BilingualRoomLoadTests.cs`](../tests/SignBridge.Tests/Api/BilingualRoomLoadTests.cs): `20` salas simultâneas (`40` clientes WebSocket/MessagePack), `100` traduções `LIBRAS-BR → ASL-US` concorrentes + `20` relés blendshape, com **`p50 = 9,61 ms`**, **`p95 = 112,75 ms`**, **`p99 = 113,54 ms`** e **`max = 152,00 ms`** (`0` perdas/vazamentos).
  - [`LgpdPrivacyAuditTests.cs`](../tests/SignBridge.Tests/Api/LgpdPrivacyAuditTests.cs): validados portão `400` sem consentimento, rejeição de todas as variantes de mídia bruta (`videoBase64`, `rawVideo`, `audioBase64`, `imageBase64`, `frameDataUrl`), retenção estritamente landmarks-only com exclusão (`404` após `DELETE`) e obrigatoriedade de `requiresHumanConfirmation` + aviso não-diagnóstico.
- **Acessibilidade WCAG 2.2 AA & Perfilamento em 2 Perfis (`frontend/`):**
  - Corrigida violação `aria-prohibited-attr` apontada pelo `axe-core` adicionando `role="img"` em [`avatar-viewer.component.ts`](../frontend/src/app/avatar/avatar-viewer.component.ts) e `role="region"` no PiP de [`bilingual-call-room.component.html`](../frontend/src/app/room/bilingual-call-room.component.html).
  - Ajustados contrastes com `--sb-tutor-error-text: #fca5a5` em [`_tokens.scss`](../frontend/src/styles/_tokens.scss), fundo escuro em `.sb-band-pill` em [`tutor-hand-overlay.component.scss`](../frontend/src/app/training/tutor-hand-overlay.component.scss), botões `.sb-btn-danger` em [`training-studio.component.scss`](../frontend/src/app/training/training-studio.component.scss), reflow mobile `390×844` em [`app.component.scss`](../frontend/src/app/app.component.scss) / [`bilingual-call-room.component.scss`](../frontend/src/app/room/bilingual-call-room.component.scss) e `aria-current="page"` em [`app.component.html`](../frontend/src/app/app.component.html).
  - [`quality-perf-a11y.spec.ts`](../frontend/e2e/quality-perf-a11y.spec.ts): `0` violações no `@axe-core/playwright` (`wcag2a..wcag22aa`), `0` violações de contraste (`>= 4,5:1`), navegação `Tab`/`Enter` completa e reflow `<= 1 px` em `/`, `/training` e `/room`; perfil Desktop (`1280×720`, `avatarFps = 20,2`, `e2eP95 = 149,4 ms`) e Mobile (`390×844`, `avatarFps = 26,1`, `e2eP95 = 247,1 ms`) sob SwiftShader CPU.
- **Evidências Coletadas (`Release` + Coverlet + Jest + Playwright):**
  - **`.NET Release`:** `0` avisos, `0` erros, **`138/138` testes aprovados**; Coverlet: `SignBridge.Core` **`96,30%`** linhas (`1277/1326`) / **`85,96%`** branches, `Rigging3D` **`91,15%`**, `Nlp` **`87,06%`**, `ML` **`83,75%`**, `Api` `24,75%` (`84,23%` excl. migrations).
  - **Frontend:** `eslint` `0` erros, Prettier OK, Jest **`17/17` (`35/35`)**, `ng build` OK; Playwright E2E: **`8/8` aprovados em `1,3 m`**, `0` `pageErrors`.

---

## Resumo da Etapa 8 (Via 3 LIBRAS ↔ ASL, Sala WebRTC PiP e Triagem Médica) — `v0.9.0`

- **Backend Sala Bilíngue, Sinalização WebRTC & Triagem (`src/SignBridge.Api/Hubs/`, `src/SignBridge.Api/Room/`):**
  - [`BilingualSignRoomHub.cs`](../src/SignBridge.Api/Hubs/BilingualSignRoomHub.cs) em `/hubs/room` (SignalR + MessagePack): entrada em sala com idioma regional (`JoinRoom`/`UpdateLocale`), relé P2P WebRTC (`SendOffer`, `SendAnswer`, `SendIceCandidate` → `ReceiveWebRtcSignal`), streaming a 30 FPS (`StreamRoomFrame`) e envio direto no Pivô (`SendConceptSign` → `ReceiveAvatarCommand`), além do canal numérico exclusivo para os `52` blendshapes faciais (`SendLiveBlendshapes` → `ReceiveLiveBlendshapes`).
  - [`BilingualRoomCoordinator.cs`](../src/SignBridge.Api/Room/BilingualRoomCoordinator.cs): mantém filtros [`OneEuroFilter3D`](../src/SignBridge.Core/Geometry/OneEuroFilter3D.cs), detector de movimento [`KineticActionSpotter`](../src/SignBridge.ML/KineticActionSpotter.cs) e classificadores ONNX por participante, traduzindo `LIBRAS ↔ ASL` diretamente pelo [`CrossSignTranslationService`](../src/SignBridge.Core/Pivot/CrossSignTranslationService.cs) (sem LLM) com preservação de vetores direcionais e das `52` expressões faciais.
  - [`IceServerConfigurationProvider.cs`](../src/SignBridge.Api/Room/IceServerConfigurationProvider.cs) (`GET /api/room/ice-config`) com STUN padrão e suporte a TURN configurável via `Turn:Urls`/`SIGNBRIDGE_TURN_URLS`.
  - [`MedicalTriageService.cs`](../src/SignBridge.Api/Room/MedicalTriageService.cs) (`POST /api/triage/evaluate`): aplica [`AnatomicalCollisionDetector`](../src/SignBridge.Core/Geometry/AnatomicalCollisionDetector.cs) + escore ponderado de dor nos `52` blendshapes alinhados aos índices base-0 de [`arkit-blendshapes.ts`](../frontend/src/app/contracts/arkit-blendshapes.ts) (`10, 11, 29, 30, 41, 42`), exigindo `consentAccepted = true`, rejeitando mídia bruta (`400 BadRequest`) e emitindo aviso não-diagnóstico com `requiresHumanConfirmation = true`.
- **Frontend Angular 19 `/room`, Avatar PiP & Painel Médico (`frontend/src/app/room/`, `frontend/src/app/medical/`):**
  - Rota lazy `/room` em [`app.routes.ts`](../frontend/src/app/app.routes.ts) e barra de navegação atualizada no [`AppComponent`](../frontend/src/app/app.component.ts).
  - [`BilingualRoomService`](../frontend/src/app/room/bilingual-room.service.ts) e [`BilingualCallRoomComponent`](../frontend/src/app/room/bilingual-call-room.component.ts): vídeo P2P WebRTC com [`AvatarViewerComponent`](../frontend/src/app/avatar/avatar-viewer.component.ts) em modo Picture-in-Picture (`[compact]="true"` e `[attr.data-blendshape-peak]`), seletor regional (`LIBRAS-BR`, `LIBRAS-BA`, `LIBRAS-SP`, `ASL-US`), legendas acessíveis, TTS opcional e degradação automática para `degraded-subtitles-only` quando TURN/ICE falha.
  - [`MedicalTriageService`](../frontend/src/app/medical/medical-triage.service.ts) e [`MedicalTriagePanelComponent`](../frontend/src/app/medical/medical-triage-panel.component.ts): aviso permanente não-diagnóstico (`role="note"`), portão explícito de consentimento LGPD antes de avaliar alertas e confirmação humana obrigatória em cada ocorrência.
- **Evidências Coletadas (`Release` + Frontend + E2E):**
  - **Build `.NET Release`:** `0` avisos, `0` erros; **`132/132` testes aprovados** (inclui [`BilingualRoomAndTriageTests.cs`](../tests/SignBridge.Tests/Api/BilingualRoomAndTriageTests.cs) testando ICE config, bloqueio LGPD, signaling P2P, pivô `LIBRAS-BR → ASL-US` `< 250 ms` e `StreamRoomFrame` com alerta de dor torácica esquerda).
  - **Cobertura Coverlet (`Release`):** `SignBridge.Core` **`96,22%`** linhas (`1276/1326`) / **`85,71%`** branches; `SignBridge.Rigging3D` **`91,15%`** linhas (`680/746`) / **`80,93%`** branches; `SignBridge.Nlp` **`87,06%`** linhas (`781/897`) / **`60,77%`** branches; `SignBridge.ML` **`83,24%`** linhas (`328/394`) / **`68,83%`** branches; `SignBridge.Api` `24,58%` total (**`83,65%`** excl. migrations EF Core).
  - **Frontend Angular 19:** `eslint` (`0` erros), `prettier --check` OK, Jest **`17/17` suítes / `35/35` testes aprovados**, `ng build --configuration production` (`1,02 MB` initial / `236,19 kB` est. + chunk `bilingual-call-room-component` `36,81 kB`).
  - **Playwright E2E (`chromium` headless + `SignBridge.Api`):** **`6/6` aprovados em `52,1 s`**, `0` `pageErrors`: [`bilingual-room-triage.spec.ts`](../frontend/e2e/bilingual-room-triage.spec.ts) (`11,1 s`, 2 abas `LIBRAS-BR → ASL-US` `<= 250 ms`, `verb_help.glb` HTTP `200`, relé facial `> 0.5`, falha TURN preservando legenda `WATER`, consentimento + alerta torácico + confirmação humana), [`training-studio-tutor.spec.ts`](../frontend/e2e/training-studio-tutor.spec.ts) (`19,1 s`), [`via1-sign-to-speech.spec.ts`](../frontend/e2e/via1-sign-to-speech.spec.ts) (`2,4 s`), [`via2-text-to-avatar.spec.ts`](../frontend/e2e/via2-text-to-avatar.spec.ts) (`3,7 s` + `6,4 s`) e [`walking-skeleton.spec.ts`](../frontend/e2e/walking-skeleton.spec.ts) (`7,4 s`, `15` quadros, `Hub RTT p50 = 2,5 ms`, `Pipeline E2E p50 = 145,9 ms / p95 = 175,6 ms`, `avatarFps = 20,2`).

---

## Resumo da Etapa 7 (Estúdio `/training`, Privacidade LGPD e Tutor Biomecânico) — `v0.8.0`

- **Backend Dual-Purpose & LGPD (`src/SignBridge.Api/Training/`):**
  - [`TrainingStudioModels.cs`](../src/SignBridge.Api/Training/TrainingStudioModels.cs) e [`TrainingStudioService.cs`](../src/SignBridge.Api/Training/TrainingStudioService.cs): exigem `consentAccepted = true` e `consentVersion`, rejeitam (`400`) qualquer propriedade de mídia bruta (`videoBase64`, `rawVideo`, `audio`, `image`, etc.), convertem landmarks para glTF, geram `.glb` com filtro One-Euro validado por `AvatarAnimationBuilder.ValidateGlb` e gravam JSON compatível com [`tools/dataset_miner.py`](../tools/dataset_miner.py) (`--mode studio`) e exclusão completa via `DELETE /api/training/participants/{participantId}`.
  - [`TutorReferencePoseCatalog.cs`](../src/SignBridge.Api/Training/TutorReferencePoseCatalog.cs) e [`BiomechanicalTutorService.cs`](../src/SignBridge.Api/Training/BiomechanicalTutorService.cs): avaliam as `15` articulações da mão com [`BiomechanicalTutorEvaluator`](../src/SignBridge.Core/Geometry/BiomechanicalTutorEvaluator.cs) (`applyAnatomicalClamping: false` para não mascarar erros acima de `25°`), suporte ao modo canhoto (`leftHanded=true` + `mirrorTargetForLeftHanded=true`) e medição de latência.
- **Frontend Angular 19 `/training` & Tutor Visual (`frontend/src/app/training/`):**
  - Rota *lazy* `/training` em [`app.routes.ts`](../frontend/src/app/app.routes.ts) com navegação no [`AppComponent`](../frontend/src/app/app.component.ts) preservando walking skeleton e Vias 1/2 em `/`.
  - [`TrainingStudioComponent`](../frontend/src/app/training/training-studio.component.ts): portão de consentimento LGPD, contagem regressiva + janela de `3 s` (`90` quadros), seleção dos 40 conceitos/regiões (`LIBRAS-BR`, `LIBRAS-BA`, `LIBRAS-SP`, `ASL-US`), pré-visualização imediata no [`AvatarViewerComponent`](../frontend/src/app/avatar/avatar-viewer.component.ts), exclusão LGPD e botões de simulação biomecânica.
  - [`TutorHandOverlayComponent`](../frontend/src/app/training/tutor-hand-overlay.component.ts): overlay `<canvas>` com paleta de 3 faixas (`#10B981`, `#F59E0B`, `#EF4444`) e dicas textuais acessíveis (`role="status"`).
- **Evidências Coletadas (`Release` + Frontend + E2E):**
  - **Build `.NET Release`:** `0` avisos, `0` erros; **`128/128` testes aprovados** (inclui [`TrainingStudioAndTutorTests.cs`](../tests/SignBridge.Tests/Api/TrainingStudioAndTutorTests.cs)).
  - **Cobertura Coverlet (`Release`):** `SignBridge.Core` **`96,15%`** linhas (`1275/1326`) / **`85,71%`** branches; `SignBridge.Rigging3D` **`91,15%`** linhas (`680/746`) / **`80,93%`** branches; `SignBridge.Nlp` **`87,07%`** linhas (`781/897`) / **`60,77%`** branches; `SignBridge.ML` **`82,99%`** linhas (`327/394`) / **`68,18%`** branches; `SignBridge.Api` `19,22%` total (**`82,69%`** excl. migrations EF Core).
  - **Frontend Angular 19:** `eslint` (`0` erros), `prettier --check` OK, Jest **`13/13` suítes / `28/28` testes aprovados**, `ng build --configuration production` (`1,02 MB` initial / `235,28 kB` est. + chunk `training-studio-component` `27,21 kB`).
  - **Playwright E2E (`chromium` headless + `SignBridge.Api`):** **`5/5` aprovados em `46,1 s`**, `0` `pageErrors`: [`training-studio-tutor.spec.ts`](../frontend/e2e/training-studio-tutor.spec.ts) (`21,7 s`, consentimento LGPD, captura 3 s + `.glb` no avatar, tutor Verde/Vermelho/canhoto `≤ 100 ms`, exclusão retornando `404`), [`via1-sign-to-speech.spec.ts`](../frontend/e2e/via1-sign-to-speech.spec.ts) (`2,5 s`), [`via2-text-to-avatar.spec.ts`](../frontend/e2e/via2-text-to-avatar.spec.ts) (`5,8 s` + `6,5 s`) e [`walking-skeleton.spec.ts`](../frontend/e2e/walking-skeleton.spec.ts) (`7,5 s`, `15` quadros, `Hub RTT p50 = 3,1 ms`, `Pipeline E2E p50 = 143,7 ms / p95 = 175,9 ms`, `avatarFps = 21,4`).

---

## Resumo da Etapa 6 (IA, Inferência Zero-Alocação e Via 1) — `v0.7.0`

- **Pipeline Offline Python 3.12 + `uv` (`tools/`):**
  - [`tools/mvp_catalog.py`](../tools/mvp_catalog.py), [`tools/dataset_miner.py`](../tools/dataset_miner.py) (tensor `(T=30, F=162)` em espaço glTF normalizado pelos ombros, aumento SO(3) `±10°` sem inversão especular e split estrito por indivíduo `8/2/2`) e [`tools/train_export_onnx.py`](../tools/train_export_onnx.py) (BiGRU exportado para `models/libras.onnx` e `models/asl.onnx` com `827.567` bytes cada, mais fixture [`tiny-sign-classifier.onnx`](../tests/SignBridge.Tests/Fixtures/tiny-sign-classifier.onnx) para CI).
  - Testes Python (`pytest`): **`6/6` aprovados** ([`test_ml_pipeline.py`](../tools/tests/test_ml_pipeline.py)); métricas em [`docs/ml/libras_metrics.json`](ml/libras_metrics.json) e [`docs/ml/asl_metrics.json`](ml/asl_metrics.json): acurácia em sinalizantes não vistos `1.0` (`onnxruntime` `1.0`, discrepância máxima PyTorch vs ONNX `5,72 × 10⁻⁶`). Origem documentada em [`docs/ML_REPORT.md`](ML_REPORT.md) como `bootstrap-synthetic` até o estúdio `/training` (Etapa 7).
- **Motor .NET Zero-Alocação & Benchmarks (`SignBridge.ML/` + `SignBridge.Benchmarks/`):**
  - [`SignFeatureLayout.cs`](../src/SignBridge.ML/SignFeatureLayout.cs), [`KineticActionSpotter.cs`](../src/SignBridge.ML/KineticActionSpotter.cs) (histerese `0.35 / 0.18`, mínimo `6` frames, concordância direcional e pistas faciais ARKit) e [`OnnxSignClassifier.cs`](../src/SignBridge.ML/OnnxSignClassifier.cs) (`InferenceSession` singleton com buffers fixos, `OrtValue.CreateTensorValueWithData`, `OrtIoBinding` e `ArrayPool<float>`).
  - **`BenchmarkDotNet v0.15.8` (`.NET 10.0.14` Release):** `Naive_Before_Allocating` = `455,1 μs` / `21.288 B` (Gen0 `9,7656`) → `Optimized_After_ZeroAlloc` = **`377,5 μs` / `0 B` gerenciados** (`Alloc Ratio = 0,00`, `Mean Ratio = 0,83`).
- **Síntese Glosa → Frase & Via 1 Assíncrona (`SignBridge.Nlp/` + `SignBridge.Api/Via1/` + Angular 19):**
  - [`DeterministicGlossToSentenceService.cs`](../src/SignBridge.Nlp/DeterministicGlossToSentenceService.cs) (`Temperature = 0.1`, `Seed = 42`, JSON Schema estrito, cache e fallback para [`RuleBasedGlossToSentenceSynthesizer.cs`](../src/SignBridge.Nlp/RuleBasedGlossToSentenceSynthesizer.cs)) e endpoint `POST /api/translate/gloss-to-sentence`.
  - [`Via1ClassifierRegistry.cs`](../src/SignBridge.Api/Via1/Via1ClassifierRegistry.cs), [`Via1SessionCoordinator.cs`](../src/SignBridge.Api/Via1/Via1SessionCoordinator.cs) e `SignHub.StreamHolisticFrame` emitindo `"TranslationUpdate"` em duas etapas via MessagePack (`IsFinal = false` imediato + `IsFinal = true` assíncrono via `IHubContext`).
  - Frontend Angular 19 com [`GlossToSentenceService`](../frontend/src/app/translation/gloss-to-sentence.service.ts), [`SpeechSynthesisService`](../frontend/src/app/translation/speech-synthesis.service.ts) (`pt-BR`/`en-US` com degradação segura), [`Via1PanelComponent`](../frontend/src/app/translation/via1-panel.component.ts) e [`SignHubService.streamHolisticFrame`](../frontend/src/app/transport/sign-hub.service.ts).
- **Evidências Coletadas (`Release` + Frontend + E2E):**
  - **Build `.NET Release`:** `0` avisos, `0` erros; **`124/124` testes aprovados** (incluindo [`KineticActionSpotterTests.cs`](../tests/SignBridge.Tests/ML/KineticActionSpotterTests.cs), [`OnnxSignClassifierTests.cs`](../tests/SignBridge.Tests/ML/OnnxSignClassifierTests.cs), [`GlossToSentenceServiceTests.cs`](../tests/SignBridge.Tests/Nlp/GlossToSentenceServiceTests.cs) e [`Via1EndpointsIntegrationTests.cs`](../tests/SignBridge.Tests/Api/Via1EndpointsIntegrationTests.cs)).
  - **Cobertura Coverlet (`Release`):** `SignBridge.Core` **`96,15%`** linhas (`1275/1326`) / **`85,71%`** branches; `SignBridge.Rigging3D` **`91,15%`** linhas (`680/746`) / **`80,93%`** branches; `SignBridge.Nlp` **`87,07%`** linhas (`781/897`) / **`60,77%`** branches; `SignBridge.ML` **`82,99%`** linhas (`327/394`) / **`68,18%`** branches; `SignBridge.Api` `12,48%` total (**`76,67%`** excl. migrations EF Core).
  - **Frontend Angular 19:** `eslint` (`0` erros), `prettier --check` OK, Jest **`10/10` suítes / `24/24` testes aprovados**, `ng build --configuration production` (`1,02 MB` initial / `231,84 kB` est.).
  - **Playwright E2E (`chromium` headless + `SignBridge.Api`):** **`4/4` aprovados em `25,8 s`**, `0` `pageErrors`: [`via1-sign-to-speech.spec.ts`](../frontend/e2e/via1-sign-to-speech.spec.ts) (`3,5 s`), [`via2-text-to-avatar.spec.ts`](../frontend/e2e/via2-text-to-avatar.spec.ts) (`5,9 s` + `6,8 s`) e [`walking-skeleton.spec.ts`](../frontend/e2e/walking-skeleton.spec.ts) (`7,8 s`, `17` quadros, `Hub RTT p50 = 2,7 ms`, `Pipeline E2E p50 = 130,5 ms / p95 = 179 ms`, `avatarFps = 21,2` sob SwiftShader).

---

## Resumo da Etapa 5 (Avatar 3D, Rigging e Via 2) — `v0.6.0`

- **Cinemática & Exportação `.glb` (`SignBridge.Rigging3D/` + `SignBridge.Api/Clips/`):**
  - [`HumanoidBoneNames.cs`](../src/SignBridge.Rigging3D/Kinematics/HumanoidBoneNames.cs), [`JointAngleLimits.cs`](../src/SignBridge.Rigging3D/Kinematics/JointAngleLimits.cs) (limites anatômicos por articulação e unwrap de Euler `> ±90°`) e [`BoneKinematicsCalculator.cs`](../src/SignBridge.Rigging3D/Kinematics/BoneKinematicsCalculator.cs) calculando quaternions de braços e `15` ossos por mão.
  - [`AvatarAnimationBuilder.cs`](../src/SignBridge.Rigging3D/Export/AvatarAnimationBuilder.cs) com `SharpGLTF.Toolkit@1.0.7`: SLERP pelo menor arco, filtro `OneEuroQuaternionFilter` opcional, preservação das rotações bind de clavícula (`LeftShoulder`/`RightShoulder`) de `brunette-t.glb` e validação estrita (`ModelRoot.ReadGLB(..., ValidationMode.Strict)`) antes de retornar ou servir bytes.
  - [`MvpClipLibraryGenerator.cs`](../src/SignBridge.Rigging3D/Export/MvpClipLibraryGenerator.cs) e [`ValidatedClipStore.cs`](../src/SignBridge.Api/Clips/ValidatedClipStore.cs): biblioteca inicial autoral de **`66` clipes** (`40` conceitos MVP + `26` letras `A–Z`) servidos em `/api/clips/concepts/{conceptId}` e `/api/clips/letters/{letter}`.
- **Síntese PT-BR / EN-US → Glosa (`SignBridge.Nlp/` + `SignBridge.Api/Via2/`):**
  - [`DeterministicTextToGlossService.cs`](../src/SignBridge.Nlp/DeterministicTextToGlossService.cs) (`Microsoft.Extensions.AI@11.0.0` + `OllamaSharp@5.5.2`) configurado com `Temperature = 0.1`, `Seed = 42`, `ChatResponseFormat.ForJsonSchema<LlmGlossResponseSchema>()`, cache por frase em memória e timeout com reserva automática para [`RuleBasedTextToGlossSynthesizer.cs`](../src/SignBridge.Nlp/RuleBasedTextToGlossSynthesizer.cs).
  - [`Via2TranslationModels.cs`](../src/SignBridge.Api/Via2/Via2TranslationModels.cs) e endpoint `POST /api/translate/text-to-sign` retornando sequência de conceitos, vetores direcionais, dicas faciais e URLs de datilologia para termos OOV.
- **Visualizador 3D & Via 2 no Angular (`frontend/src/app/`):**
  - [`AvatarViewerComponent`](../frontend/src/app/avatar/avatar-viewer.component.ts): `THREE.AnimationMixer` com `crossFadeTo(0.22, false)`, `clip.clone()` (evita colisão em letras repetidas), pré-carregamento, morph targets ARKit 52 e manutenção integral da telemetria/controles da Etapa 2 (substituindo o antigo `AvatarStageComponent`).
  - [`animation-queue.controller.ts`](../frontend/src/app/avatar/animation-queue.controller.ts), [`TextToSignService`](../frontend/src/app/translation/text-to-sign.service.ts), [`SpeechRecognitionService`](../frontend/src/app/translation/speech-recognition.service.ts) (`strict`, zero `any`) e [`AppComponent`](../frontend/src/app/app.component.ts) com formulário acessível de texto e ditado por voz.
- **Evidências Coletadas (`Release` + Frontend + E2E):**
  - **Build `.NET Release`:** `0` avisos, `0` erros; **`110/110` testes aprovados** ([`BoneKinematicsCalculatorTests.cs`](../tests/SignBridge.Tests/Rigging3D/BoneKinematicsCalculatorTests.cs), [`AvatarAnimationBuilderTests.cs`](../tests/SignBridge.Tests/Rigging3D/AvatarAnimationBuilderTests.cs), [`TextToGlossServiceTests.cs`](../tests/SignBridge.Tests/Nlp/TextToGlossServiceTests.cs), [`Via2EndpointsIntegrationTests.cs`](../tests/SignBridge.Tests/Api/Via2EndpointsIntegrationTests.cs)).
  - **Auditoria Khronos `gltf-validator@2.0.0-dev.3.10`:** **`66/66` clipes aprovados** (`0` erros, `0` avisos, `15.780–37.224` bytes).
  - **Cobertura Coverlet (`Release`):** `SignBridge.Core` **`96,15%`** linhas (`1275/1326`) / **`85,71%`** branches; `SignBridge.Rigging3D` **`91,15%`** linhas (`680/746`) / **`80,93%`** branches; `SignBridge.Nlp` **`83,48%`** linhas (`465/557`) / **`58,60%`** branches; `SignBridge.Api` `8,88%` total (`71,88%` excl. migrations EF Core).
  - **Frontend Angular 19:** `eslint` (`0` erros), `prettier --check` OK, Jest **`7/7` suítes / `18/18` testes aprovados**, `ng build --configuration production` (`1,01 MB` initial / `229,17 kB` est.).
  - **Playwright E2E (`chromium` headless + `SignBridge.Api`):** **`3/3` aprovados em `20,5 s`**, `0` `pageErrors`: `"quero água"` (`4,3 s`, clipes `verb_want.glb` + `noun_water.glb` HTTP `200`), `"quero água Gabriel"` (`6,8 s`, `2` conceitos + `7` letras `g..l` HTTP `200`) e [`walking-skeleton.spec.ts`](../frontend/e2e/walking-skeleton.spec.ts) (`8,2 s`, `16` quadros, `Hub RTT p50 = 3,1 ms / p95 = 8,3 ms`, `Pipeline E2E p50 = 148 ms / p95 = 188 ms`, `avatarFps = 20,5` sob SwiftShader).

---

## Resumo da Etapa 4 (Pivô Semântico, Regionalismos e Datilologia) — `v0.5.0`

- **Domínio Puro & Tradução (`SignBridge.Core/Pivot/`):**
  - [`LinguisticValidationStatus.cs`](../src/SignBridge.Core/Pivot/LinguisticValidationStatus.cs), [`SignLocale.cs`](../src/SignBridge.Core/Pivot/SignLocale.cs) (`LIBRAS-BR`, `LIBRAS-BA`, `LIBRAS-SP`, `ASL-US`) e [`SemanticPivotModels.cs`](../src/SignBridge.Core/Pivot/SemanticPivotModels.cs).
  - [`MvpSemanticSeedCatalog.cs`](../src/SignBridge.Core/Pivot/MvpSemanticSeedCatalog.cs): **40 `ConceptNode`**, **86 `SignVariant`** (`40 LIBRAS-BR`, `40 ASL-US`, `3 LIBRAS-BA`, `3 LIBRAS-SP` nos candidatos do Spike D), **52 `FingerspellingMap`** (`A–Z` para `LIBRAS→ASL` e `ASL→LIBRAS`) e **`0` `FalseCognateEntry`** (nenhum falso cognato inventado de memória).
  - [`CachedSemanticPivotRepository.cs`](../src/SignBridge.Core/Pivot/CachedSemanticPivotRepository.cs): decorador de caminho quente usando `FrozenDictionary` com leitura O(1) e invalidação segura em escrita.
  - [`CrossSignTranslationService.cs`](../src/SignBridge.Core/Pivot/CrossSignTranslationService.cs): tradução bidirecional `LIBRAS ↔ ASL` por `ConceptId`, preservação exata de `DirectionalVector` e dos `52` coeficientes faciais `FaceBlendshapes`, fallback regional e datilologia automática para nomes próprios (ex.: `"João"` → `"JOAO"`) e termos OOV.
- **Persistência PostgreSQL + EF Core (`SignBridge.Api/Persistence/`):**
  - [`SignBridgeDbContext.cs`](../src/SignBridge.Api/Persistence/SignBridgeDbContext.cs), [`DesignTimeSignBridgeDbContextFactory.cs`](../src/SignBridge.Api/Persistence/DesignTimeSignBridgeDbContextFactory.cs), [`PostgresSemanticPivotRepository.cs`](../src/SignBridge.Api/Persistence/PostgresSemanticPivotRepository.cs) e migration inicial [`20261120012603_InitialSemanticPivot.cs`](../src/SignBridge.Api/Persistence/Migrations/20261120012603_InitialSemanticPivot.cs).
- **Auditoria Linguística (`PENDENTE_VALIDACAO`):** [`docs/PENDENTE_VALIDACAO.md`](PENDENTE_VALIDACAO.md) (`86/86` variantes e `52/52` letras aguardando citação SignBank UFSC e revisão por pessoa surda; `0` falsos cognatos não verificados).

---

## Resumo das Etapas Anteriores

- **Etapa 3 (`v0.4.0`):** Motor matemático espacial em TDD em `SignBridge.Core/Geometry/` (`65/65` testes com FsCheck e `98,68%` de linhas em `Core`).
- **Etapa 2 (`v0.3.0`):** Walking skeleton ponta a ponta (`HolisticEchoDto`, `SignHub` MessagePack, `vision.worker.ts`, `SignHubService`, `brunette-t.glb` e E2E Playwright com `Hub RTT p50 = 2,6 ms / p95 = 6,2 ms`, `Pipeline E2E p50 = 147,7 ms / p95 = 190,2 ms`).
- **Etapa 1 (`v0.2.0`):** Solution Clean Architecture, `TreatWarningsAsErrors`, Angular 19 strict, hooks e contratos MessagePack.
- **Etapa 0 (`v0.1.0`):** Spikes A, B, C, D e ADRs `0001`–`0005`.

### ADRs Registrados
- [`0001-runtime-and-library-versions.md`](adr/0001-runtime-and-library-versions.md)
- [`0002-coordinate-system-and-mirroring.md`](adr/0002-coordinate-system-and-mirroring.md)
- [`0003-database-and-semantic-pivot.md`](adr/0003-database-and-semantic-pivot.md)
- [`0004-avatar-selection-and-licensing.md`](adr/0004-avatar-selection-and-licensing.md)
- [`0005-privacy-lgpd-and-medical-triage-ethics.md`](adr/0005-privacy-lgpd-and-medical-triage-ethics.md)
- [`0006-messagepack-binary-wire-contracts.md`](adr/0006-messagepack-binary-wire-contracts.md)
- [`0007-signalr-messagepack-walking-skeleton.md`](adr/0007-signalr-messagepack-walking-skeleton.md)
- [`0008-semantic-pivot-schema-and-validation-policy.md`](adr/0008-semantic-pivot-schema-and-validation-policy.md)
- [`0009-rigging-glb-pipeline-and-nlp-fallback.md`](adr/0009-rigging-glb-pipeline-and-nlp-fallback.md)
- [`0010-ml-onnx-zero-alloc-and-via1-async-refinement.md`](adr/0010-ml-onnx-zero-alloc-and-via1-async-refinement.md)
- [`0011-training-studio-lgpd-and-biomechanical-tutor.md`](adr/0011-training-studio-lgpd-and-biomechanical-tutor.md)
- [`0012-bilingual-room-webrtc-pip-and-triage-assist.md`](adr/0012-bilingual-room-webrtc-pip-and-triage-assist.md)

---

## Decisões / Pendências Abertas
- Escopo integral confirmado pelo usuário (**sem cortes** — MVP + V1 + V2 completos).
- **Modelos ONNX iniciais (`libras.onnx`, `asl.onnx`):** treinados inicialmente sobre dados `bootstrap-synthetic` estruturados em espaço glTF para validar o pipeline completo end-to-end da Etapa 6; serão re-treinados na Etapa 7 (`/training`) e avaliados em vídeos reais (MINDS-Libras / ASL Citizen) na Etapa 9; ver [`docs/ML_REPORT.md`](ML_REPORT.md).
- **Clipes 3D iniciais (`66` `.glb`):** os movimentos gerados em `MvpClipLibraryGenerator` são procedurais autorais para validação técnica da Etapa 5; serão refinados/substituídos por capturas próprias gravadas no estúdio `/training` (Etapa 7) e auditados com pessoas surdas (Etapa 9). **Em 2026-12-22 os de Libras foram substituídos** por 4.355 sinais do dicionário do VLibras ([`docs/avatar-signs.md`](avatar-signs.md)); os de ASL continuam procedurais e a auditoria com pessoas surdas segue pendente.
- **Validação linguística humana:** `86` variantes lexicais, `52` mapeamentos de datilologia e `false_cognates` (vazia por rigor) dependem de citação no SignBank/Corpus Libras UFSC e sessão com revisor surdo (protocolos prontos em [`docs/validacao/PROTOCOLO_REVISOR_SURDO.md`](validacao/PROTOCOLO_REVISOR_SURDO.md) e [`ROTEIRO_USABILIDADE_SUS.md`](validacao/ROTEIRO_USABILIDADE_SUS.md)); ver [`docs/PENDENTE_VALIDACAO.md`](PENDENTE_VALIDACAO.md).
- **Desempenho e LLM em ambiente real:** Playwright headless sob SwiftShader operou a `20,2 FPS` (Desktop) / `26,1 FPS` (Mobile) na Etapa 9 (`e2eP95 = 149,4 / 247,1 ms`; meta `60 FPS` em GPU física a confirmar em hardware real) e `DeterministicTextToGlossService` operou via fallback por regras quando `SIGNBRIDGE_OLLAMA_URL` não está configurada.
- **Serviço PostgreSQL local:** serviço Postgres 18 local `down` nas Etapas 4–5; migration validada via `IDesignTimeModel` (`UseNpgsql`) e pronta para execução ao vivo quando subir banco/Supabase.
- **ARKit 52 & TURN em NAT real:** [`MedicalTriageService.cs`](../src/SignBridge.Api/Room/MedicalTriageService.cs) (Etapa 8) e [`KineticActionSpotter.cs`](../src/SignBridge.ML/KineticActionSpotter.cs) (Etapa 9) agora estão 100% alinhados aos índices base-0 de [`arkit-blendshapes.ts`](../frontend/src/app/contracts/arkit-blendshapes.ts); validação WebRTC sob TURN/coturn em NAT real segue para ambiente de implantação na Etapa 10.
