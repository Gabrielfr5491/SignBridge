# SignBridge 3D — Documento de Trabalho de Conclusão de Curso (TCC)

**Título:** SignBridge 3D: Plataforma Web em Tempo Real para Tradução Bidirecional entre LIBRAS, ASL, Português e Inglês Baseada em Pivô Semântico, Visão Computacional em Navegador e Avatar 3D Anatômico

---

## Resumo

A barreira comunicacional entre pessoas surdas e ouvintes — e entre usuários de diferentes línguas de sinais como a Língua Brasileira de Sinais (LIBRAS) e a *American Sign Language* (ASL) — agrava desigualdades em serviços essenciais, especialmente na saúde e educação. Este trabalho apresenta o **SignBridge 3D**, uma arquitetura web completa em tempo real estruturada em **Clean Architecture** (`.NET 10` e `Angular 19`) que implementa três vias de comunicação sobre um **Pivô Semântico** (`ConceptId` universal): **Via 1** (sinal para texto e voz com inferência ONNX zero-alocação e refinamento assíncrono em duas etapas), **Via 2** (texto ou fala para animação 3D validada em glTF 2.0 com datilologia para termos fora do vocabulário) e **Via 3** (chamada bilíngue `LIBRAS ↔ ASL` via WebRTC + SignalR MessagePack com avatar Picture-in-Picture, relé numérico de `52` expressões faciais ARKit e apoio não-diagnóstico à triagem clínica sob conformidade LGPD). A avaliação automatizada registrou `138/138` testes `.NET` aprovados (`96,30%` de cobertura de linhas no núcleo `SignBridge.Core`), zero alocação de memória gerenciada no caminho crítico de inferência (`21.288 B → 0 B`), latência `p95 = 112,75 ms` sob carga simultânea de `20` salas (`40` clientes), `66/66` clipes `.glb` validados sem erros contra o padrão Khronos glTF 2.0 e `0` violações WCAG 2.2 AA (`@axe-core/playwright`) com auditoria automatizada `8/8` no Playwright. As limitações experimentais — uso de conjunto sintético inicial nos pesos ONNX, caráter procedural dos clipes iniciais e pendência da execução presencial com revisores surdos e teste SUS em usuários humanos — são assumidas de forma transparente com protocolos estruturados para validação em campo.

---

## 1. Introdução e Definição do Problema

Pessoas surdas usuárias de línguas de sinais enfrentam barreiras sistemáticas de comunicação em atendimentos de saúde, atendimento público e ambientes acadêmicos e profissionais. Diferentemente do que sugere o senso comum, línguas de sinais são línguas naturais espaço-visuais completas, com gramática própria (incluindo direcionalidade verbal e expressões não-manuais) e forte variação regional — não havendo equivalência literal palavra-por-sinal com o Português ou o Inglês, nem tampouco uma "língua de sinais universal" entre LIBRAS e ASL.

Sistemas comerciais de tradução existentes costumam limitar-se a traduções unidirecionais baseadas em glosas rígidas, dependem de vídeo enviado continuamente para servidores em nuvem (levantando preocupações sérias sob a Lei Geral de Proteção de Dados — LGPD) ou dependem de modelos de linguagem pesados em tempo real na rota crítica de tradução, elevando latência e risco de alucinação clínica. O problema central atacado pelo **SignBridge 3D** consiste em: **projetar, implementar e verificar uma plataforma aberta e modular capaz de traduzir em baixa latência (`<= 250 ms` no caminho de interação direta) entre LIBRAS, ASL, PT-BR e EN-US com preservação espacial e facial, estrita proteção biométrica (sem tráfego ou gravação de vídeo facial bruto) e acessibilidade web comprovada**.

---

## 2. Objetivos

