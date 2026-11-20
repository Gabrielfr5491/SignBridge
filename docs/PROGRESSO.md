# Progresso do Projeto — SignBridge 3D

Última atualização: **2026-11-20** · Branch atual: **`feat/etapa-5-avatar`**

## Quadro Geral das Etapas

| Etapa | Branch | Camada | Status | Evidência / Commit |
|---|---|---|---|---|
| **0. Descoberta e Spikes de Risco** | `chore/etapa-0-spikes` → `main` (`v0.1.0`) | MVP | **Concluída** | [`docs/spikes/`](spikes/) · [`docs/adr/`](adr/) · tag `v0.1.0` |
| **1. Fundação, contratos e qualidade automática** | `feat/etapa-1-fundacao` → `main` (`v0.2.0`) | MVP | **Concluída** | `SignBridge.sln`, `frontend/`, `.githooks/`, CI e contratos MessagePack · tag `v0.2.0` |
| **2. Walking skeleton ponta a ponta** | `feat/etapa-2-esqueleto` → `main` (`v0.3.0`) | MVP | **Concluída** | Webcam → Worker MediaPipe → SignalR MessagePack (`SignHub`) → Avatar 3D (`brunette-t.glb`) + E2E Playwright · tag `v0.3.0` |
| **3. Motor matemático espacial em TDD** | `feat/etapa-3-matematica` → `main` (`v0.4.0`) | MVP | **Concluída** | 5 módulos em [`SignBridge.Core/Geometry/`](../src/SignBridge.Core/Geometry/), `65/65` testes (incl. FsCheck) e `98,68%` linhas em `Core` · tag `v0.4.0` |
| **4. Pivô Semântico, regionalismos e datilologia** | `feat/etapa-4-pivo` → `main` (`v0.5.0`) | MVP/V1 | **Concluída** | PostgreSQL/EF Core + migration `InitialSemanticPivot`, cache `FrozenDictionary`, `CrossSignTranslationService`, `89/89` testes e `96,15%` linhas em `Core` · tag `v0.5.0` |
| **5. Avatar 3D, rigging e Via 2** | `feat/etapa-5-avatar` | MVP | **Concluída** (aguardando confirmação do usuário) | `BoneKinematicsCalculator`, `AvatarAnimationBuilder` (`66/66` clipes no `gltf-validator` com `0` erros), `SignBridge.Nlp`, `AvatarViewerComponent` (`crossFadeTo(0.22)`), `110/110` .NET, `18/18` Jest, `3/3` Playwright E2E e `96,15%` em `Core` |
| 6. IA e Via 1 (sinal → voz e texto) | `feat/etapa-6-ia` | MVP/V1 | Pendente | — |
| 7. Estúdio `/training` e tutor biomecânico | `feat/etapa-7-estudio` | V1 | Pendente | — |
| 8. Via 3, sala WebRTC e triagem médica | `feat/etapa-8-sala` | V1/V2 | Pendente | — |
| 9. Qualidade, desempenho, acessibilidade e validação | `feat/etapa-9-qualidade` | Todas | Pendente | — |
| 10. Deploy, documentação e material da banca | `feat/etapa-10-entrega` | Todas | Pendente | — |

---

## Resumo da Etapa 5 (Avatar 3D, Rigging e Via 2)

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

---

## Decisões / Pendências Abertas
- Escopo integral confirmado pelo usuário (**sem cortes** — MVP + V1 + V2 completos).
- **Clipes 3D iniciais (`66` `.glb`):** os movimentos gerados em `MvpClipLibraryGenerator` são procedurais autorais para validação técnica da Etapa 5; serão refinados/substituídos por capturas próprias gravadas no estúdio `/training` (Etapa 7) e auditados com pessoas surdas (Etapa 9).
- **Validação linguística humana:** `86` variantes lexicais, `52` mapeamentos de datilologia e `false_cognates` (vazia por rigor) dependem de citação no SignBank/Corpus Libras UFSC e sessão com revisor surdo (Etapa 9); ver [`docs/PENDENTE_VALIDACAO.md`](PENDENTE_VALIDACAO.md).
- **Desempenho e LLM em ambiente real:** Playwright headless sob SwiftShader operou a `20,5 FPS` (meta `60 FPS` em GPU física a confirmar na Etapa 9) e `DeterministicTextToGlossService` operou via fallback por regras quando `SIGNBRIDGE_OLLAMA_URL` não está configurada.
- **Serviço PostgreSQL local:** serviço Postgres 18 local `down` nas Etapas 4–5; migration validada via `IDesignTimeModel` (`UseNpgsql`) e pronta para execução ao vivo quando subir banco/Supabase.
