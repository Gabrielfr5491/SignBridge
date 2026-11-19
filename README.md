# SignBridge 3D

Plataforma web em tempo real de tradução entre LIBRAS, ASL, português (PT-BR) e inglês (EN-US) baseada em **Pivô Semântico** (`ConceptId` universal), visão computacional no navegador (MediaPipe Tasks Vision) e avatar 3D (Three.js + SharpGLTF).

> Estado atual: **Etapa 1 — Fundação, contratos e qualidade automática** (`feat/etapa-1-fundacao`). Consulte [`docs/PROGRESSO.md`](docs/PROGRESSO.md).

## Estrutura do Monorepo

- `src/SignBridge.Core`: contratos binários imutáveis (MessagePack) e matemática espacial pura (zero dependências pesadas).
- `src/SignBridge.ML`: classificação ONNX e fatiamento cinético.
- `src/SignBridge.Rigging3D`: cinemática e geração de clipes `.glb` (SharpGLTF).
- `src/SignBridge.Nlp`: tradução glosa ↔ frase (`Microsoft.Extensions.AI` + Ollama / fallback por regras).
- `src/SignBridge.Api`: ASP.NET Core Web API e hubs SignalR + MessagePack.
- `tests/SignBridge.Tests`: testes de arquitetura, contratos e domínio (xUnit + FluentAssertions).
- `frontend/`: aplicação Angular 19 standalone (`OnPush`, Signals, TypeScript `strict: true`, Jest, ESLint + Prettier).
- `docs/`: ADRs (`docs/adr/`), relatórios de spikes (`docs/spikes/`) e progresso (`docs/PROGRESSO.md`).

## Comandos Locais e Gates de Qualidade

```bash
# Ativar hooks locais
git config core.hooksPath .githooks

# Backend (.NET 10)
dotnet restore SignBridge.sln
dotnet build SignBridge.sln --no-restore
dotnet test SignBridge.sln --no-build

# Frontend (Angular 19)
npm --prefix frontend install
npm run lint
npm run format:check
npm run test:ci
npm run build
```
