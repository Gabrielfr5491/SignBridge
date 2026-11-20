# Progresso do Projeto — SignBridge 3D

Última atualização: **2026-11-19** · Branch atual: **`feat/etapa-4-pivo`**

## Quadro Geral das Etapas

| Etapa | Branch | Camada | Status | Evidência / Commit |
|---|---|---|---|---|
| **0. Descoberta e Spikes de Risco** | `chore/etapa-0-spikes` → `main` (`v0.1.0`) | MVP | **Concluída** | [`docs/spikes/`](spikes/) · [`docs/adr/`](adr/) · tag `v0.1.0` |
| **1. Fundação, contratos e qualidade automática** | `feat/etapa-1-fundacao` → `main` (`v0.2.0`) | MVP | **Concluída** | `SignBridge.sln`, `frontend/`, `.githooks/`, CI e contratos MessagePack · tag `v0.2.0` |
| **2. Walking skeleton ponta a ponta** | `feat/etapa-2-esqueleto` → `main` (`v0.3.0`) | MVP | **Concluída** | Webcam → Worker MediaPipe → SignalR MessagePack (`SignHub`) → Avatar 3D (`brunette-t.glb`) + E2E Playwright · tag `v0.3.0` |
| **3. Motor matemático espacial em TDD** | `feat/etapa-3-matematica` → `main` (`v0.4.0`) | MVP | **Concluída** | 5 módulos em [`SignBridge.Core/Geometry/`](../src/SignBridge.Core/Geometry/), `65/65` testes (incl. FsCheck) e `98,68%` linhas em `Core` · tag `v0.4.0` |
| **4. Pivô Semântico, regionalismos e datilologia** | `feat/etapa-4-pivo` | MVP/V1 | **Concluída** (aguardando confirmação do usuário) | PostgreSQL/EF Core + migration `InitialSemanticPivot`, cache `FrozenDictionary`, `CrossSignTranslationService`, `89/89` testes (40/40 ida e volta) e **96,15%** em `Core` |
| 5. Avatar 3D, rigging e Via 2 | `feat/etapa-5-avatar` | MVP | Pendente | — |
| 6. IA e Via 1 (sinal → voz e texto) | `feat/etapa-6-ia` | MVP/V1 | Pendente | — |
| 7. Estúdio `/training` e tutor biomecânico | `feat/etapa-7-estudio` | V1 | Pendente | — |
| 8. Via 3, sala WebRTC e triagem médica | `feat/etapa-8-sala` | V1/V2 | Pendente | — |
| 9. Qualidade, desempenho, acessibilidade e validação | `feat/etapa-9-qualidade` | Todas | Pendente | — |
| 10. Deploy, documentação e material da banca | `feat/etapa-10-entrega` | Todas | Pendente | — |

---

## Resumo da Etapa 4 (Pivô Semântico, Regionalismos e Datilologia)

- **Domínio Puro & Tradução (`SignBridge.Core/Pivot/`):**
  - [`LinguisticValidationStatus.cs`](../src/SignBridge.Core/Pivot/LinguisticValidationStatus.cs), [`SignLocale.cs`](../src/SignBridge.Core/Pivot/SignLocale.cs) (`LIBRAS-BR`, `LIBRAS-BA`, `LIBRAS-SP`, `ASL-US`) e [`SemanticPivotModels.cs`](../src/SignBridge.Core/Pivot/SemanticPivotModels.cs).
  - [`MvpSemanticSeedCatalog.cs`](../src/SignBridge.Core/Pivot/MvpSemanticSeedCatalog.cs): **40 `ConceptNode`**, **86 `SignVariant`** (`40 LIBRAS-BR`, `40 ASL-US`, `3 LIBRAS-BA`, `3 LIBRAS-SP` nos candidatos do Spike D), **52 `FingerspellingMap`** (`A–Z` para `LIBRAS→ASL` e `ASL→LIBRAS`) e **`0` `FalseCognateEntry`** (nenhum falso cognato inventado de memória).
  - [`CachedSemanticPivotRepository.cs`](../src/SignBridge.Core/Pivot/CachedSemanticPivotRepository.cs): decorador de caminho quente usando `FrozenDictionary` com leitura O(1) e invalidação segura em escrita.
  - [`CrossSignTranslationService.cs`](../src/SignBridge.Core/Pivot/CrossSignTranslationService.cs): tradução bidirecional `LIBRAS ↔ ASL` por `ConceptId`, preservação exata de `DirectionalVector` e dos `52` coeficientes faciais `FaceBlendshapes`, fallback regional e datilologia automática para nomes próprios (ex.: `"João"` → `"JOAO"`) e termos OOV.
