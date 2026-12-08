# Relatório de Machine Learning e Inferência em Tempo Real — SignBridge 3D (Etapa 6)

- **Data:** 2026-11-20
- **Branch:** `feat/etapa-6-ia`
- **Modelos exportados (artefatos locais gitignored):** `models/libras.onnx` (`827.567` bytes) · `models/asl.onnx` (`827.567` bytes)
- **Fixture versionado de CI:** [`tests/SignBridge.Tests/Fixtures/tiny-sign-classifier.onnx`](../tests/SignBridge.Tests/Fixtures/tiny-sign-classifier.onnx) (`14 KB`, contrato `[B, 30, 162] -> [B, 40]`)
- **Rótulos versionados:** [`models/libras.labels.json`](../models/libras.labels.json) · [`models/asl.labels.json`](../models/asl.labels.json)

---

> [!IMPORTANT]
> **Nota de Honestidade Científica (`bootstrap-synthetic`):**
> Nesta Etapa 6, nenhum conjunto público completo de vídeos reais (MINDS-Libras / ASL Citizen) foi embutido no repositório nem capturado ainda pelo estúdio próprio `/training` (previsto na Etapa 7). Por isso, os artefatos iniciais `libras.onnx` e `asl.onnx` foram treinados sobre coordenadas sintéticas estruturadas em espaço glTF (`datasetSource: bootstrap-synthetic`) geradas por [`tools/dataset_miner.py`](../tools/dataset_miner.py) exclusivamente para validar o pipeline de treinamento, divisão rigorosa por indivíduo, exportação ONNX e inferência com alocação zero no .NET. As métricas de `1,00` abaixo refletem a separabilidade desse conjunto sintético inicial e deverão ser substituídas e reavaliadas na Etapa 7/9 com capturas reais gravadas em estúdio e validação por sinalizantes surdos (mantendo o status linguístico `PENDENTE_VALIDACAO`).

---

## 1. Pipeline Python Offline (`tools/`)

Gerenciado via `uv` com CPython `3.12.16` em [`tools/pyproject.toml`](../tools/pyproject.toml):
- `torch==2.8.0+cpu`, `onnx==1.23.2`, `onnxruntime==1.32.0`, `onnxscript==0.7.2`
- `pyarrow==19.0.1`, `pandas==2.3.3`, `numpy==2.5.5`, `scikit-learn==1.9.1`, `pytest==8.4.2`

### Extração de Features e Aumento SO(3) Sem Inversão Quiral ([`dataset_miner.py`](../tools/dataset_miner.py))
- **Representação temporal fixa:** janela `(T=30, F=162)` por amostra, em espaço **glTF 2.0** (`(x_gltf, y_gltf, z_gltf) = (-x_mp, -y_mp, -z_mp)`) normalizado pelo ponto médio entre os ombros (`11` e `12`) e escala pela largura biacromial.
- **Composição por quadro (`162` floats):**
  - Tronco/braços (`Pose[11..22]`): `12` landmarks × `3` = `36` floats (`offsets 0..35`)
  - Mão esquerda (`21` landmarks × `3`): `63` floats (`offsets 36..98`)
  - Mão direita (`21` landmarks × `3`): `63` floats (`offsets 99..161`)
- **Aumento de dados seguro para quiralidade:** rotações aleatórias SO(3) de `±10°` nos três eixos, variação isotrópica de escala e perturbação gaussiana leve **somente no conjunto de treino**, preservando integralmente a quiralidade esquerda/direita (nenhuma inversão especular/espelhamento é aplicada).
- **Prevenção de vazamento de dados (person-level split):** [`split_by_person`](../tools/dataset_miner.py) particiona estritamente pelo campo `signer_id` (`train_signers` = 8 indivíduos, `val_signers` = 2 indivíduos, `test_signers` = 2 indivíduos nunca vistos). A suíte [`test_ml_pipeline.py`](../tools/tests/test_ml_pipeline.py) (`6/6` aprovados em `pytest`) garante interseção vazia entre os três conjuntos.

### Arquitetura e Exportação ONNX ([`train_export_onnx.py`](../tools/train_export_onnx.py))
- Arquitetura `TemporalSignClassifier`: camada de projeção linear + normalização (`LayerNorm`) + BiGRU temporal (`hidden=64`, bidirecional) + *mean/last pooling* + classificador linear sobre as `40` classes do [`mvp_catalog.py`](../tools/mvp_catalog.py).
- O modelo exportado recebe `landmarks: float32[batch, 30, 162]` e produz `logits: float32[batch, 40]`, validado numéricamente em PyTorch vs `onnxruntime` antes da publicação.

