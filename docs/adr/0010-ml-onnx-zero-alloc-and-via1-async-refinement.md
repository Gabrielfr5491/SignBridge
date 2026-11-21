# ADR 0010 — Pipeline ML, Inferência ONNX Zero-Alocação e Refinamento Assíncrono na Via 1

- **Status:** Aceito (Etapa 6)
- **Data:** 2026-11-20

## Contexto

Na Etapa 6 (`Via 1`: Sinais → Texto e Voz), quadros holísticos contínuos chegam a ~30 FPS via SignalR MessagePack (`SignHub`). Cada janela de movimento válida (`30 × 162` floats em espaço glTF 2.0) precisa ser segmentada, classificada em tempo real dentre os 40 conceitos MVP (para LIBRAS e ASL) e traduzida em fala/texto natural sem provocar pausas de *Garbage Collector* na thread de recepção e sem bloquear quadros subsequentes aguardando a resposta de um LLM.

Identificamos três pontos arquiteturais críticos:

1. **Pressão de GC no ONNX Runtime em chamadas naîve:** Alocar arrays de entrada, `DenseTensor<float>`, listas de `NamedOnnxValue` e materializações LINQ a cada inferência consome ~`21,3 KB` gerenciados por janela classificada.
2. **Desacoplamento de latência entre detecção e refinamento gramatical:** A glosa provisória (`AJUDAR`, `QUERER AGUA`) deve chegar em ≤ 250 ms, enquanto o refinamento contextual via Ollama/NLP pode levar centenas de milissegundos adicionais.
3. **Tempo de vida do objeto `Hub` em SignalR:** Capturar `Clients.Caller` ou `Context` dentro de uma `Task` desacoplada em `SignHub.StreamHolisticFrame` causa `ObjectDisposedException` assim que a invocação inicial retorna.

## Decisões

1. **Pipeline Offline Reprodutível em Python 3.12 + `uv` (`tools/`):**
   - [`tools/mvp_catalog.py`](../../tools/mvp_catalog.py) espelha na ordem exata os `40` `ConceptId`s de `MvpSemanticSeedCatalog.cs`.
   - [`tools/dataset_miner.py`](../../tools/dataset_miner.py) produz tensores `(T=30, F=162)` em espaço glTF normalizado pelos ombros, aplica aumento SO(3) de `±10°` **sem inversão especular** para preservar quiralidade e executa divisão estrita por `signer_id` (`train=8`, `val=2`, `test=2` sinalizantes não vistos).
   - [`tools/train_export_onnx.py`](../../tools/train_export_onnx.py) treina classificador temporal BiGRU e exporta `models/libras.onnx` e `models/asl.onnx` (artefatos binários gitignored), além do fixture compacto [`tiny-sign-classifier.onnx`](../../tests/SignBridge.Tests/Fixtures/tiny-sign-classifier.onnx) para validação offline contínua no CI.
   - Os binários iniciais desta etapa utilizam origem marcada explicitamente como `bootstrap-synthetic` até a gravação no estúdio `/training` (Etapa 7) e avaliação com datasets reais auditados (Etapa 9).

2. **Motor `SignBridge.ML` com Alocação Zero:**
   - [`SignFeatureLayout.cs`](../../src/SignBridge.ML/SignFeatureLayout.cs) e [`KineticActionSpotter.cs`](../../src/SignBridge.ML/KineticActionSpotter.cs) operam sobre `Span<float>` e buffers pré-alocados com histerese `0.35 / 0.18` (descartando micro-tremores abaixo de `6` frames ativos), extração vetorial de concordância (`DirectionalVerbAnalyzer`) e pistas faciais ARKit (`QUESTION_RAISED_BROWS`, `PAIN_BROW_FURROW`).
   - [`OnnxSignClassifier.cs`](../../src/SignBridge.ML/OnnxSignClassifier.cs) mantém `InferenceSession` singleton com pool (`ConcurrentBag<InferenceSlot>`) de arrays fixados via `GC.AllocateArray<float>(..., pinned: true)`, `OrtValue.CreateTensorValueWithData` e `OrtIoBinding` + `RunWithBinding`, eliminando `100%` das alocações gerenciadas em `Classify` (`21.288 B` → `0 B` medidos no `BenchmarkDotNet v0.15.8`, com ganho de `17%` na latência média: `455,1 μs` → `377,5 μs`).

3. **Síntese Glosa → Frase (`SignBridge.Nlp`) e Via 1 em Duas Etapas (`SignBridge.Api` + Angular):**
   - [`DeterministicGlossToSentenceService.cs`](../../src/SignBridge.Nlp/DeterministicGlossToSentenceService.cs) usa `IChatClient` com `Temperature = 0.1`, `Seed = 42`, `ChatResponseFormat.ForJsonSchema<LlmSentenceResponseSchema>()`, cache por sequência normalizada e fallback imediato para [`RuleBasedGlossToSentenceSynthesizer.cs`](../../src/SignBridge.Nlp/RuleBasedGlossToSentenceSynthesizer.cs) respeitando concordância direcional (`1S_TO_2S` vs `2S_TO_1S`) e pontuação interrogativa por expressão facial em `pt-BR` e `en-US`.
   - [`SignHub.StreamHolisticFrame`](../../src/SignBridge.Api/Hubs/SignHub.cs) envia imediatamente `"TranslationUpdate"` com `IsFinal = false` (`ProvisionalGloss`, `DirectionalVector`) via MessagePack e agenda Stage 2 em `Task.Run` usando somente o `connectionId` capturado com `IHubContext<SignHub>.Clients.Client(connectionId)`.
   - No frontend Angular 19, [`Via1PanelComponent`](../../frontend/src/app/translation/via1-panel.component.ts) e [`SpeechSynthesisService`](../../frontend/src/app/translation/speech-synthesis.service.ts) exibem legendas contínuas em tempo real (`role="status"` `aria-live="polite"`) e sintetizam voz (`window.speechSynthesis`) em `pt-BR`/`en-US` com degradação segura quando TTS não estiver disponível.

## Consequências

- O hot path de inferência ONNX em `.NET 10` executa em ~`377,5 μs` com `0 B` alocados, eliminando pressão de GC no streaming contínuo.
- O walking skeleton (`EchoFrame`) permanece intocado enquanto `StreamHolisticFrame` entrega glosas provisórias imediatas e frases finais assíncronas via o mesmo túnel MessagePack.
- A substituição futura dos modelos `libras.onnx` / `asl.onnx` por versões treinadas no estúdio `/training` (Etapa 7) e em corpora reais (Etapa 9) preserva integralmente a assinatura `[B, 30, 162] -> [B, 40]` e todos os contratos de runtime.