- **Persistência PostgreSQL + EF Core (`SignBridge.Api/Persistence/`):**
  - [`SignBridgeDbContext.cs`](../src/SignBridge.Api/Persistence/SignBridgeDbContext.cs), [`DesignTimeSignBridgeDbContextFactory.cs`](../src/SignBridge.Api/Persistence/DesignTimeSignBridgeDbContextFactory.cs), [`PostgresSemanticPivotRepository.cs`](../src/SignBridge.Api/Persistence/PostgresSemanticPivotRepository.cs) e migration inicial [`20261120012603_InitialSemanticPivot.cs`](../src/SignBridge.Api/Persistence/Migrations/20261120012603_InitialSemanticPivot.cs).
- **Auditoria Linguística (`PENDENTE_VALIDACAO`):**
  - Relatório completo gerado em [`docs/PENDENTE_VALIDACAO.md`](PENDENTE_VALIDACAO.md) (`86/86` variantes e `52/52` letras aguardando citação SignBank UFSC e revisão por pessoa surda; `0` falsos cognatos não verificados).
- **Evidência de Testes e Cobertura (`Release`, Coverlet XPlat):**
  - **Build (`SignBridge.sln`, `Release`):** `0` avisos, `0` erros.
  - **Testes .NET (`SignBridge.Tests`):** **`89/89` aprovados** (inclui ida e volta para **todos os `40/40` conceitos**, validação do `IModel` Postgres/EF Core e `CleanArchitectureTests`).
  - **Cobertura `SignBridge.Core`:** **`96,15%` de linhas (`1275/1326`)** e **`85,71%` de branches** (meta ≥ 90%).

---

## Resumo das Etapas Anteriores

- **Etapa 3 (`v0.4.0`):** Motor matemático espacial em TDD em `SignBridge.Core/Geometry/` (`AnatomicalNormalizer`, `CoordinateAxisConverter`, `OneEuroFilter3D`/`OneEuroQuaternionFilter`, `DirectionalVerbAnalyzer`, `AnatomicalCollisionDetector`, `BiomechanicalTutorEvaluator`, `65/65` testes com FsCheck e `98,68%` de linhas em `Core`).
- **Etapa 2 (`v0.3.0`):** Walking skeleton ponta a ponta (`HolisticEchoDto`, `SignHub` MessagePack, `vision.worker.ts`, `SignHubService`, `AvatarStageComponent` com `brunette-t.glb` e Playwright E2E com `Hub RTT p50 = 2,6 ms / p95 = 6,2 ms`, `Pipeline E2E p50 = 147,7 ms / p95 = 190,2 ms`).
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

---

## Decisões / Pendências Abertas
- Escopo integral confirmado pelo usuário (**sem cortes** — MVP + V1 + V2 completos).
- **Validação linguística humana:** `86` variantes lexicais, `52` mapeamentos de datilologia e a tabela `false_cognates` (vazia por rigor) dependem de citação no SignBank/Corpus Libras UFSC e sessão com revisor surdo (Etapa 9) antes da banca; ver [`docs/PENDENTE_VALIDACAO.md`](PENDENTE_VALIDACAO.md).
- **Serviço PostgreSQL local:** o serviço Postgres 18 local encontrava-se `down` durante a Etapa 4; a migration `InitialSemanticPivot` e o `PostgresSemanticPivotRepository` foram validados pelo modelo `IDesignTimeModel` (`UseNpgsql`) e serão executados contra banco vivo na Etapa 7/8/10 ou ao subir `postgresql`/container.