---

## 2. Métricas Quantitativas por Idioma de Sinais

Dados extraídos diretamente de [`docs/ml/libras_metrics.json`](ml/libras_metrics.json) e [`docs/ml/asl_metrics.json`](ml/asl_metrics.json):

| Métrica | LIBRAS (`libras_mvp.parquet`) | ASL (`asl_mvp.parquet`) |
|---|---|---|
| Origem dos dados | `bootstrap-synthetic` | `bootstrap-synthetic` |
| Amostras treino / val / teste | `5760` / `480` / `480` | `5760` / `480` / `480` |
| Sinalizantes treino (`8`) | `signer_02..06, 09, 11, 12` | `signer_02..06, 09, 11, 12` |
| Sinalizantes validação (`2`) | `signer_07, signer_10` | `signer_07, signer_10` |
| Sinalizantes teste não vistos (`2`) | `signer_01, signer_08` | `signer_01, signer_08` |
| Melhor acurácia validação | `1.0000` (`100,00%`) | `0.9854` (`98,54%`) |
| **Acurácia em sinalizantes não vistos (PyTorch)** | **`1.0000` (`100,00%`)** | **`1.0000` (`100,00%`)** |
| **Acurácia em sinalizantes não vistos (`onnxruntime`)** | **`1.0000` (`100,00%`)** | **`1.0000` (`100,00%`)** |
| Macro-F1 (40 classes, suporte 12/classe) | `1.0000` | `1.0000` |
| Menor F1 entre as 40 classes | `1.0000` | `1.0000` |
| Erros fora da diagonal (matriz 40×40) | `0` / `480` | `0` / `480` |
| Máxima diferença absoluta ONNX vs PyTorch | `5,72 × 10⁻⁶` | `5,72 × 10⁻⁶` |
| Tamanho do modelo `.onnx` | `827.567` bytes (~`808 KB`) | `827.567` bytes (~`808 KB`) |

