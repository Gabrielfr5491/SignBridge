# Roteiro de Apresentação da Banca (8 a 10 Minutos) — SignBridge 3D

Este roteiro cronometrado corresponde exatamente à sequência da **Seção 8** da especificação oficial, acompanhado dos slides em [`slides.html`](slides.html) e do plano de contingência.

---

## Pré-Checklist (5 Minutos Antes da Banca)

1. Subir a aplicação local (`docker compose up` ou `.NET Api Release` em `http://127.0.0.1:5050` + Angular em `http://127.0.0.1:4200`), preferencialmente com Ollama local ativo (`qwen2.5:7b-instruct`).
2. Abrir duas abas/janelas prontas:
   - Aba 1: `/` (`Tradutor`, Via 1 + Via 2 + telemetria FPS/RTT).
   - Aba 2: `/training` (`Tutor`) e, em outra aba, `/gravar` (`Gravar sinais`).
   - Aba 3 e Aba 4 (para Via 3 `/room`): `?room=banca-01&locale=LIBRAS-BR&name=SinalizanteBR` e `?room=banca-01&locale=ASL-US&name=InterlocutorUS`.
3. Deixar o **vídeo gravado de reserva** aberto e pausado em segundo plano caso haja falha de rede ou webcam.

---

## Sequência Cronometrada (Total: 10 Minutos)

### 1. Problema e Proposta Arquitetural (`0:00 – 1:00`, **1 min** · Slides 1–3)
- Explicar a dupla barreira: **surdos ↔ ouvintes** (saúde/triagem) e **LIBRAS ↔ ASL** (não existe língua de sinais universal).
- Destacar o diferencial do **Pivô Semântico** (`ConceptId` universal) e da **privacidade por design** (apenas coordenadas 3D normalizadas e `52` números ARKit trafegam; nenhum vídeo facial bruto é enviado ao servidor).

### 2. Via 2 — Texto / Voz para Avatar 3D (`1:00 – 3:00`, **2 min** · Slide 4)
- Na Aba 1 (`/`), digitar **`"quero água Gabriel"`** e clicar em **Sinalizar no Avatar**.
- Mostrar a lista ordenada de glosas (`QUERER`, `AGUA` e `GABRIEL` marcado como **`DATILOLOGIA`**).
- Apontar no avatar `brunette-t.glb` o crossfade contínuo entre os clipes `.glb` validados (`verb_want.glb`, `noun_water.glb` e soletração `G-A-B-R-I-E-L`).
- Mencionar que o NLP usa Ollama local determinístico (`Temperature = 0.1`, `Seed = 42`) com fallback instantâneo baseado em regras.

### 3. Via 1 — Sinal para Voz e Texto (`3:00 – 5:00`, **2 min** · Slide 5)
- Demonstrar o streaming contínuo câmera → MediaPipe Web Worker → SignalR MessagePack → `SignHub.StreamHolisticFrame`.
- Destacar na tela os dois estágios:
  1. **Glosa provisória imediata (`<= 250 ms`)**;
  2. **Frase refinada final** pronunciada via Web Speech TTS e exibida em `aria-live="polite"`.

### 4. Verbos Direcionais em Espaço 3D glTF (`5:00 – 6:00`, **1 min** · Slide 6)
- Executar os botões/sinais de demonstração direcional **`AJUDAR` (`1S_TO_2S`)** e **`AJUDAR` (`2S_TO_1S`)**.
- Mostrar que ambos passam pelo mesmo `ConceptId = VERB_HELP`, porém a inversão do vetor no eixo `+Z/-Z` glTF gera **"Eu te ajudo."** vs. **"Você me ajuda."**.

### 5. Via 3 — Sala WebRTC Bilíngue `LIBRAS ↔ ASL` e Triagem Clínica (`6:00 – 8:00`, **2 min** · Slide 7)
- Alternar para as Abas 3 e 4 (`/room`): selecionar `LIBRAS-BR` de um lado e `ASL-US` do outro.
- Enviar `VERB_HELP` com expressão facial de pergunta (`browInnerUp = 0.85`): mostrar a legenda **`HELP`**, latência `<= 250 ms`, expressão facial aplicada no avatar PiP e áudio/legenda traduzidos sem LLM.
- Clicar em **Simular Falha TURN** mostrando degradação elegante para `degraded-subtitles-only` enquanto sinais continuam chegando.
- No painel médico abaixo, apontar o aviso permanente de não-diagnóstico, marcar o consentimento LGPD, simular **Dor Torácica Esquerda** (`"Possível dor torácica esquerda — confirmar com o paciente."`) e executar a **Confirmação Humana**.

### 6. Gravação em `/gravar` e Tutor Biomecânico em `/training` (`8:00 – 9:00`, **1 min** · Slide 8)
- Em `/gravar`, aceitar a autorização e gravar um item. Só os pontos das mãos, do corpo e do rosto são enviados, nunca o vídeo.
- Na tela final, clicar em **Apagar tudo**, confirmando a remoção imediata.
- Na Aba 2 (`/training`), clicar em **Deslocar Dedo Indicador (> 25°)** (painel **Vermelho `#FCA5A5/#EF4444`** com dica textual), depois em **Imitar Gabarito** (**Verde `#10B981`**) e ativar o **Modo Canhoto** espelhado.

### 7. Rigor Técnico e Limitações Assumidas (`9:00 – 10:00`, **1 min** · Slides 9–11)
- Fechar com os números reais medidos: `138/138` testes `.NET`, `96,30%` de cobertura no núcleo geométrico/semântico, `21.288 B → 0 B` no benchmark ONNX, `p95 = 112,75 ms` sob carga em `20` salas simultâneas, `0` violações WCAG 2.2 AA (`@axe-core/playwright`) e `8/8` testes Playwright E2E.
- Assumir honestamente as limitações: modelos iniciais `bootstrap-synthetic`, clipes iniciais procedurais e validação com revisores surdos/SUS estruturada em `docs/validacao/` pronta para aplicação presencial.

---

## Plano B Rápido na Hora da Banca

| Ocorrência | Ação Imediata |
|---|---|
| **Webcam recusada ou iluminação ruim na sala** | Usar os cenários de disparo integrados em `/` (Via 1), `/training` e `/room` mantendo WebGL/SignalR reais, ou reproduzir o vídeo de reserva gravado |
| **Rede acadêmica bloqueando P2P/TURN WebRTC** | Acionar demonstração com duas abas no mesmo computador ou clicar **Simular Falha TURN** mostrando o canal SignalR + MessagePack ativo |
| **Ollama local travado/lento** | O fallback determinístico assume automaticamente em menos de `1 ms` sem interromper Via 1 nem Via 2 |

