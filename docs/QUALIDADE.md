# Relatório de Qualidade, Desempenho, Acessibilidade e Auditoria — SignBridge 3D

- **Data:** 2026-11-21
- **Branch:** `feat/etapa-9-qualidade`
- **Escopo avaliado:** Backend `.NET 10` (`SignBridge.Core`, `ML`, `Rigging3D`, `Nlp`, `Api`), Hub SignalR + MessagePack (`/hubs/sign` e `/hubs/room`), Frontend Angular 19 (`/`, `/training`, `/room`) e contratos LGPD/ARKit 52.

---

## 1. Resumo Executivo de Verificação Automatizada

| Camada / Gate | Ferramenta | Resultado Obtido | Observações |
|---|---|---|---|
| **Build `.NET Release`** | `dotnet build -c Release` | **`0` avisos, `0` erros** | `TreatWarningsAsErrors=true` ativo em toda a solution |
| **Testes `.NET` (`xUnit` + `FsCheck`)** | `dotnet test -c Release` | **`138/138` aprovados** | Inclui carga (`20` salas), auditoria LGPD e ARKit 52 |
| **Testes Python ML (Etapa 6)** | `pytest` ([`ML_REPORT.md`](ML_REPORT.md)) | `6/6` aprovados | Split por indivíduo; dados `bootstrap-synthetic` |
| **Qualidade Estática Angular** | `eslint .` & `prettier --check` | **`0` erros de lint / formatação OK** | TypeScript `strict: true`, zero `any` |
| **Testes Unitários Angular** | `jest --ci --coverage` | **`17/17` suítes · `35/35` aprovados** | Cobre `avatar`, `room`, `medical`, `training`, `translation` |
| **Build de Produção Angular** | `ng build --configuration production` | **Aprovado (`1,02 MB` initial / `236,28 kB` est.)** | Chunks *lazy* `bilingual-call-room` (`36,99 kB`) e `training-studio` (`27,27 kB`) |
| **Testes Ponta a Ponta (E2E)** | Playwright + Chromium | **`8/8` aprovados em `1,3 m` (`0` `pageErrors`)** | Fluxo completo `/`, Via 1, Via 2, `/training`, `/room`, a11y e 2 perfis |

---

## 2. Teste de Carga no Hub Bilíngue (`/hubs/room` + MessagePack)

Executado via [`BilingualRoomLoadTests.cs`](../tests/SignBridge.Tests/Api/BilingualRoomLoadTests.cs) em configuração `Release` sobre o pipeline completo `CrossSignTranslationService` (Zero-LLM):

- **Cenário:** `20` salas simultâneas (`40` clientes `HubConnection` com protocolo binário `MessagePack`), executando `5` ondas concorrentes de tradução `LIBRAS-BR → ASL-US` (`100` entregas totais) e `20` rajadas simultâneas de `52` blendshapes faciais.
- **Integridade:** **`100/100` comandos entregues**, **`20/20` relés de blendshapes entregues**, **`0` perdas** e **`0` vazamentos entre salas**.
- **Latências medidas (`BILINGUAL_ROOM_LOAD_METRICS`):**
  - **`p50` = `9,61 ms`**
  - **`p95` = `112,75 ms`** (meta do projeto: `<= 250 ms`)
  - **`p99` = `113,54 ms`**
  - **`max` = `152,00 ms`**

---

## 3. Perfil de Desempenho no Navegador (2 Perfis: Desktop e Mobile)

Executado em [`quality-perf-a11y.spec.ts`](../frontend/e2e/quality-perf-a11y.spec.ts) e [`walking-skeleton.spec.ts`](../frontend/e2e/walking-skeleton.spec.ts) contra `SignBridge.Api` (`Release`) e build de produção do Angular:

> [!NOTE]
> **Condição de hardware deste ambiente (honestidade experimental):** No ambiente automatizado *headless*, o Chromium executa renderização WebGL em software (**SwiftShader**) e o MediaPipe no Worker opera no delegate **`CPU`**. Nessa condição em software, o orçamento de **latência `< 250 ms`** é validado diretamente abaixo; já a meta nominal de **`60 FPS` no avatar e `30 FPS` de extração** requer execução em **GPU física** em dois dispositivos reais na etapa de validação de campo.

