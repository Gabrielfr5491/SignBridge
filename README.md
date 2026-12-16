# SignBridge 3D (`v1.0.0`)

Plataforma web em tempo real de tradução bidirecional entre **LIBRAS (`LIBRAS-BR`, `LIBRAS-BA`, `LIBRAS-SP`), ASL (`ASL-US`), Português (`PT-BR`) e Inglês (`EN-US`)**, construída em **Clean Architecture** (`.NET 10` + `Angular 19`), **Pivô Semântico** (`ConceptId` universal), visão computacional no navegador (`MediaPipe Tasks Vision`), avatar 3D (`Three.js` + `SharpGLTF`) e conformidade biométrica **LGPD**.

> **Atendimento para empresas** · A página inicial leva à simulação em texto em `/demonstracao`. Escolha, revise e confirme uma pergunta fictícia para ver a resposta no próprio navegador, sem chave e sem abrir uma sessão. O piloto em duas telas, com QR Code, câmera opcional simulada e gestão de unidades, vem desativado. Consulte o [guia de configuração e teste](docs/ATENDIMENTO.md).

> **Tradutor e Tutor** · Em `/translator`, o resultado aparece na área visível ao sinalizar uma frase. Use **Ajustar** para enquadrar o avatar e **Tela cheia** em navegadores compatíveis. Em `/training`, use as miniaturas ou abra **Buscar sinais e ajustar preferências**. As etapas levam à escolha do sinal, à demonstração, à prática de postura e à revisão. Os materiais do piloto ainda precisam de validação linguística.

> **Acessibilidade** · Abra o botão com o símbolo de uma pessoa no cabeçalho de qualquer tela. Escolha o tema do sistema, claro ou escuro, ative o alto contraste e ajuste o tamanho das letras entre 100% e 200%. Há opções de espaçamento, fonte Arial, links sublinhados e redução de animações da interface. As mudanças são imediatas e ficam salvas no navegador. Em aparelhos compartilhados, use **Restaurar padrão** para voltar à configuração inicial. A tecla Esc fecha o painel.

> Consulte o histórico completo das etapas em [`docs/PROGRESSO.md`](docs/PROGRESSO.md), as evidências medidas em [`docs/QUALIDADE.md`](docs/QUALIDADE.md), o texto acadêmico em [`docs/TCC.md`](docs/TCC.md) e o material de defesa em [`docs/banca/slides.html`](docs/banca/slides.html).

---

## Visão Geral da Arquitetura (Três Vias)

```mermaid
flowchart LR
  Cam["Webcam + Worker MediaPipe<br/>(Pose, Mãos, 52 Blendshapes)"] -->|MessagePack binário| Hub["SignBridge.Api<br/>(/hubs/sign e /hubs/room)"]
  Text["Texto / Voz<br/>(PT-BR / EN-US)"] -->|POST /api/translate/text-to-sign| Api["Via 2 + NLP<br/>(Ollama + Fallback Regras)"]
  Hub -->|Via 1 Zero-Alloc ONNX| Pivot["Pivô Semântico<br/>(PostgreSQL + FrozenDictionary)"]
  Api --> Pivot
  Hub -->|Via 3 Zero-LLM LIBRAS ↔ ASL| Pivot
  Pivot --> Glb["Biblioteca glTF 2.0<br/>(66 .glb validados)"]
  Glb --> Avatar["Avatar 3D Three.js<br/>(Principal e PiP WebRTC)"]
```

- **Via 1 (`/translator` — Sinal → Voz e Texto):** segmentação cinética (`KineticActionSpotter`), classificador ONNX zero-alocação (`OnnxSignClassifier`), glosa provisória em `<= 250 ms` e refinamento assíncrono em frase com leitura por voz (TTS).
- **Via 2 (`/translator` — Texto / Voz → Avatar 3D):** síntese determinística (`Temperature = 0.1`, `Seed = 42` no Ollama ou fallback imediato por regras), `66` clipes glTF 2.0 autorais validados (`40` conceitos MVP + alfabeto `A–Z` para termos fora do vocabulário).
- **Via 3 (`/room` — Sala Bilíngue `LIBRAS ↔ ASL` WebRTC + Triagem Clínica):** chamada P2P (STUN/TURN com degradação graciosa para `degraded-subtitles-only`), avatar 3D em Picture-in-Picture, relé numérico de `52` expressões faciais ARKit e apoio não-diagnóstico à triagem médica com consentimento LGPD e confirmação humana obrigatória.
- **Estúdio & Tutor (`/training`):** captura dupla em 3 s (dataset JSON landmarks-only + `.glb` validado), exclusão física LGPD (`DELETE /api/training/participants/{id}`) e tutor biomecânico em `15` articulações da mão com modo canhoto espelhado.

---

## Execução em Um Comando (`Docker Compose`)

```bash
docker compose up --build
```

