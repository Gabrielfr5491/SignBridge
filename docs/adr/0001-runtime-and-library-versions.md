# ADR 0001 — Versões de Runtime e Bibliotecas

- **Status:** Aceito (Etapa 0)
- **Data:** 2026-11-19

## Contexto

O Prompt Mestre especifica `.NET 8/9`, `Angular 19`, `Python 3.12` e verificação formal das versões e assinaturas das bibliotecas antes de codificar em produção. A inspeção do ambiente local e dos registros oficiais (NuGet e npm) em `2026-11-19` mostrou:

- Único SDK/Runtime .NET instalado na máquina: **`.NET 10.0.403`** (LTS, runtime `10.0.14`). Não há SDK/runtime .NET 8 ou 9 instalado localmente.
- **Node.js `v24.21.0`** / **npm `12.2.0`**.
- **Python `3.14.7`** no sistema e **`uv`** disponível para provisionar **`Python 3.12`** isolado em `tools/.venv` (já que `mediapipe`/`pytorch` frequentemente têm suporte de wheels atrasado em Python 3.14).

## Decisões

### 1. Backend (.NET)

- **TargetFramework:** **`net10.0`** (LTS disponível localmente; mantém compatibilidade de APIs com ASP.NET Core, `System.Numerics`, `ArrayPool<T>` e `Span<T>`). *Caso o usuário exija estritamente `net9.0`, requer instalar o SDK 9.0 antes da Etapa 1.*
- **`SharpGLTF.Toolkit`:** **`1.0.7`** (NuGet, licença MIT). Verificado no Spike C (`SceneBuilder`, `NodeBuilder.UseRotation`, `MeshBuilder<VertexPositionNormal, VertexEmpty, VertexJoints4>`, `SaveGLB`).
- **`Microsoft.ML.OnnxRuntime`:** **`1.32.0`** (NuGet, licença MIT). API zero-alocação confirmada via `OrtValue.CreateTensorValueWithData` + `OrtIoBinding`.
- **`Microsoft.Extensions.AI`:** **`11.0.0`** (NuGet, licença MIT) + **`OllamaSharp` `5.5.2`** (provedor Ollama para `IChatClient`). Confirmado suporte a `ChatOptions` (`Temperature`, `ResponseFormat = ChatResponseFormatJson`) e `GetResponseAsync<T>`.
- **`MessagePack`:** **`3.1.12`** (NuGet, licença MIT) + **`Microsoft.AspNetCore.SignalR.Protocols.MessagePack`** alinhado ao `10.0.x` do ASP.NET Core.
- **`Npgsql.EntityFrameworkCore.PostgreSQL`:** **`10.0.3`** (NuGet, PostgreSQL license).
- **Testes e Benchmarks:**
  - `xUnit` + **`FluentAssertions` `7.2.2`** (**fixado na série 7.x**, licença **Apache-2.0**; a série 8.x alterou a licença para comercial Xceed).
  - **`FsCheck.Xunit` `3.6.0`** (testes baseados em propriedade na Etapa 3).
  - **`BenchmarkDotNet` `0.15.8`** (provas de alocação na Etapa 6).

### 2. Frontend (Angular + Visão + 3D)

- **Angular:** série **`19.2.x`** (`@angular/core@19.2.19`, compatível com Node `>=22.0.0`, validado para `Node v24.21.0`), standalone, Signals, `ChangeDetectionStrategy.OnPush`, `TypeScript strict: true`.
- **`@mediapipe/tasks-vision`:** **`1.2.3`** (npm, Apache-2.0). Confirmado no Spike A com `HolisticLandmarker`, `outputFaceBlendshapes`, `poseWorldLandmarks`, `leftHandWorldLandmarks`, `rightHandWorldLandmarks` e `FilesetResolver.forVisionTasks(basePath, true)` em ES Module Web Worker.
- **`three`:** **`0.187.0`** (npm, MIT). Confirmado nos Spikes B e C com `GLTFLoader`, `AnimationMixer` e `morphTargetInfluences`.
- **`gltf-validator`:** **`2.0.0-dev.3.10`** (npm, Apache-2.0, Khronos Group) para validação obrigatória de todo `.glb` gerado.
- **`@microsoft/signalr` e `@microsoft/signalr-protocol-msgpack`:** fixados na série **`10.0.x`** (ou `11.0.0` validado com hub ASP.NET Core 10 na Etapa 2).

### 3. Pipeline de IA (`tools/`)

- **Python:** **`3.12`** gerenciado via `uv` (`uv venv --python 3.12`) na Etapa 6, com `mediapipe`, `torch`, `onnx`, `pandas`/`pyarrow` (`.parquet`).

## Consequências

- Todas as assinaturas e versões acima estão registradas e reprodutíveis em máquinas limpas.
- Evita-se risco de licença comercial acidental com `FluentAssertions 8+` e incompatibilidade de wheels Python 3.14 com MediaPipe/PyTorch.
