# Roteiro de Teste de Usabilidade e Escala SUS — SignBridge 3D (3 a 5 Participantes)

Este protocolo orienta a avaliação empírica de usabilidade com **3 a 5 participantes** reais (mistos entre sinalizantes e ouvintes em cenário clínico simulado), utilizando a escala **SUS (System Usability Scale, 0–100)** e medição de taxa de conclusão e tempo por tarefa.

> [!IMPORTANT]
> Nenhuma resposta SUS ou conclusão de tarefa pode ser simulada ou inferida sem execução real com usuários. Preencher as tabelas abaixo somente após condução real das sessões.

---

## 1. Consentimento Livre e Esclarecido (LGPD)

Antes de iniciar qualquer tarefa:
1. Informar o escopo acadêmico (TCC SignBridge 3D), ausência de vínculo diagnóstico médico e direito de revogação imediata (em `/gravar`, a própria pessoa apaga tudo o que gravou).
2. Assinatura física ou digital do participante autorizando apenas uso estatístico anonimizado das métricas de tempo, sucesso e questionário SUS.

## 2. Roteiro de 5 Tarefas Práticas

| # | Módulo / Rota | Tarefa para o Participante | Critério Objetivo de Sucesso |
|---|---|---|---|
| **T1** | `/` (Via 2) | Digitar `"quero água Gabriel"` (ou ditar por voz) e selecionar `LIBRAS-BR` → `ASL-US` | Sequência completa executada no avatar 3D sem erro |
| **T2** | `/` (Via 1) | Executar sinal `AJUDAR` diante da câmera em direção ao interlocutor | Glosa provisória exibida e frase final falada/legendada |
| **T3** | `/gravar` e `/training` (Tutor) | Aceitar a autorização, gravar um item em `/gravar` e corrigir dedo indicador no Tutor até faixa Verde | Gravação salva, indicador na faixa Verde e exclusão confirmada após o teste |
| **T4** | `/room` (Via 3) | Ingressar na mesma sala com outro participante em `ASL-US` e trocar um sinal bilíngue | Avatar PiP e legenda traduzida visíveis na aba/dispositivo destino |
| **T5** | `/room` (Triagem Médica) | Habilitar consentimento, identificar aviso não-diagnóstico e confirmar alerta de triagem | Usuário localiza disclaimer e executa confirmação com o paciente |

---

## 3. Questionário SUS (System Usability Scale — 1 a 5 por item)

Aplicar os 10 itens clássicos de Brooke (1996) em Português (`1 = Discordo totalmente` a `5 = Concordo totalmente`) ao final das 5 tarefas:
- Cálculo oficial por participante: \(\text{SUS} = 2,5 \times \left[ \sum_{i \in \{1,3,5,7,9\}} (r_i - 1) + \sum_{j \in \{2,4,6,8,10\}} (5 - r_j) \right]\).
- Critério de referência do projeto: média global SUS \(\ge 75,0\) após ajustes das iterações de interface.

## 4. Tabela de Registro (Modelo em Branco)

| Participante | Perfil (Ouvinte / Surdo / Saúde) | T1 | T2 | T3 | T4 | T5 | Escore SUS (0–100) | Observações Críticas |
|---|---|---|---|---|---|---|---|---|
| `P01` | *Aguardando sessão* | — | — | — | — | — | — | — |
| `P02` | *Aguardando sessão* | — | — | — | — | — | — | — |
| `P03` | *Aguardando sessão* | — | — | — | — | — | — | — |

## 5. Melhorias Aplicadas Pós-Usabilidade

| ID | Problema Observado | Gravidade (1–3) | Ajuste Realizado no SignBridge 3D |
|---|---|---|---|
| `US-01` | *A preencher após condução real* | — | — |