### Objetivo Geral
Conceber e implementar ponta a ponta a plataforma **SignBridge 3D** em Clean Architecture, operando localmente por um único comando (`docker compose up --build`) ou distribuída em nuvem, abrangendo tradução bidirecional por pivô semântico, estúdio de coleta biométrica compatível com a LGPD, tutor biomecânico angular, sala bilíngue WebRTC e módulo ético de apoio à triagem clínica.

### Objetivos Específicos
1. Definir contratos binários portáteis em `MessagePack` e modelo matemático espacial rigoroso em espaço glTF 2.0 normalizado pela largura biacromial (com filtro One-Euro e remoção de tremor sem inversão especular destrutiva).
2. Construir repositório relacional do **Pivô Semântico** (`PostgreSQL` + `EF Core` + cache `FrozenDictionary` O(1)) contemplando `40` conceitos base, variantes regionais (`LIBRAS-BR`, `LIBRAS-BA`, `LIBRAS-SP`, `ASL-US`), mapa datilológico `A–Z` (`52` registros) e rastreamento explícito do estado `PENDENTE_VALIDACAO`.
3. Implementar pipeline de animação 3D autoral (`SharpGLTF.Toolkit`) com cinemática inversa articular, limites anatômicos e validação estrita glTF 2.0 para os clipes conceituais e de datilologia reproduzidos via `THREE.AnimationMixer`.
4. Prover inferência ONNX BiGRU zero-alocação em C# (`SignBridge.ML`), segmentação cinética por histerese de velocidade e síntese glosa ↔ frase determinística com fallback imediato baseado em regras quando LLMs locais (Ollama) estiverem ausentes.
5. Disponibilizar módulo `/training` com captura exclusiva de coordenadas 3D e direito integral à exclusão, tutor biomecânico em `15` articulações da mão (faixas Verde/Âmbar/Vermelho + modo canhoto), sala `/room` WebRTC PiP (`LIBRAS ↔ ASL` sem LLM) e apoio não-diagnóstico à triagem médica.
6. Verificar a confiabilidade por engenharia guiada a testes (TDD, testes baseados em propriedades com FsCheck, benchmark de memória, carga em `20` salas, E2E multi-abas, auditoria WCAG 2.2 AA e auditoria LGPD) e fornecer roteiros de validação humana sem simulação de resultados.

---

## 3. Revisão de Literatura e Fundamentos Técnicos

- **Reconhecimento e Linguística de Línguas de Sinais:** A estrutura linguística da LIBRAS envolve parâmetros fonológicos (configuração de mão, ponto de articulação, movimento, orientação e expressões não-manuais) e fenômenos morfossintáticos espaciais, como **verbos direcionais** (`AJUDAR`, `DAR`, `PERGUNTAR`, `AVISAR`), nos quais o deslocamento físico de `1S_TO_2S` ("eu → você") para `2S_TO_1S` ("você → eu") inverte os papéis sintáticos de sujeito e objeto. Projetos e acervos como **SignBank/Corpus Libras UFSC**, **MINDS-Libras** e **ASL Citizen** orientam a necessidade de evitar traduções palavra-a-palavra e de manter validação explícita por pessoas surdas.
- **Visão Computacional em Navegador e Preservação de Quiralidade:** Frameworks como `@mediapipe/tasks-vision` executam estimativa de pose (`33` pontos), mãos (`21` pontos por mão) e coeficientes faciais (`52` canais padrão **ARKit**) diretamente no navegador em `Web Worker`. Em conformidade com as descobertas dos Spikes iniciais ([`docs/spikes/`](spikes/)), espelhar a imagem na captura gera auto-vídeo agradável, mas inverter coordenadas no eixo `X` antes da inferência corrói a quiralidade esquerda/direita; assim, o espelhamento permanece estritamente visual no CSS (`scaleX(-1)`), enquanto o sistema matemático converte MediaPipe para **glTF 2.0** (`(+X direita, +Y cima, +Z frente)`).
- **Avatares 3D e Cinemática Anatômica:** A renderização baseada em esqueleto humanoide padrão `Mixamo`/`glTF 2.0` (`brunette-t.glb`, *TalkingHead* CC BY-NC 4.0) permite interpolação suave (*crossfade*) entre clipes pré-validados pelo schema Khronos e aplicação contínua de *morph targets* faciais sem transmitir vídeo pessoal.
- **Privacidade por Design (LGPD) e Ética em Saúde Digital:** A LGPD (Lei nº 13.709/2018) classifica dados biométricos ligados à imagem facial como sensíveis. O projeto adota minimização radical na origem (trafegando apenas coordenadas normalizadas e coeficientes ARKit numéricos), consentimento explícito por módulo, direito à exclusão com verificação HTTP `404` e adesão ética ao princípio de apoio clínico não-diagnóstico com confirmação profissional obrigatória ([ADR 0005](adr/0005-privacy-lgpd-and-medical-triage-ethics.md)).

