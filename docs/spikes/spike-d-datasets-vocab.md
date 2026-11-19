# Spike D — Inventário de Datasets, Licenças e Vocabulário Fechado do MVP

- **Data:** 2026-11-19
- **Branch:** `chore/etapa-0-spikes`
- **Veredito:** **`SEGUE COM PLANO B PREVISTO`** (combinar MINDS-Libras + ASL Citizen + gravações próprias no estúdio `/training`; classificador por similaridade geométrica e redução de vocabulário como Plano B se acurácia < 70% em pessoa não vista na Etapa 6).

---

## 1. Inventário de Datasets e Fontes (Verificado ao vivo em 2026-11-19)

| Fonte | Língua | Conteúdo / Volume | Licença | Status do Link (2026-11-19) | Uso no SignBridge 3D |
|---|---|---|---|---|---|
| **MINDS-Libras** ([Zenodo 2667329](https://zenodo.org/records/2667329)) | LIBRAS | 20 sinais × 12 sinalizadores × 5 reps, MP4 1080p@30fps, 64,8 GB | **CC BY 4.0** | **LIVE** | Base pública principal de LIBRAS para treino/validação com split por pessoa (`Sinalizador01..12`) |
| **MALTA-LIBRAS** ([GitHub](https://github.com/MALTA-Lab/islr_libras) / [HuggingFace](https://huggingface.co/datasets/MALTA-Lab/MALTA_LIBRAS)) | LIBRAS | Scripts PyTorch + tensores pré-processados (incluindo subset MINDS) | **MIT** (código/tensores; vídeos de terceiros têm termos variados) | **LIVE** | Referência de pipeline e interseção de glossário; não redistribuir vídeos raspados |
| **LIBRAS-UFOP** (UFOP) | LIBRAS | 56 sinais em 4 categorias de pares mínimos (RGB-D + esqueleto Kinect) | Uso acadêmico sob solicitação aos autores | **Sob solicitação** | Opcional para avaliação de pares mínimos se obtido a tempo |
| **SignBank UFSC** ([signbank.libras.ufsc.br](https://signbank.libras.ufsc.br/pt)) | LIBRAS | Dicionário linguístico e variantes regionais por UF | Uso acadêmico / referência linguística | **LIVE** | Fonte de citação linguística para validar glosas e regionalismos |
| **Corpus Libras UFSC** ([corpuslibras.ufsc.br](https://corpuslibras.ufsc.br/)) | LIBRAS | Produções transcritas com variações linguísticas e culturais | Pesquisa acadêmica aberta | **LIVE** | Referência linguística para revisão humana |
| **INES V2 / V3** ([acessibilidadebrasil.org.br](https://www.acessibilidadebrasil.org.br/libras_3/)) | LIBRAS | Dicionário histórico INES | Restrito / site legado | **INDISPONÍVEL** (falha de conexão) | **Descartado** como dependência de pipeline |
| **V-LIBRASIL UFPE** ([libras.cin.ufpe.br](https://libras.cin.ufpe.br/)) | LIBRAS | Dicionário em vídeo UFPE | Uso acadêmico | **INDISPONÍVEL** (HTTP 502) | **Descartado** como dependência de pipeline |
| **ASL Citizen** ([Microsoft Research](https://www.microsoft.com/en-us/research/project/asl-citizen/)) | ASL | ~84.000 vídeos, 2.731 sinais, 52 sinalizadores surdos/DA (IRB + consentimento) | **Microsoft Research Non-Commercial Research License** (proíbe redistribuição e uso comercial) | **LIVE** (download direto `ASL_Citizen.zip`) | Base ASL para `asl.onnx` (V1/V2) em pesquisa acadêmica; nunca redistribuir vídeos brutos |
| **WLASL** ([GitHub dxli94/WLASL](https://github.com/dxli94/WLASL)) | ASL | 2.000 glosas (JSON + scripts; muitas URLs originais expiradas no YouTube) | **C-UDA-1.0** (uso computacional não comercial) | **LIVE** (repo; vídeos faltantes via formulário) | Reserva secundária; priorizar ASL Citizen pela completude e consentimento IRB |
| **Gravações próprias (`/training`)** | LIBRAS-BR / LIBRAS-BA / LIBRAS-SP / ASL-US | Somente landmarks 3D normalizados (sem vídeo bruto, LGPD) | Consentimento explícito próprio do usuário | **Garantido** | **Base garantida** para os 40 conceitos do MVP, verbos direcionais, regionalismos e datilologia |

### Rótulos verificados literalmente no MINDS-Libras (Zenodo 2667329)

Os 20 rótulos textuais originais presentes na descrição oficial do repositório Zenodo 2667329 são:
`Acontecer`, `Aluno`, `Amarelo`, `América`, `Aproveitar`, `Bala`, `Banco`, `Banheiro`, `Barulho`, `Cinco`, `Conhecer`, `Espelho`, `Esquina`, `Filho`, `Maçã`, `Medo`, `Ruim`, `Sapo`, `Vacina`, `Vontade`.

---

## 2. Vocabulário Fechado do MVP — 40 Conceitos Universais (`ConceptId`)

Conforme o **Princípio #4 do Prompt Mestre**, **nenhuma glosa linguística, regionalismo ou falso cognato de datilologia foi inventado nesta etapa**. Todos os campos linguísticos entram com status explícito **`PENDENTE_VALIDACAO`** até citação verificável no SignBank/Corpus Libras UFSC e validação por pessoa surda usuária de LIBRAS na Etapa 4 / Etapa 9.

### 2.1 Saudações e Cortesia (6)

| `ConceptId` | Rótulo Semântico (PT-BR) | Rótulo Semântico (EN-US) | Verbo Direcional? | Fonte Dataset / Origem | Status Linguístico |
|---|---|---|---|---|---|
| `GREETING_HELLO` | Olá / Oi | Hello / Hi | Não | `/training` + SignBank | `PENDENTE_VALIDACAO` |
| `COURTESY_THANK_YOU` | Obrigado(a) | Thank you | Não | `/training` + ASL Citizen | `PENDENTE_VALIDACAO` |
| `COURTESY_PLEASE` | Por favor | Please | Não | `/training` + ASL Citizen | `PENDENTE_VALIDACAO` |
| `COURTESY_SORRY` | Desculpa | Sorry | Não | `/training` + ASL Citizen | `PENDENTE_VALIDACAO` |
| `RESPONSE_YES` | Sim | Yes | Não | `/training` + ASL Citizen | `PENDENTE_VALIDACAO` |
| `RESPONSE_NO` | Não | No | Não | `/training` + ASL Citizen | `PENDENTE_VALIDACAO` |

### 2.2 Pronomes e Núcleo Frasal / Roteiro da Banca (7)

| `ConceptId` | Rótulo Semântico (PT-BR) | Rótulo Semântico (EN-US) | Verbo Direcional? | Fonte Dataset / Origem | Status Linguístico |
|---|---|---|---|---|---|
| `PRONOUN_I` | Eu | I / Me | Não | `/training` + SignBank | `PENDENTE_VALIDACAO` |
| `PRONOUN_YOU` | Você | You | Não | `/training` + SignBank | `PENDENTE_VALIDACAO` |
| `VERB_WANT` | Querer | Want | Não | `/training` + ASL Citizen | `PENDENTE_VALIDACAO` |
| `NOUN_WATER` | Água | Water | Não | `/training` + ASL Citizen | `PENDENTE_VALIDACAO` |
| `VERB_NEED` | Precisar | Need | Não | `/training` + ASL Citizen | `PENDENTE_VALIDACAO` |
| `VERB_UNDERSTAND` | Entender | Understand | Não | `/training` + ASL Citizen | `PENDENTE_VALIDACAO` |
| `VERB_WAIT` | Esperar | Wait | Não | `/training` + ASL Citizen | `PENDENTE_VALIDACAO` |

> O par `VERB_WANT` + `NOUN_WATER` sustenta diretamente o critério de aceite da Etapa 5 e do roteiro da banca (`"quero água"`).

### 2.3 Verbos Direcionais (4)

| `ConceptId` | Rótulo Semântico (PT-BR) | Rótulo Semântico (EN-US) | Verbo Direcional? | Fonte Dataset / Origem | Status Linguístico |
|---|---|---|---|---|---|
| `VERB_HELP` | Ajudar | Help | **Sim** (`1S_TO_2S`, `2S_TO_1S`) | `/training` + ASL Citizen | `PENDENTE_VALIDACAO` |
| `VERB_GIVE` | Dar | Give | **Sim** | `/training` + ASL Citizen | `PENDENTE_VALIDACAO` |
| `VERB_ASK` | Perguntar | Ask | **Sim** | `/training` + ASL Citizen | `PENDENTE_VALIDACAO` |
| `VERB_TELL` | Avisar / Dizer | Tell | **Sim** | `/training` + ASL Citizen | `PENDENTE_VALIDACAO` |

> `VERB_HELP` com vetor direcional `1S_TO_2S` / `2S_TO_1S` sustenta o exemplo guiado da Etapa 6 (`"Eu te ajudo"` / `"Você me ajuda"`) e o item 4 do roteiro da banca.

### 2.4 Apoio à Triagem Médica (10)

| `ConceptId` | Rótulo Semântico (PT-BR) | Rótulo Semântico (EN-US) | Verbo Direcional? | Fonte Dataset / Origem | Status Linguístico |
|---|---|---|---|---|---|
| `SYMPTOM_PAIN` | Dor | Pain | Não | `/training` + ASL Citizen | `PENDENTE_VALIDACAO` |
| `NOUN_HEAD` | Cabeça | Head | Não | `/training` + região colisão | `PENDENTE_VALIDACAO` |
| `NOUN_CHEST` | Tórax / Peito | Chest | Não | `/training` + região colisão | `PENDENTE_VALIDACAO` |
| `NOUN_STOMACH` | Abdômen / Barriga | Stomach | Não | `/training` + região colisão | `PENDENTE_VALIDACAO` |
| `NOUN_DOCTOR` | Médico(a) | Doctor | Não | `/training` + ASL Citizen | `PENDENTE_VALIDACAO` |
| `NOUN_HOSPITAL` | Hospital | Hospital | Não | `/training` + ASL Citizen | `PENDENTE_VALIDACAO` |
| `NOUN_MEDICINE` | Remédio | Medicine | Não | `/training` + ASL Citizen | `PENDENTE_VALIDACAO` |
| `URGENCY_EMERGENCY` | Emergência | Emergency | Não | `/training` + ASL Citizen | `PENDENTE_VALIDACAO` |
| `STATUS_BETTER` | Melhor | Better | Não | `/training` + ASL Citizen | `PENDENTE_VALIDACAO` |
| `STATUS_WORSE` | Pior | Worse | Não | `/training` + ASL Citizen | `PENDENTE_VALIDACAO` |

### 2.5 Interseção Direta com MINDS-Libras (10)

Estes 10 conceitos aproveitam gravações reais multi-sinalizador (12 pessoas × 5 repetições) do dataset público **MINDS-Libras** (CC BY 4.0) para validação e benchmark em pessoa não vista na Etapa 6:

| `ConceptId` | Rótulo Dataset MINDS-Libras (verbatim) | Rótulo Semântico (EN-US) | Fonte Dataset | Status Linguístico |
|---|---|---|---|---|
| `NOUN_BATHROOM` | `Banheiro` | Bathroom | MINDS-Libras (CC BY 4.0) | `PENDENTE_VALIDACAO` (glosa/ASL) |
| `NOUN_FEAR` | `Medo` | Fear | MINDS-Libras (CC BY 4.0) | `PENDENTE_VALIDACAO` |
| `ADJ_BAD` | `Ruim` | Bad | MINDS-Libras (CC BY 4.0) | `PENDENTE_VALIDACAO` |
| `NOUN_VACCINE` | `Vacina` | Vaccine | MINDS-Libras (CC BY 4.0) | `PENDENTE_VALIDACAO` |
| `NOUN_WILL` | `Vontade` | Will / Desire | MINDS-Libras (CC BY 4.0) | `PENDENTE_VALIDACAO` |
| `NOUN_STUDENT` | `Aluno` | Student | MINDS-Libras (CC BY 4.0) | `PENDENTE_VALIDACAO` |
| `VERB_KNOW` | `Conhecer` | Know | MINDS-Libras (CC BY 4.0) | `PENDENTE_VALIDACAO` |
| `NOUN_APPLE` | `Maçã` | Apple | MINDS-Libras (CC BY 4.0) | `PENDENTE_VALIDACAO` |
| `NUM_FIVE` | `Cinco` | Five | MINDS-Libras (CC BY 4.0) | `PENDENTE_VALIDACAO` |
| `NOUN_NOISE` | `Barulho` | Noise | MINDS-Libras (CC BY 4.0) | `PENDENTE_VALIDACAO` |

### 2.6 Conceitos Cotidianos / Candidatos a Regionalismos `LIBRAS-BA` / `LIBRAS-SP` (3)

| `ConceptId` | Rótulo Semântico (PT-BR) | Rótulo Semântico (EN-US) | Origem | Status Linguístico |
|---|---|---|---|---|
| `NOUN_HOME` | Casa | Home | `/training` + SignBank | `PENDENTE_VALIDACAO` |
| `NOUN_FAMILY` | Família | Family | `/training` + SignBank | `PENDENTE_VALIDACAO` |
| `NOUN_WORK` | Trabalho | Work | `/training` + SignBank | `PENDENTE_VALIDACAO` |

**Total fechado:** `6 + 7 + 4 + 10 + 10 + 3 = 40` conceitos universais (`ConceptId`).

---

## 3. Política de Datilologia e Falsos Cognatos

- **Alfabetos manuais (`A–Z`, LIBRAS e ASL) e tabela de falsos cognatos** não são preenchidos de memória na Etapa 0.
- Todos os pares de letras `FingerspellingMap` e a tabela de falsos cognatos entram na Etapa 4 com citação bibliográfica verificada (ex.: dicionário/manual linguístico publicado e SignBank UFSC) + revisão de pessoa surda, permanecendo como `PENDENTE_VALIDACAO` enquanto não validados e excluídos da demonstração final se não revisados.