| Perfil / Teste | Quadros | Delegate Worker | `workerFps` | `avatarFps` | Hub RTT `p50 / p95` | Pipeline E2E `p50 / p95` | `pageErrors` |
|---|---:|---|---:|---:|---:|---:|---:|
| **Desktop (`1280×720`)** | `16` | `Pronto (CPU)` | `7,1 FPS` | `20,2 FPS` | `2,1 / 11,4 ms` | `125,9 / 149,4 ms` | `0` |
| **Mobile (`390×844`)** | `16` | `Pronto (CPU)` | `5,6 FPS` | `26,1 FPS` | `2,4 / 6,1 ms` | `163,4 / 247,1 ms` | `0` |
| **Walking Skeleton (`1280×720`)** | `16` | `Pronto (CPU)` | `5,9 FPS` | `18,8 FPS` | `2,5 / 5,8 ms` | `146,3 / 202,0 ms` | `0` |

Todos os perfis cumpriram `rttP95 < 250 ms` e `e2eP95 < 250 ms` com `0` erros de página.

---

## 4. Acurácia de ML e Otimização de Memória

Conforme registrado em [`docs/ML_REPORT.md`](ML_REPORT.md) (Etapa 6):
- **Acurácia / Macro-F1 (`onnxruntime`):** `1,0000` (`480/480` amostras em `2` sinalizantes não vistos para `LIBRAS` e `ASL`), discrepância máxima vs. PyTorch de `5,72 × 10⁻⁶` — obtida sobre o dataset inicial **`bootstrap-synthetic`**, mantendo validação em vídeos reais (MINDS-Libras / ASL Citizen / capturas reais em `/training`) pendente para ciclos com participantes humanos.
- **Inferência `.NET` zero-alocação (`BenchmarkDotNet v0.15.8`):** `21.288 B → 0 B` alocados por inferência e redução de `455,1 μs → 377,5 μs` na latência média em `Release`.

---

## 5. Cobertura de Testes (Coverlet `Release` + Jest)

### 5.1 Backend `.NET` (Coverlet XPlat — `138/138` testes)

| Assembly | Linhas Cobertas | % Linhas | % Branches | Observação |
|---|---:|---:|---:|---|
| **`SignBridge.Core`** | `1277 / 1326` | **`96,30%`** | **`85,96%`** | Meta `>= 90%` superada |
| **`SignBridge.Rigging3D`** | `680 / 746` | **`91,15%`** | **`80,93%`** | Cinemática inversa + validação Strict |
| **`SignBridge.Nlp`** | `781 / 897` | **`87,06%`** | **`60,77%`** | Regras determinísticas + LLM schema/fallback |
| **`SignBridge.ML`** | `330 / 394` | **`83,75%`** | **`70,77%`** | Spotter + inferência ONNX pinned |
| **`SignBridge.Api` (excl. migrations EF)** | `1592 / 1890` | **`84,23%`** | — | Total com migrations EF geradas: `24,75%` (`1592/6431`, `61,69%` branches) |

### 5.2 Frontend Angular 19 (`Jest` — `17/17` suítes / `35/35` testes)
- Global: **`53,27%`** statements / **`53,09%`** linhas / **`51,90%`** funções (diretórios auditados):
  - `app/contracts`: `100%` linhas
  - `app/telemetry`: `93,33%` linhas
  - `app/translation`: `88,88%` linhas
  - `app/medical`: `82,19%` linhas
  - `app/training`: `63,22%` linhas
  - `app/room`: `51,60%` linhas
  - `app/avatar`: `41,79%` linhas (`vision.worker.ts` exercitado via Chromium WebGL + Worker no Playwright E2E)

---

## 6. Auditoria de Acessibilidade (WCAG 2.2 AA) e Correções Aplicadas

Auditoria automatizada executada em [`quality-perf-a11y.spec.ts`](../frontend/e2e/quality-perf-a11y.spec.ts) nas rotas `/`, `/training` e `/room`:
- **Motor `axe-core` (`@axe-core/playwright`, tags `wcag2a`, `wcag2aa`, `wcag21aa`, `wcag22aa`):** **`0` violações** em todas as `3` rotas.
- **Semântica & Teclado:** `html[lang="pt-BR"]`, `<title>`, `<h1>` único, `<main id="main-content">` único, `.skip-link` funcional por `Tab` + `Enter`, `[aria-current="page"]` no botão de rota ativo, `0` IDs duplicados, `0` controles sem nome acessível e navegação por teclado entre rotas sem armadilhas de foco.
- **Contraste & Reflow (`390×844`):** `0` textos ativos abaixo de `4,5:1` (`3,0:1` para texto grande) e overflow horizontal `<= 1 px` em desktop e mobile.