---

## 4. Método

O desenvolvimento seguiu protocolo **Spec-Driven TDD** dividido em 10 etapas incrementais documentadas por *Architecture Decision Records* ([`docs/adr/0001..0012`](adr/)):

1. **Arquitetura Limpa e Contratos Binários:** Separação rigorosa entre domínio puro (`SignBridge.Core`, sem dependências de I/O ou framework web), rigging/glTF (`SignBridge.Rigging3D`), ML/spotter (`SignBridge.ML`), NLP determinístico (`SignBridge.Nlp`) e camada de exposição (`SignBridge.Api` + SignalR `MessagePack`).
2. **Normalização Anatômica, Filtro One-Euro e Detecção Cinética:** [`AnatomicalNormalizer`](../src/SignBridge.Core/Geometry/AnatomicalNormalizer.cs) centraliza o corpo no ponto médio entre ombros e divide pela largura biacromial; [`OneEuroFilter3D`](../src/SignBridge.Core/Geometry/OneEuroFilter3D.cs) atenua ruído em repouso preservando resposta rápida durante gestos; [`KineticActionSpotter`](../src/SignBridge.ML/KineticActionSpotter.cs) delimita janelas por histerese de velocidade (`StartSpeedThreshold = 0.35`, `EndSpeedThreshold = 0.18`), extrai o vetor direcional (`DirectionalVerbAnalyzer`) e identifica pistas faciais ARKit 52 alinhadas em base 0.
3. **Pivô Semântico e Tradução Cross-Sign Zero-LLM:** A tabela relacional (`concept_nodes`, `sign_variants`, `fingerspelling_maps`, `false_cognates`) é mantida em memória via [`CachedSemanticPivotRepository`](../src/SignBridge.Core/Pivot/CachedSemanticPivotRepository.cs) (`FrozenDictionary`). Na Via 3, [`CrossSignTranslationService`](../src/SignBridge.Core/Pivot/CrossSignTranslationService.cs) resolve `ConceptId` → glosa/clipe destino (`LIBRAS ↔ ASL`) com fallback datilológico para nomes próprios/OOV sem invocar nenhum LLM.
4. **Pipeline 3D Validado e Inferência Zero-Alocação:** [`AvatarAnimationBuilder`](../src/SignBridge.Rigging3D/Export/AvatarAnimationBuilder.cs) gera clipes `SharpGLTF` com SLERP pelo menor arco e validação estrita (`ModelRoot.ReadGLB(..., ValidationMode.Strict)`). [`OnnxSignClassifier`](../src/SignBridge.ML/OnnxSignClassifier.cs) usa buffers fixados em memória (`GC.AllocateArray(..., pinned: true)`) e `OrtIoBinding` para eliminar alocações gerenciadas por inferência.
5. **Síntese em Duas Etapas e Fallback Determinístico:** Na Via 1 e Via 2, o cliente `IChatClient` (`OllamaSharp`, `Temperature = 0.1`, `Seed = 42`, saída JSON tipada) é acelerado por cache em memória e protegido por timeout com queda automática para regras sintáticas determinísticas.

