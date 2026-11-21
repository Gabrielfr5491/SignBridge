# ADR 0012 — Sala Bilíngue WebRTC + Avatar PiP (Via 3) e Apoio à Triagem Clínica

- **Status:** Aceito (Etapa 8)
- **Data:** 2026-11-21

## Contexto

Na Etapa 8, precisávamos viabilizar dois recursos críticos das versões V1/V2 mantendo estrita arquitetura limpa, privacidade por padrão (ADR 0005) e latência interacional abaixo de `250 ms`:

1. **Via 3 (`LIBRAS ↔ ASL`) em chamada WebRTC com Avatar PiP:** Conectar dois ou mais participantes falando variações regionais (`LIBRAS-BR`, `LIBRAS-BA`, `LIBRAS-SP`, `ASL-US`) em uma sala única com vídeo P2P (STUN/TURN), legendas em tempo real, áudio opcional (TTS), relé contínuo das `52` expressões faciais ARKit e renderização 3D em Picture-in-Picture (PiP), sem invocar nenhum LLM no caminho quente e degradando com segurança caso TURN/ICE falhe.
2. **Apoio à Triagem Clínica Sem Diagnóstico:** Combinar colisão anatômica normalizada (`AnatomicalCollisionDetector`) com expressão facial de dor ponderada para alertar o profissional de saúde somente após consentimento explícito LGPD, aviso permanente não-diagnóstico e confirmação humana obrigatória, sem jamais enviar ou armazenar vídeo ou áudio bruto.

## Decisões

1. **Hub SignalR + MessagePack `/hubs/room` e Coordenador Stateful (`SignBridge.Api/Room/`):**
   - [`BilingualSignRoomHub`](../../src/SignBridge.Api/Hubs/BilingualSignRoomHub.cs) separa sinalização WebRTC (`SendOffer`, `SendAnswer`, `SendIceCandidate` → `ReceiveWebRtcSignal`), streaming holístico a 30 FPS (`StreamRoomFrame`), envio direto no pivô (`SendConceptSign` → `ReceiveAvatarCommand`) e relé exclusivamente numérico dos `52` blendshapes faciais (`SendLiveBlendshapes` → `ReceiveLiveBlendshapes`).
   - [`BilingualRoomCoordinator`](../../src/SignBridge.Api/Room/BilingualRoomCoordinator.cs) mantém estado isolado por conexão (`OneEuroFilter3D` por punho, `KineticActionSpotter` + `SignFeatureLayout`, `Via1ClassifierRegistry`, `AnatomicalCollisionDetector`) e traduz diretamente pelo `CrossSignTranslationService` (zero LLM, preservação de `DirectionalVector` e das `52` expressões faciais).
   - [`IceServerConfigurationProvider`](../../src/SignBridge.Api/Room/IceServerConfigurationProvider.cs) expõe `GET /api/room/ice-config` com servidores STUN padrão e suporte opcional a credenciais TURN por configuração/ambiente (`Turn:Urls`/`SIGNBRIDGE_TURN_URLS`).

2. **Motor de Triagem Não-Diagnóstico & Validação LGPD (`MedicalTriageService` + Angular `medical/`):**
   - [`MedicalTriageService`](../../src/SignBridge.Api/Room/MedicalTriageService.cs) exige `consentAccepted = true`, rejeita (`400`) qualquer campo de mídia bruta via `[JsonExtensionData]` e alinha a extração exata pelos índices base-0 de [`arkit-blendshapes.ts`](../../frontend/src/app/contracts/arkit-blendshapes.ts) (`10, 11, 29, 30, 41, 42`).
   - Em conjunto, [`MedicalTriagePanelComponent`](../../frontend/src/app/medical/medical-triage-panel.component.ts) mantém sempre visível o aviso `role="note"` de não-diagnóstico, bloqueia disparos até o aceite explícito LGPD e exige confirmação profissional (`Confirmar Pergunta com o Paciente`) em cada alerta (`region`, `painScore`, `suggestedPrompt`).

3. **Frontend Angular 19 `/room`, Degradação WebRTC e `AvatarViewerComponent` PiP:**
   - [`BilingualRoomService`](../../frontend/src/app/room/bilingual-room.service.ts) negocia `RTCPeerConnection` com injeção de fábrica testável (`SIGNBRIDGE_RTC_FACTORY`), reconexão automática SignalR com re-entrada automática na sala (`JoinRoom`) e transição imediata para `degraded-subtitles-only` quando ICE/TURN falha ou `RTCPeerConnection` está indisponível — preservando legendas em tempo real, blendshapes e fila de clipes 3D.
   - [`AvatarViewerComponent`](../../frontend/src/app/avatar/avatar-viewer.component.ts) recebeu modo `[compact]="true"` para enquadramento PiP, fila com `liveBlendshapes` opcionais por item, aplicação imediata via `applyLiveBlendshapes` e atributo observável `data-blendshape-peak`.

## Consequências

- A sala `/room` valida em E2E multi-abas (`LIBRAS-BR → ASL-US`) entrega `<= 250 ms` do comando 3D com reprodução do clipe `.glb` no PiP, relé numérico facial `> 0.5`, degradação elegante sob falha TURN mantendo o pivô ativo e fluxo clínico compatível com ADR 0005.
- **Nota técnica para a Etapa 9:** Ao alinhar os índices base-0 de [`arkit-blendshapes.ts`](../../frontend/src/app/contracts/arkit-blendshapes.ts) em `MedicalTriageService`, observou-se que [`KineticActionSpotter.InferFacialExpressionHint`](../../src/SignBridge.ML/KineticActionSpotter.cs) (Etapa 6) utiliza índices com deslocamento `+1/+2`; auditar e alinhar esses índices na revisão de qualidade da Etapa 9.

