# ADR 0009 — Pipeline de Rigging `.glb`, Retargeting no Three.js e Síntese PT/EN → Glosa com Fallback

- **Status:** Aceito (Etapa 5)
- **Data:** 2026-11-20
- **Atualização (2026-12-22):** os clipes procedurais de Libras foram substituídos por sinais reais do dicionário do VLibras. Veja [`docs/avatar-signs.md`](../avatar-signs.md). A ASL continua com os clipes descritos abaixo.

## Contexto

Na Etapa 5 (`Via 2`: Texto ou Voz → Avatar 3D), precisamos transformar texto em português/inglês (ou fala via `SpeechRecognition`) em uma sequência contínua de animações esqueléticas executadas no avatar `brunette-t.glb` (`Three.js`), cobrindo o vocabulário fechado MVP de 40 conceitos e datilologia (`A–Z`) para termos fora do vocabulário, mantendo `0` ativos motion-capture de terceiros e validando cada arquivo `.glb` no schema glTF 2.0 antes de servi-lo.

Ao integrar `brunette-t.glb` com clipes gerados via `SharpGLTF.Toolkit` e execução paralela de testes E2E em SwiftShader, identificamos três detalhes técnicos decisivos:

1. **Rotações bind de clavícula no `brunette-t.glb`:** Os ossos `LeftShoulder` e `RightShoulder` do avatar Ready Player Me possuem rotações bind não-identidade (~90°). Sobrescrever todos os ossos da hierarquia em cada `.glb` deformaria os ombros ao aplicar retargeting no `THREE.AnimationMixer`.
2. **Desdobramento angular de Euler (`> ±90°`) no clamping anatômico:** Flexões de cotovelo (`[0°, 145°]`) e interfalângica proximal PIP (`[0°, 110°]`) sofrem dobramento de `Asin` ao extrair ângulos de Euler se o hemisfério de `roll` não for desenrolado (`±180°`).
3. **Colisão de instâncias no `THREE.AnimationMixer` em letras repetidas:** `mixer.clipAction(clip)` retorna sempre a mesma instância de `AnimationAction` para um mesmo `AnimationClip`. Em soletrações com letras consecutivas idênticas (ex.: `"LL"`), `previousAction.crossFadeTo(nextAction, 0.22, false)` falharia caso `previousAction === nextAction`.

## Decisões

1. **Cinemática e Clamping Anatômico (`SignBridge.Rigging3D/Kinematics/`):**
   - [`HumanoidBoneNames.cs`](../../src/SignBridge.Rigging3D/Kinematics/HumanoidBoneNames.cs) define os 44 ossos canônicos de tronco, cabeça, braços e mãos (`15` ossos bilaterais) idênticos ao `brunette-t.glb`.
   - [`JointAngleLimits.cs`](../../src/SignBridge.Rigging3D/Kinematics/JointAngleLimits.cs) impõe limites biomecânicos por articulação (`Arm`, `ForeArm`, `Hand`, `Thumb1..3`, `1..3`) com unwrap explícito quando `|roll| > π/2`.
   - [`BoneKinematicsCalculator.cs`](../../src/SignBridge.Rigging3D/Kinematics/BoneKinematicsCalculator.cs) calcula quaternions unitários a partir de landmarks 3D em espaço glTF com clamping opcional.

2. **Pipeline `SharpGLTF.Toolkit@1.0.7` e Validação Estrita (`SignBridge.Rigging3D/Export/` + `SignBridge.Api/Clips/`):**
   - [`AvatarAnimationBuilder.cs`](../../src/SignBridge.Rigging3D/Export/AvatarAnimationBuilder.cs) gera clipes leves animation-only animando exclusivamente os ossos presentes nos keyframes (preservando `LeftShoulder`/`RightShoulder` intactos), aplica interpolação `Quaternion.Slerp` pelo menor arco (hemisfério alinhado), filtro `OneEuroQuaternionFilter` opcional, e valida o binário final com cabeçalho `0x46546C67` + `ModelRoot.ReadGLB(..., ValidationMode.Strict)`.
   - [`MvpClipLibraryGenerator.cs`](../../src/SignBridge.Rigging3D/Export/MvpClipLibraryGenerator.cs) cria `66` clipes autorais iniciais (`40` conceitos MVP + `26` letras `A–Z`), auditados externamente no Khronos `gltf-validator@2.0.0-dev.3.10` (`66/66` aprovados, `0` erros, `0` avisos, tamanhos entre `15.780` e `37.224` bytes) e servidos com dupla verificação por [`ValidatedClipStore.cs`](../../src/SignBridge.Api/Clips/ValidatedClipStore.cs) em `GET /api/clips/concepts/{conceptId}` e `GET /api/clips/letters/{letter}`.
   - *Nota de honestidade linguística:* estes `66` clipes procedurais iniciais validam a arquitetura cinemática/retargeting; capturas naturais gravadas pela equipe no estúdio `/training` substituem/refinam os movimentos na Etapa 7 com revisão de pessoa surda na Etapa 9.

3. **Síntese PT-BR / EN-US → Glosa (`SignBridge.Nlp` + `POST /api/translate/text-to-sign`):**
   - [`DeterministicTextToGlossService.cs`](../../src/SignBridge.Nlp/DeterministicTextToGlossService.cs) usa `IChatClient` (`Microsoft.Extensions.AI@11.0.0` + `OllamaSharp@5.5.2`) com `Temperature = 0.1f`, `Seed = 42L`, `ChatResponseFormat.ForJsonSchema<LlmGlossResponseSchema>()`, cache por frase normalizada em memória e timeout automático com reserva determinística em [`RuleBasedTextToGlossSynthesizer.cs`](../../src/SignBridge.Nlp/RuleBasedTextToGlossSynthesizer.cs) (cobrindo os 40 conceitos MVP, inferência direcional `1S_TO_2S`/`2S_TO_1S`, dicas não-manuais e soletração ASCII para termos fora do vocabulário).

4. **Visualizador Angular 19 + Three.js (`frontend/src/app/avatar/`):**
   - [`AvatarViewerComponent`](../../frontend/src/app/avatar/avatar-viewer.component.ts) substitui o stage do walking skeleton preservando toda a telemetria/controles da Etapa 2 e adiciona reprodução enfileirada via `THREE.AnimationMixer` com `clip.clone()`, pré-carregamento do próximo clipe, morph targets faciais (52 ARKit) via [`mapFacialExpressionHintToBlendshapes`](../../frontend/src/app/avatar/animation-queue.controller.ts), clamping de `delta <= 0,05 s` e transição `previousAction.crossFadeTo(nextAction, 0.22, false)`.
   - [`playwright.config.ts`](../../frontend/playwright.config.ts) fixa `workers: 1` junto a `fullyParallel: false` para impedir disputa de CPU/SwiftShader entre duas instâncias simultâneas de Chromium WebGL + MediaPipe durante E2E.

## Consequências

- Toda a cadeia Via 2 funciona offline e online sem dependência obrigatória de serviço Ollama externo nem de bancos de animações de terceiros.
- Clipes individuais inválidos nunca chegam ao navegador por imposição dupla de `ValidationMode.Strict` no builder e no endpoint HTTP.
- O estúdio `/training` (Etapa 7) e os revisores surdos (Etapa 9) podem substituir qualquer `.glb` mantendo exatamente o mesmo contrato e pipeline de reprodução.
