# ADR 0005 — Privacidade (LGPD) e Ética no Apoio à Triagem Médica

- **Status:** Aceito (Etapa 0)
- **Data:** 2026-11-19

## Contexto

O SignBridge 3D processa imagem de câmera de pessoas reais no estúdio `/training`, transmite expressões faciais em chamadas bilíngues (`Via 3`) e inclui um painel de triagem médica combinando colisão anatômica mão-corpo e pontuação facial de dor. Isso envolve dados biométricos sensíveis (LGPD) e risco ético clínico.

## Decisões

1. **Conformidade LGPD (Dados Biométricos e Vídeo):**
   - **Nenhum vídeo bruto** ou frame de câmera é persistido em disco ou enviado para armazenamento no servidor.
   - O estúdio `/training` exige **tela explícita de consentimento** antes de capturar qualquer amostra, grava exclusivamente arrays numéricos de **landmarks 3D normalizados** associados a um identificador anônimo/revogável e expõe endpoint explícito de **exclusão de dados do usuário** (`DELETE`).
   - Na sala WebRTC (`Via 3`), o vídeo P2P (quando habilitado pelo usuário) trafega direto entre pares via WebRTC; para o servidor SignalR e para o avatar do destinatário trafegam **apenas os 52 coeficientes numéricos de blendshape** e landmarks/conceitos, nunca a imagem do rosto.

2. **Ética e Limites da Triagem Médica:**
   - A funcionalidade é apresentada exclusivamente como **apoio de comunicação** entre paciente surdo e profissional de saúde.
   - A interface exibe **aviso permanente e visível** de que o sistema **não realiza diagnóstico médico** nem toma decisão clínica automática.
   - Alertas gerados por proximidade mão-região + expressões de dor (`browDown`, `eyeSquint`, `mouthStretch`) são exibidos como sugestão textual condicionada (**confirmação humana obrigatória**).

3. **Acessibilidade Obrigatória da Interface:**
   - Toda fala sintetizada tem legenda visível simultânea; todo alerta usa sinalização visual (nunca apenas som); contraste mínimo WCAG AA e navegação completa por teclado.

## Consequências

- Garante aderência ética para avaliação pela banca e conformidade de dados desde a arquitetura inicial.