---

## 5. Resultados Empíricos Verificados

Todos os resultados quantitativos abaixo foram coletados diretamente sobre a base de código integrada neste repositório (detalhes completos em [`docs/QUALIDADE.md`](QUALIDADE.md) e [`docs/ML_REPORT.md`](ML_REPORT.md)):

| Dimensão | Métrica / Cenário | Resultado Medido |
|---|---|---|
| **Confiabilidade Backend** | Build `Release` + xUnit + FluentAssertions + FsCheck | `0` avisos/erros · **`138/138` testes aprovados** |
| **Cobertura (`SignBridge.Core`)** | Coverlet XPlat (`Release`, excl. migrations na API) | **`96,30%` linhas (`1277/1326`) / `85,96%` branches** (`Rigging3D`: `91,15%`; `Nlp`: `87,06%`; `ML`: `83,75%`; `Api excl. mig`: `84,23%`) |
| **Conformidade glTF 2.0** | Khronos `gltf-validator` em todos os clipes autorais | **`66/66` clipes validados** (`40` conceitos + `26` letras `A–Z`, **`0` erros**) |
| **Inferência ONNX (`.NET`)** | `BenchmarkDotNet v0.15.8` (antes vs. depois do binding pinned) | **`21.288 B → 0 B` alocados/op** · média `455,1 μs → 377,5 μs` |
| **Carga no Hub `/hubs/room`** | `20` salas simultâneas (`40` clientes MessagePack, `100` envios + `20` relés) | **`100/100` entregas (`0` perdas)** · `p50 = 9,61 ms` · **`p95 = 112,75 ms`** · `max = 152,00 ms` |
| **Qualidade Frontend & E2E** | `eslint`, `prettier`, Jest CI & Playwright + Chromium | `0` erros lint · **`17/17` (`35/35`) Jest** · **`8/8` Playwright E2E** (`0` `pageErrors`) |
| **Acessibilidade (WCAG 2.2 AA)** | `@axe-core/playwright` (`wcag2a..22aa`) + teclado + reflow `390 px` | **`0` violações** em `/`, `/training` e `/room` após correções da Etapa 9 |
| **Perfis Headless Browser** | Desktop (`1280×720`) e Mobile (`390×844`) sob SwiftShader CPU | Desktop: `20,2 FPS` avatar, `e2eP95 = 149,4 ms` · Mobile: `26,1 FPS`, `e2eP95 = 247,1 ms` |
| **Privacidade LGPD** | `LgpdPrivacyAuditTests` (`/api/training/samples` e `/api/triage/evaluate`) | Bloqueio `400` sem consentimento e para mídia bruta; exclusão física + HTTP `404` |

---

## 6. Limitações Honestas e Riscos Assumidos

Em alinhamento estrito com os princípios de transparência científica deste projeto, assumem-se explicitamente cinco limitações abertas da versão atual (`v1.0.0`):

1. **Modelos ONNX iniciais (`bootstrap-synthetic`):** Os artefatos `libras.onnx` e `asl.onnx` validaram o pipeline completo de treinamento, separação por sinalizante e inferência zero-alocação sobre coordenadas sintéticas estruturadas, não substituindo ainda coleta em larga escala de vídeos reais anotados do MINDS-Libras / ASL Citizen ou sessões humanas em `/training`.
2. **Clipes 3D iniciais (`66` `.glb`):** Embora `100%` válidos pelo `gltf-validator` e anatomicamente limitados, seus keyframes iniciais são procedurais autorais para validação técnica, devendo ser substituídos progressivamente por capturas humanas reais registradas via `/training`. Em 2026-12-22, os de Libras deram lugar a 4.355 sinais animados por especialistas do LAViD-UFPB ([`docs/avatar-signs.md`](avatar-signs.md)); os de ASL continuam procedurais.
3. **Validação linguística e usabilidade humana (`PENDENTE_VALIDACAO`):** As `86` variantes lexicais, os `52` mapeamentos de datilologia e a tabela vazia de falsos cognatos aguardam execução presencial com revisores surdos e participantes de teste SUS — nenhum dado humano foi simulado no código ou nos relatórios ([`docs/validacao/`](validacao/)).
4. **FPS em GPU física versus Chromium headless (`SwiftShader`):** Em execução automatizada sem GPU física dedicada, o Worker MediaPipe utiliza delegate CPU (`5,6–7,1 FPS` de extração e `18,8–26,1 FPS` de renderização). A meta de `60 FPS` no avatar e `30 FPS` na captura permanece condicionada à execução em hardware com aceleração gráfica real.
5. **WebRTC em NAT corporativo estrito:** Embora a plataforma configure STUN/TURN parametrizável e degrade de modo seguro para legendas + avatar PiP quando ICE/TURN falha, a travessia P2P em redes de terceiros exige implantação dedicada de servidor `coturn` com credenciais válidas.

