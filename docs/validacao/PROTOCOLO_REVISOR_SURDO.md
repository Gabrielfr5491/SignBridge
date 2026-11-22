# Protocolo de Validação Linguística com Pessoa Surda — SignBridge 3D

Este roteiro estrutura as sessões presenciais ou remotas com **1 a 2 pessoas surdas** (usuárias fluentes de LIBRAS e/ou ASL, preferencialmente intérpretes/instrutores surdos), com foco no levantamento empírico de correções para fechar os itens marcados como `PENDENTE_VALIDACAO` em [`docs/PENDENTE_VALIDACAO.md`](../PENDENTE_VALIDACAO.md).

> [!IMPORTANT]
> Todos os registros abaixo devem ser preenchidos **somente após sessão real com participantes humanos** que assinaram o Termo de Consentimento Livre e Esclarecido (LGPD). Nenhuma nota ou alteração deve ser inventada.

---

## 1. Preparação da Sessão

- **Ambiente:** SignBridge 3D em GPU física + câmera 30 FPS (`/` Tradutor, `/training` Estúdio/Tutor e `/room` Sala Bilíngue).
- **Duração estimada:** 45–60 minutos por participante.
- **Privacidade:** Vídeo bruto não é armazenado pela plataforma; caso o encontro seja gravado externamente para pesquisa acadêmica, requer consentimento adicional específico.

## 2. Roteiro de Inspeção por Eixo

### Eixo A — Vocabulário Base (`40` Conceitos) e Regionalismos (`LIBRAS-BA`, `LIBRAS-SP`)
Para cada bloco temático de [`PENDENTE_VALIDACAO.md`](../PENDENTE_VALIDACAO.md) (`Cumprimentos`, `Saúde/Triagem`, `Verbos Direcionais`, `MINDS-Libras`), avaliar no clipe 3D do avatar:
1. O sinal reproduzido é reconhecível no conceito pretendido? (`[ ] Sim` `[ ] Com esforço` `[ ] Não`)
2. A glosa e o sinal correspondem ao uso regional esperado (`LIBRAS-BR`, `LIBRAS-BA`, `LIBRAS-SP`, `ASL-US`)?
3. Há marcação facial/não-manual ausente ou inadequada?
4. Caso contrário, gravar a execução de referência em **`/training`** (3 s, landmarks-only) com consentimento explícito.

### Eixo B — Alfabeto Datilológico (`A–Z`) e Falsos Cognatos (`LIBRAS ↔ ASL`)
1. Testar sequência soletrada em datilologia (`"GABRIEL"`, `"BRASIL"`) via Via 2 em `/` (`A–Z`, 52 mapeamentos `LIBRAS->ASL` / `ASL->LIBRAS`).
2. Confirmar transição e clareza articular de configurações parecidas (`M/N`, `F/T`, `E/S`, `G/Q`).
3. Validar tabela `false_cognates` (atualmente vazia por rigor científico): listar pares verificados presencialmente e só então promover o registro em banco com citação SignBank/Corpus Libras UFSC.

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

| ID | Achado do Revisor Surdo | Artefato Afetado | Correção Aplicada / Clipe Regravado em `/training` | Reavaliado? |
|---|---|---|---|---|
| `RS-01` | *A preencher após sessão* | — | — | `[ ]` |