### Defeitos identificados e corrigidos durante a Etapa 9
1. **`aria-prohibited-attr` (`wcag412`) revelado pelo `axe`:** `aria-label` estava aplicado diretamente sobre `<div>` sem papel semântico no host 3D e no quadro PiP → adicionado `role="img"` em [`avatar-viewer.component.ts`](../frontend/src/app/avatar/avatar-viewer.component.ts) e `role="region"` em [`bilingual-call-room.component.html`](../frontend/src/app/room/bilingual-call-room.component.html).
2. **Contraste WCAG 1.4.3 nos elementos em vermelho (`#ef4444` sobre `#1f2437`):** adicionado token textual acessível `--sb-tutor-error-text: #fca5a5` (mantendo `--sb-tutor-error: #ef4444` para bordas/canvas/indicadores) em [`_tokens.scss`](../frontend/src/styles/_tokens.scss), aplicado fundo escuro `--sb-bg-canvas` em `.sb-band-pill` em [`tutor-hand-overlay.component.scss`](../frontend/src/app/training/tutor-hand-overlay.component.scss) e atualizado `.sb-btn-danger` em [`training-studio.component.scss`](../frontend/src/app/training/training-studio.component.scss).
3. **Reflow mobile em `390 px` e `aria-current="page"`:** ajustados grids CSS para `minmax(min(340px|360px, 100%), 1fr)`, quebra responsiva no cabeçalho em [`app.component.scss`](../frontend/src/app/app.component.scss), empilhamento mobile do PiP abaixo de `720 px` em [`bilingual-call-room.component.scss`](../frontend/src/app/room/bilingual-call-room.component.scss) e adição de `[attr.aria-current]` em [`app.component.html`](../frontend/src/app/app.component.html).
4. **Alinhamento ARKit 52 base-0 na Via 1 (`KineticActionSpotter`):** corrigidos os índices base-0 em [`KineticActionSpotter.cs`](../src/SignBridge.ML/KineticActionSpotter.cs) (`10, 11, 23..26, 29, 30, 41..45`) em conformidade com [`arkit-blendshapes.ts`](../frontend/src/app/contracts/arkit-blendshapes.ts), coberto por novos testes em [`KineticActionSpotterTests.cs`](../tests/SignBridge.Tests/ML/KineticActionSpotterTests.cs).

---

## 7. Auditoria LGPD (Consentimento, Retenção Mínima e Exclusão)

Verificada de ponta a ponta em [`LgpdPrivacyAuditTests.cs`](../tests/SignBridge.Tests/Api/LgpdPrivacyAuditTests.cs):
1. **Consentimento explícito obrigatório:** `POST /api/training/samples` e `POST /api/triage/evaluate` bloqueiam com `400 BadRequest` (`LGPD`) quando `consentAccepted = false`.
2. **Bloqueio de mídia bruta:** ambos os endpoints rejeitam explicitamente campos `videoBase64`, `rawVideo`, `audioBase64`, `imageBase64` e `frameDataUrl` via `[JsonExtensionData]`.
3. **Retenção estritamente numérica/anatômica e direito à exclusão:** o JSON salvo no estúdio `/training` contém apenas coordenadas 3D e metadados; `DELETE /api/training/participants/{participantId}` apaga o dataset JSON e remove o `.glb` do servidor (`GET /api/training/clips/{id}` retorna `404 NotFound`).
4. **Ética clínica (ADR 0005):** `/api/triage/evaluate` retorna sempre `requiresHumanConfirmation = true` e o aviso permanente de não-diagnóstico, mesmo em estados neutros sem alerta.

---

## 8. Validação Humana (Revisor Surdo e Usabilidade) — Pendência Honesta

Foram estruturados os instrumentos de campo prontos para aplicação na banca/validação presencial:
- **Revisão Linguística por Pessoa Surda (`86` variantes e `52` mapeamentos de datilologia `PENDENTE_VALIDACAO`):** [`docs/validacao/PROTOCOLO_REVISOR_SURDO.md`](validacao/PROTOCOLO_REVISOR_SURDO.md)
- **Roteiro de Usabilidade (5 tarefas + SUS) e TCLE LGPD para 3–5 participantes:** [`docs/validacao/ROTEIRO_USABILIDADE_SUS.md`](validacao/ROTEIRO_USABILIDADE_SUS.md)

> [!IMPORTANT]
> **Transparência sobre dados humanos:** Nenhuma sessão real com revisores surdos ou participantes de teste SUS foi realizada dentro deste ambiente automatizado. Conforme o princípio de honestidade científica do projeto, nenhuma resposta, nota SUS ou validação linguística foi simulada; todos os itens lexicais permanecem como `PENDENTE_VALIDACAO` até a execução das sessões presenciais registradas nos roteiros acima.