---

## 7. Trabalhos Futuros e Conclusão

Como evolução direta do trabalho após a defesa da banca, destacam-se: (i) condução presencial dos roteiros em [`docs/validacao/`](validacao/) com 1–2 revisores surdos e 3–5 usuários clínicos, promovendo variantes aprovadas de `PENDENTE_VALIDACAO` para `VALIDADO` com citações SignBank/Corpus Libras UFSC; (ii) re-treinamento periódico dos classificadores ONNX a partir de amostras capturadas via `/training`; (iii) ampliação do catálogo além dos `40` conceitos MVP para domínios especializados de pronto atendimento e telemedicina; e (iv) ativação opcional de inferência cliente em `onnxruntime-web` para aliviar a banda em conexões móveis instáveis.

Conclui-se que a combinação de arquitetura limpa em `.NET 10`, contratos binários `MessagePack`, computação geométrica testada por propriedade e visualização WebGL/MediaPipe em navegador viabiliza uma plataforma assistiva bilíngue responsiva, extensível e alinhada desde a concepção à acessibilidade WCAG 2.2 AA, à ética clínica e à proteção de dados biométricos.

---

## 8. Referências Técnicas e Acervos Documentados

- Brasil. **Lei Geral de Proteção de Dados Pessoais (LGPD)** — Lei nº 13.709, de 14 de agosto de 2018.
- Khronos Group. **glTF 2.0 Specification & Khronos glTF Validator** (`gltf-validator@2.0.0-dev.3.10`).
- Google AI Edge / MediaPipe. **MediaPipe Holistic Landmarker & ARKit 52 Blendshape Standard**.
- Rezende, P. L. F. et al. **SignBank / Corpus Libras UFSC** — Banco lexical e referenciação acadêmica de LIBRAS.
- **MINDS-Libras Dataset** (Zenodo record 2667329, licença CC BY 4.0) e **ASL Citizen** (licença CC BY 4.0).
- TalkingHead / met4citizen. **Avatar base `brunette-t.glb`** (licença CC BY-NC 4.0 — [ADR 0004](adr/0004-avatar-selection-and-licensing.md)).
- LAViD-UFPB. **Dicionário de sinais do VLibras** (`vlibras-dictionary-sources`, licença GPL-3.0), via PM-Monte, `libras-livre-sinais` — [`docs/avatar-signs.md`](avatar-signs.md).
- W3C. **Web Content Accessibility Guidelines (WCAG) 2.2** (nível AA) e motor **Deque `axe-core`**.
- Brooke, J. (1996). **SUS: A 'quick and dirty' usability scale**.
- Registros internos de arquitetura e qualidade: [`docs/adr/0001..0012`](adr/), [`docs/ML_REPORT.md`](ML_REPORT.md), [`docs/QUALIDADE.md`](QUALIDADE.md) e [`docs/PENDENTE_VALIDACAO.md`](PENDENTE_VALIDACAO.md).

