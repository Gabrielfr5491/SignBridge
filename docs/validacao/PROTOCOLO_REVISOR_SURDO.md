# Protocolo de Validação Linguística com Pessoa Surda — SignBridge 3D

Este roteiro estrutura as sessões presenciais ou remotas com **1 a 2 pessoas surdas** (usuárias fluentes de LIBRAS e/ou ASL, preferencialmente intérpretes/instrutores surdos), com foco no levantamento empírico de correções para fechar os itens marcados como `PENDENTE_VALIDACAO` em [`docs/PENDENTE_VALIDACAO.md`](../PENDENTE_VALIDACAO.md).

> [!IMPORTANT]
> Todos os registros abaixo devem ser preenchidos **somente após sessão real com participantes humanos** que assinaram o Termo de Consentimento Livre e Esclarecido (LGPD). Nenhuma nota ou alteração deve ser inventada.

---

## 1. Preparação da Sessão

- **Ambiente:** SignBridge 3D em GPU física + câmera 30 FPS (`/` Tradutor, `/training` Tutor, `/gravar` Gravar sinais e `/room` Sala Bilíngue).
- **Duração estimada:** 45–60 minutos por participante.
- **Privacidade:** Vídeo bruto não é armazenado pela plataforma; caso o encontro seja gravado externamente para pesquisa acadêmica, requer consentimento adicional específico.

## 2. Roteiro de Inspeção por Eixo

### Eixo A — Vocabulário Base (`40` Conceitos), Frases Completas e Regionalismos (`LIBRAS-BA`, `LIBRAS-SP`)
Para cada bloco temático de [`PENDENTE_VALIDACAO.md`](../PENDENTE_VALIDACAO.md) (`Cumprimentos`, `Saúde/Triagem`, `Verbos Direcionais`, `MINDS-Libras`) e para o catálogo inicial de **24 frases completas de baixo risco** (`Cumprimentos`, `Pedir informação`, `Campus` — ver [`PhraseValidationCatalog.cs`](../../src/SignBridge.Nlp/PhraseValidationCatalog.cs)), avaliar tanto nos vídeos 2D revisados quanto no avatar de sinais:
1. **Teste cego de compreensão sem revelar o português original:** apresentar primeiro a sinalização (vídeo 2D revisado ou avatar) para pessoas surdas fluentes **sem mostrar o texto em português** e registrar literalmente o que compreenderam, comparando depois com a intenção original.
2. **Pares mínimos de sentido e ordem gramatical:** testar explicitamente pares como *"Quero água"* vs *"Não quero água"*, perguntas (*"Onde fica o banheiro?"*), palavras ambíguas (*"Vou ao banco"* — financeiro vs assento), números/horários (*"A reunião é às 14h"* vs *"às 15h"*) e troca de papéis em 3ª pessoa (*"Minha irmã ajuda meu irmão"* vs *"Meu irmão ajuda minha irmã"*).
3. **Expressões faciais, movimento e transições:** revisar não só a configuração final da mão, mas também marcação facial/não-manual (sobrancelhas, negação com a cabeça), trajetória de movimento e coarticulação nas transições entre sinais.
4. **Piloto regional `LIBRAS-BA`:** validar regionalismos com pessoas surdas da Bahia aceitando **mais de uma forma revisada** quando aplicável; registrar a procedência de cada variação antes de exigir convergência no Tutor.
5. Caso o sinal precise de ajuste, gravar a execução de referência em **`/gravar`** (apenas pontos de articulação / landmarks; o sinal precisa estar aberto na lista) com consentimento explícito para gravação de contribuição (separado do uso transitório em tempo real na tradução).

### Eixo B — ASL como Língua Independente (Orientação WFD & WASLI)
Seguindo a declaração conjunta da **World Federation of the Deaf (WFD)** e da **World Association of Sign Languages Interpreters (WASLI)** sobre avatares de sinalização ([WFD/WASLI Issue Statement on Signing Avatars](https://wfdeaf.org/wfd-wasli-issue-statement-signing-avatars/)):
1. **Tratar ASL como outra língua:** ASL não é tratada como substituição palavra-por-palavra de LIBRAS; possui estrutura frasal própria (`WH-final`, ordem `SVO`/`OV` específica), material de referência próprio e trilha separada de revisão por sinalizantes fluentes de ASL (`ASL-US`).
2. **Alfabeto Datilológico (`A–Z`) e Falsos Cognatos (`LIBRAS ↔ ASL`):** testar sequências soletradas (`"GABRIEL"`, `"BRASIL"`), confirmar clareza em `M/N`, `F/T`, `E/S`, `G/Q`, e manter a tabela `false_cognates` sem promoção automática até confirmação empírica em sessão presencial com citação SignBank/Corpus Libras UFSC.
3. **Fallback obrigatório:** enquanto o avatar 3D ou determinado par/frase não tiver revisão linguística validada, o sistema exibe o vídeo 2D revisado quando disponível ou informa explicitamente *"Ainda não temos esta frase em Libras"* — nunca apresentando glosa textual isolada como sinalização equivalente.

### Eixo C — Clareza do Avatar 3D, PiP e Expressões Faciais ARKit 52
1. Avaliar legibilidade das mãos, velocidade de crossfade (`0,22 s`) e proporcionalidade anatômica de `brunette-t.glb`.
2. Avaliar legibilidade do modo Picture-in-Picture (`280 px`) em `/room`.
3. Verificar se expressões de **pergunta** (`QUESTION_RAISED_BROWS`), **negação** e **dor** auxiliam a compreensão clínica em triagem.

---

## 3. Ficha de Registro da Sessão (Modelo em Branco)

| Sessão | Perfil do(a) Revisor(a) (anonimizado) | Data | Conceitos / Letras Avaliados | Status | Principais Achados |
|---|---|---|---|---|---|
| Sessão 1 | *Preencher após realização* | `YYYY-MM-DD` | — | Aguardando execução humana | — |
| Sessão 2 | *Preencher após realização* | `YYYY-MM-DD` | — | Aguardando execução humana | — |

## 4. Registro Obrigatório de Correções Pós-Validação

| ID | Achado do Revisor Surdo | Artefato Afetado | Correção Aplicada / Sinal Regravado em `/gravar` | Reavaliado? |
|---|---|---|---|---|
| `RS-01` | *A preencher após sessão* | — | — | `[ ]` |

