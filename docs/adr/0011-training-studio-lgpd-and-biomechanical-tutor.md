# ADR 0011 — Estúdio `/training` Dual-Purpose, Privacidade LGPD e Tutor Biomecânico

- **Status:** Aceito (Etapa 7)
- **Data:** 2026-11-20
- **Alterado em 2026-12-23:** a tela de contribuição saiu de `/training`. Sinais para o treino do site são gravados em `/gravar` e, com autorização, no Tradutor ([GRAVACOES.md](../GRAVACOES.md)). Em `/training` ficam o tutor e o treino pessoal, que não envia nada. Os endpoints `/api/training/samples` continuam na API, sem tela que os use.

## Contexto

Na Etapa 7, precisávamos viabilizar dois fluxos integrados sem violar privacidade (LGPD) nem a separação de arquitetura limpa:

1. **Estúdio `/training` de propósito duplo:** Uma única gravação de sinal (`~3 s` @ `30 FPS`, `90` quadros) deveria produzir simultaneamente:
   - uma amostra estruturada para re-treino futuro em [`tools/dataset_miner.py`](../../tools/dataset_miner.py) (`--mode studio`), e
   - um clipe 3D `.glb` reproduzível imediatamente no avatar `brunette-t.glb` (`THREE.AnimationMixer`), validado antes de salvar.
2. **Proteção estrita de dados biométricos sensíveis (LGPD):** Vídeo e áudio brutos jamais podem ser transmitidos ou persistidos; é obrigatório exigir consentimento explícito prévio e prover exclusão completa por participante.
3. **Tutor biomecânico em tempo real (`≤ 100 ms`):** Comparar as `15` articulações da mão do aluno (`Thumb/Index/Middle/Ring/Pinky 1..3`) contra o gabarito usando `BiomechanicalTutorEvaluator` (`< 15°` verde `#10B981`, `15°–25°` âmbar `#F59E0B`, `> 25°` vermelho `#EF4444` com dica textual) e oferecer modo canhoto por espelhamento sagital.

## Decisões

1. **Contratos Landmarks-Only e Exclusão LGPD (`SignBridge.Api/Training/TrainingStudioService.cs`):**
   - [`TrainingSampleUploadRequest`](../../src/SignBridge.Api/Training/TrainingStudioModels.cs) exige `consentAccepted = true` e `consentVersion` não vazia, usando `[JsonExtensionData]` para rejeitar explicitamente (`400 BadRequest`) qualquer campo de mídia bruta (`video`, `rawVideo`, `videoBase64`, `videoUrl`, `image`, `imageBase64`, `audio`, `audioBase64`, `frameDataUrl`).
   - `SaveDualPurposeSampleAsync` converte landmarks de MediaPipe para espaço glTF (`CoordinateAxisConverter.MediaPipeToGltf`), computa rotações via `BoneKinematicsCalculator.ComputeFromLandmarks`, exporta o `.glb` via `AvatarAnimationBuilder.BuildGlb` com filtro One-Euro e valida rigorosamente via `AvatarAnimationBuilder.ValidateGlb` antes de persistir o JSON (`signerId`, `conceptId`, `locale`, `frames`) e o `.glb` em diretório `training-data/` (ignorado pelo Git).
   - `DELETE /api/training/participants/{participantId}` remove todos os arquivos `.json` e `.glb` do participante em disco e do índice em memória (`404` imediato no endpoint de clipe).

2. **Tutor Biomecânico Sem Clamping na Entrada do Aluno (`SignBridge.Api/Training/BiomechanicalTutorService.cs`):**
   - Enquanto os clipes animados `.glb` aplicam limites anatômicos normais, a avaliação do aluno no tutor passa `applyAnatomicalClamping: false` para `BoneKinematicsCalculator.ComputeHandBones` para não mascarar desvios reais ou posturas forçadas acima de `25°`.
   - `TutorReferencePoseCatalog` fornece poses canônicas de 21 pontos por conceito MVP, espelhando `x -> -x` quando `leftHanded = true` para alinhamento exato com `BiomechanicalTutorEvaluator.EvaluatePose(..., mirrorTargetForLeftHanded)`.

3. **Rota Lazy `/training` e Overlay `<canvas>` no Angular 19 (`frontend/src/app/training/`):**
   - [`app.routes.ts`](../../frontend/src/app/app.routes.ts) registra `/training` com carregamento *lazy* (`training-studio-component`), preservando o walking skeleton e as Vias 1/2 intactos na rota `/`.
   - [`TrainingStudioComponent`](../../frontend/src/app/training/training-studio.component.ts) aplica o bloqueio por consentimento LGPD, contagem regressiva com gravação de 3 s (`90` quadros), pré-visualização imediata no [`AvatarViewerComponent`](../../frontend/src/app/avatar/avatar-viewer.component.ts), alternância canhota e exclusão LGPD.
   - [`TutorHandOverlayComponent`](../../frontend/src/app/training/tutor-hand-overlay.component.ts) desenha as 21 articulações e falanges em `<canvas>` colorido pela paleta oficial de 3 faixas (`#10B981`, `#F59E0B`, `#EF4444`) e exibe dicas acessíveis em `role="status"` (`aria-live="polite"`).

## Consequências

- Os novos arquivos JSON gravados em `/training` já seguem o formato esperado por `mine_studio_directory` em [`tools/dataset_miner.py`](../../tools/dataset_miner.py), facilitando o re-treino dos modelos ONNX sem captura de vídeo bruto.
- O estúdio valida em E2E o cumprimento da latência de resposta do tutor (`≤ 100 ms`), geração válida de `.glb`, exclusão LGPD completa (`404` após exclusão) e modo canhoto.

