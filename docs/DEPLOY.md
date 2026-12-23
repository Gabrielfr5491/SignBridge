# Guia de Implantação e Execução — SignBridge 3D

Este documento detalha como executar a plataforma completa em **um comando local** (`Docker Compose`), em **desenvolvimento nativo** ou em **produção distribuída** (Frontend no Vercel, API `.NET` no Render e PostgreSQL gerenciado no Supabase).

---

## 1. Execução em Um Comando (`Docker Compose`)

Pré-requisitos: Docker Engine + plugin `docker compose`. Em um repositório recém-clonado, o `Dockerfile.frontend` executa automaticamente [`scripts/download-assets.sh`](../scripts/download-assets.sh) caso `brunette-t.glb` e `holistic_landmarker.task` ainda não estejam presentes.

```bash
docker compose up --build
```

Serviços iniciados pelo [`docker-compose.yml`](../docker-compose.yml):
- **`frontend` (`http://localhost:4200`):** SPA Angular 19 servido via Nginx com proxy reverso mesmo-domínio para `/api/` e WebSockets (`/hubs/`), eliminando bloqueios CORS locais e injetando `/config.js` em tempo de inicialização ([`docker/frontend-entrypoint.sh`](../docker/frontend-entrypoint.sh)).
- **`api` (`http://localhost:5050`):** Backend `.NET 10` (`SignBridge.Api`) com endpoint de saúde `/health`, aplicação opcional de migrations (`SIGNBRIDGE_AUTO_MIGRATE=true`), volume persistente para `/app/training-data` e montagem somente leitura de `./models` (usa fallback se arquivos `.onnx` não estiverem presentes).
- **`postgres` (`postgres:16-alpine`):** PostgreSQL 16 pré-populado automaticamente pela migration `InitialSemanticPivot` (`40` conceitos, `86` variantes lexicais e `52` mapeamentos de datilologia).

### Modo Demonstração Local com Ollama (LLM Ativo)

```bash
# Sobe a stack incluindo o serviço Ollama opcional
SIGNBRIDGE_OLLAMA_URL=http://ollama:11434 docker compose --profile ollama up --build -d

# Em outro terminal, baixar o modelo configurado em .env.example
docker compose exec ollama ollama pull qwen2.5:7b-instruct
```

> [!NOTE]
> **Reserva determinística automática:** Quando `SIGNBRIDGE_OLLAMA_URL` não está definida ou o Ollama sofre timeout, `DeterministicTextToGlossService` e `DeterministicGlossToSentenceService` comutam transparentemente para os sintetizadores determinísticos por regras (`RuleBasedTextToGlossSynthesizer` e `RuleBasedGlossToSentenceSynthesizer`), mantendo Via 1 e Via 2 100% funcionais.

---

## 2. Desenvolvimento Nativo (Sem Docker)

```bash
# 1. Baixar avatar glTF e modelo MediaPipe (uma vez)
./scripts/download-assets.sh

# 2. Subir API .NET 10 (usa cache em memória se SIGNBRIDGE_DB_CONNECTION não estiver definida)
dotnet restore SignBridge.sln
dotnet build SignBridge.sln -c Release --no-restore
dotnet run --project src/SignBridge.Api -c Release --urls http://127.0.0.1:5050

# 3. Em outro terminal, subir Angular 19
npm --prefix frontend install
npm --prefix frontend start
```

Para treinar/re-exportar os modelos ONNX locais (`models/libras.onnx` e `models/asl.onnx`), consulte [`tools/`](../tools/) e [`docs/ML_REPORT.md`](ML_REPORT.md).

---

## 3. Implantação em Nuvem (Vercel + Render + Supabase)

| Camada | Provedor | Manifesto / Configuração | Variáveis Críticas |
|---|---|---|---|
| **Frontend SPA + Worker** | Vercel | [`frontend/vercel.json`](../frontend/vercel.json) | Root Directory `frontend`; atualizar [`frontend/public/config.js`](../frontend/public/config.js) com a URL HTTPS do Render (`apiBaseUrl`) |
| **API `.NET 10` + SignalR** | Render | [`render.yaml`](../render.yaml) + [`Dockerfile.api`](../Dockerfile.api) | `SIGNBRIDGE_DB_CONNECTION`, `SIGNBRIDGE_AUTO_MIGRATE=true`, `SIGNBRIDGE_ALLOWED_ORIGINS`, `SIGNBRIDGE_TURN_*` |
| **PostgreSQL + Schema Pivô** | Supabase | Migration [`InitialSemanticPivot`](../src/SignBridge.Api/Persistence/Migrations/20261120012603_InitialSemanticPivot.cs) | Connection string PostgreSQL em `SIGNBRIDGE_DB_CONNECTION` (modo Session/Pooler compatível com `Npgsql`) |
| **NAT Traversal WebRTC (Opcional)** | `coturn` / TURN | [`IceServerConfigurationProvider.cs`](../src/SignBridge.Api/Room/IceServerConfigurationProvider.cs) | `SIGNBRIDGE_TURN_URL`, `SIGNBRIDGE_TURN_USERNAME`, `SIGNBRIDGE_TURN_CREDENTIAL` |

Consulte todas as chaves comentadas em [`.env.example`](../.env.example). Caso o servidor TURN esteja ausente ou bloqueado na rede da banca, o cliente em `/room` alterna automaticamente para `degraded-subtitles-only`, mantendo legendas em tempo real e o avatar 3D PiP ativos via SignalR + MessagePack.

---

## 4. Checklist de Preparação do Vídeo de Reserva (Pré-Banca)

Antes da apresentação oficial da banca (conforme Seção 8 do plano), grave localmente um vídeo contínuo (`8–10 min`, resolução `1080p`) cobrindo exatamente a sequência de [`ROTEIRO_APRESENTACAO.md`](banca/ROTEIRO_APRESENTACAO.md):
1. Terminal exibindo `docker compose up` (ou API + Angular locais + Ollama ativo em `/health` / logs).
2. Via 2 em `/` com `"quero água Gabriel"` (mostrando glosa → datilologia `G-A-B-R-I-E-L`).
3. Via 1 em `/` (`AJUDAR` em `1S_TO_2S` e `2S_TO_1S` gerando `"Eu te ajudo."` e `"Você me ajuda."`).
4. Via 3 em `/room` com duas abas (`LIBRAS-BR` e `ASL-US`), avatar PiP, expressão facial ao vivo, simulação de falha TURN e alerta não-diagnóstico de triagem torácica.
5. `/gravar` com autorização, uma gravação e exclusão imediata; `/training` com tutor biomecânico (Vermelho `> 25°` → Verde `< 15°`).