- **Frontend Angular 19 (Nginx + Proxy WebSocket):** [http://localhost:4200](http://localhost:4200)
- **API `.NET 10` (`/health`, `/api/*`, `/hubs/*`):** [http://localhost:5050/health](http://localhost:5050/health)
- **PostgreSQL 16 (`InitialSemanticPivot` auto-aplicada):** serviço interno `postgres:5432`
- **Demonstração local com Ollama ativo (opcional):**
  ```bash
  SIGNBRIDGE_OLLAMA_URL=http://ollama:11434 docker compose --profile ollama up --build
  ```

Mais detalhes de execução nativa e implantação em nuvem (**Vercel + Render + Supabase**) em [`docs/DEPLOY.md`](docs/DEPLOY.md).

---

## Qualidade, Privacidade e Limitações Honestas

| Indicador Auditado | Resultado Verificado | Fonte |
|---|---|---|
| Build e testes `.NET Release` | **`0` avisos · `138/138` aprovados** | [`docs/QUALIDADE.md`](docs/QUALIDADE.md) |
| Cobertura núcleo (`SignBridge.Core`) | **`96,30%` linhas / `85,96%` branches** | [`docs/QUALIDADE.md`](docs/QUALIDADE.md) |
| Clipes glTF 2.0 (`gltf-validator`) | **`66/66` aprovados (`0` erros)** | [`docs/PROGRESSO.md`](docs/PROGRESSO.md) |
| Inferência ONNX (`BenchmarkDotNet`) | **`21.288 B → 0 B` alocados/op (`377,5 μs`)** | [`docs/ML_REPORT.md`](docs/ML_REPORT.md) |
| Carga no `/hubs/room` (`20` salas / `40` clientes) | **`p50 = 9,61 ms` · `p95 = 112,75 ms`** | [`BilingualRoomLoadTests.cs`](tests/SignBridge.Tests/Api/BilingualRoomLoadTests.cs) |
| Testes Angular Jest & Playwright E2E | **`35/35` Jest · `8/8` Playwright (`0` `pageErrors`)** | [`docs/QUALIDADE.md`](docs/QUALIDADE.md) |
| Acessibilidade WCAG 2.2 AA (`axe-core`) | **`0` violações** em `/`, `/training` e `/room` | [`quality-perf-a11y.spec.ts`](frontend/e2e/quality-perf-a11y.spec.ts) |

> [!IMPORTANT]
> **Transparência sobre privacidade e estado de validação:**
> 1. **LGPD e Ética Clínica:** nenhum vídeo facial bruto é enviado ou salvo pelo backend (`400 BadRequest` em payloads com mídia bruta). O apoio à triagem médica exibe aviso permanente de **não-diagnóstico** e requer confirmação humana.
> 2. **Dados iniciais e validação humana (`PENDENTE_VALIDACAO`):** os pesos ONNX iniciais (`libras.onnx`/`asl.onnx`) vêm de geração sintética estruturada (`bootstrap-synthetic`), os `66` `.glb` iniciais são procedurais validados e as `86` variantes / `52` mapeamentos de datilologia aguardam sessão presencial com revisores surdos e teste SUS (protocolos prontos em [`docs/validacao/`](docs/validacao/)). Nenhum resultado humano foi simulado.

---

## Documentação Principal

- [`docs/TCC.md`](docs/TCC.md) — Manuscrito completo do TCC (problema, revisão de literatura, método, resultados e limitações).
- [`docs/DEPLOY.md`](docs/DEPLOY.md) — Guia Docker Compose, Vercel, Render, Supabase e vídeo de reserva.
- [`docs/QUALIDADE.md`](docs/QUALIDADE.md) — Relatório consolidado de carga, FPS, cobertura, WCAG 2.2 AA e LGPD.
- [`docs/ML_REPORT.md`](docs/ML_REPORT.md) — Pipeline Python ONNX, split por sinalizante e `BenchmarkDotNet`.
- [`docs/PENDENTE_VALIDACAO.md`](docs/PENDENTE_VALIDACAO.md) — Inventário de variantes lexicais aguardando validação surda.
- [`docs/validacao/PROTOCOLO_REVISOR_SURDO.md`](docs/validacao/PROTOCOLO_REVISOR_SURDO.md) e [`docs/validacao/ROTEIRO_USABILIDADE_SUS.md`](docs/validacao/ROTEIRO_USABILIDADE_SUS.md) — Protocolos para sessões presenciais com usuários.
- [`docs/banca/slides.html`](docs/banca/slides.html) e [`docs/banca/ROTEIRO_APRESENTACAO.md`](docs/banca/ROTEIRO_APRESENTACAO.md) — Slides HTML offline e roteiro cronometrado (8–10 min).
- [`docs/adr/`](docs/adr/) — Architecture Decision Records (`0001`–`0012`).