### Separação Rigorosa Treino vs. Avaliação e Acertos Isolados vs. Frases Completas
Seguindo boas práticas de transparência em reconhecimento de Libras publicadas pela iniciativa comunitária brasileira ([Carta Aberta do IA Libras](https://ialibras.com.br/carta-aberta)):
- **Separação estrita por sinalizante (person-level split):** os indivíduos usados no treino (`signer_02..06, 09, 11, 12`) e validação (`signer_07, signer_10`) são **disjuntos** dos indivíduos inéditos de avaliação (`signer_01, signer_08`), nunca misturando quadros da mesma pessoa entre treino e teste.
- **Publicação separada por granularidade:** reportamos **sinais isolados** separadamente de **frases completas inéditas** e nunca usamos a métrica sintética inicial (`bootstrap-synthetic`) como promessa de acurácia clínica ou comunitária em produção.

| Escopo de Avaliação | Indivíduos de Treino | Indivíduos Inéditos de Avaliação | LIBRAS (`onnxruntime`) | ASL (`onnxruntime`) | Status de Campo |
|---|---|---|---|---|---|
| **Sinais isolados (`40` conceitos)** | `8` (`signer_02..06,09,11,12`) | `2` (`signer_01, signer_08`) | `1,0000` *(sintético inicial)* | `1,0000` *(sintético inicial)* | `PENDENTE_VALIDACAO` em gravações inéditas da comunidade |
| **Frases completas contínuas (`24` frases de campus/info/cumprimentos)** | `8` *(a coletar com revisor surdo)* | `2+` *(sinalizantes inéditos fora do treino)* | **Ainda não medido em vídeo real contínuo** *(fallback explícito via catálogo revisado + câmera com estados `Mãos fora do quadro` / `Não reconheci este sinal` / `Resultado parcial`)* | **Trilha separada** *(WFD/WASLI, sem troca direta de dicionário)* | `PENDENTE_VALIDACAO` |

- **Privacidade explícita:** frames de câmera usados apenas para traduzir na sessão do Tradutor e na Sala permanecem transitórios (sem persistência em disco ou banco); capturas no módulo Tutor/Estúdio somente são salvas quando a pessoa escolhe enviar contribuição com consentimento explícito.

---

## 3. Benchmark .NET (`BenchmarkDotNet v0.15.8`) — Inferência ONNX Antes vs. Depois

Executado em `.NET 10.0.14` (`X64 RyuJIT x86-64-v3`, AMD Ryzen 5 PRO 3400G, Modo `Release`, `LaunchCount=1`, `WarmupCount=2`, `IterationCount=6`) via [`OnnxClassifierBenchmarks.cs`](../benchmarks/SignBridge.Benchmarks/OnnxClassifierBenchmarks.cs):

- **Baseline (`Naive_Before_Allocating`):** aloca cópia de `4860` floats, encapsula em `DenseTensor<float>`, cria lista `NamedOnnxValue` e materializa logits via LINQ (`.AsEnumerable().ToArray()`, `.Select(...).ToArray()`).
- **Otimizado (`Optimized_After_ZeroAlloc`):** `InferenceSession` singleton pré-aquecido com `ConcurrentBag<InferenceSlot>` contendo buffers fixados em memória (`GC.AllocateArray<float>(..., pinned: true)`), `OrtValue.CreateTensorValueWithData`, `OrtIoBinding`, `_session.RunWithBinding` e softmax/argmax em laço `for` puro (com `ArrayPool<float>.Shared` na sobrecarga de reamostragem [`ClassifyRawFrames`](../src/SignBridge.ML/OnnxSignClassifier.cs)).

| Método | Média (`Mean`) | Erro (99,9% CI) | Desvio Padrão | Ratio | Gen0 (/1000 ops) | Alocado / op (`Allocated`) | Alloc Ratio |
|---|---:|---:|---:|---:|---:|---:|---:|
| `Naive_Before_Allocating` | `455,1 μs` | `113,92 μs` | `40,63 μs` | `1,01` | `9,7656` | **`21.288 B`** | `1,00` |
| `Optimized_After_ZeroAlloc` | **`377,5 μs`** | `53,93 μs` | `19,23 μs` | **`0,83`** | **`—`** | **`0 B` (`-`)** | **`0,00`** |

Redução observada de **`21.288 B` → `0 B` gerenciados** por inferência (`100%` de eliminação de alocações no hot path) e redução de **`17%` na latência média** (`455,1 μs` → `377,5 μs`).

---

## 4. Spotter Cinético e Refinamento Assíncrono em Duas Etapas (Via 1)

- **Segmentação cinética ([`KineticActionSpotter.cs`](../src/SignBridge.ML/KineticActionSpotter.cs)):** histerese de velocidade de punho (`StartSpeedThreshold = 0.35`, `EndSpeedThreshold = 0.18`), mínimo de `6` frames ativos para descartar micro-tremores, limite máximo de `90` frames, extração da direção dominante de deslocamento pelo `DirectionalVerbAnalyzer` (`1S_TO_2S`, `2S_TO_1S`, `LEFT_TO_RIGHT`, `RIGHT_TO_LEFT`) e inferência de pistas faciais ARKit (`QUESTION_RAISED_BROWS`, `PAIN_BROW_FURROW`, `NEUTRAL`).
- **NLP Glosa → Frase (`SignBridge.Nlp`):** [`DeterministicGlossToSentenceService.cs`](../src/SignBridge.Nlp/DeterministicGlossToSentenceService.cs) usa `IChatClient` (`Temperature = 0.1`, `Seed = 42`, `ChatResponseFormat.ForJsonSchema<LlmSentenceResponseSchema>()`) com cache por sequência e fallback determinístico imediato para [`RuleBasedGlossToSentenceSynthesizer.cs`](../src/SignBridge.Nlp/RuleBasedGlossToSentenceSynthesizer.cs) (ex.: `VERB_HELP + 1S_TO_2S` → `"Eu te ajudo."` / `"I help you."`; `VERB_HELP + 2S_TO_1S` → `"Você me ajuda."` / `"You help me."`).
- **Fluxo assíncrono no `SignHub` ([`SignHub.cs`](../src/SignBridge.Api/Hubs/SignHub.cs)):** `StreamHolisticFrame` responde imediatamente a glosa provisória (`IsFinal = false`, ≤ 250 ms) via MessagePack (`"TranslationUpdate"`) e dispara o refinamento NLP em background via `IHubContext<SignHub>.Clients.Client(connectionId)` sem bloquear o hub de quadros nem prender o tempo de vida do `Hub` em `Task.Run`.
