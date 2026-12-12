# SignBridge · checklist de entrega da edição 3

Esta revisão mantém a identidade visual atual. A validação descrita aqui é de
software e produto, não de tradução contínua ou de fluência em Libras.

| Fluxo | Trabalho implementado | Limites a verificar |
| --- | --- | --- |
| Home e exemplos | Exemplo local com reprodução, pausa, repetição, redução de velocidade e legendas; acesso direto à prática do sinal correspondente. | Os clipes existentes são material ilustrativo; não houve nova revisão linguística ou gravação. |
| Tradutor | As respostas atrasadas não substituem a solicitação atual; ocultação e pausa do palco no modo câmera; rascunho preservado; cobertura e alternativa sem avatar; exemplos simulados identificados. | A câmera não valida uma frase completa. Cobertura varia por língua, direção e material disponível. |
| Conversa no mesmo dispositivo | Turnos, frases de apoio em português, confirmação manual, leitura opcional e apresentação/cópia/correção de uma mensagem. | Conversa desta sessão, sem sincronizar pelo modo local. Uma correção não reproduz áudio automaticamente. |
| Tutor | Busca, referência por variante, postura perto da tentativa, progresso local apagável e prática sem envio das imagens ou pontos ao serviço de avaliação. | Não valida trajetória, expressão, ASL ou variantes sem referência; os clipes do piloto não são certificação. |
| Contribuição | Fluxo separado, captura voluntária, descarte ou envio explícito e exclusão com confirmação. | Apenas a contribuição captura pontos para envio. A exclusão não recolhe cópias que terceiros já tenham obtido de um link. |
| Sala | Prévia local, convite por código, entrada sem vídeo, ativação explícita de vídeo, legendas separadas e chat com recuperação do rascunho. | Verificar vídeo e reconexão em dois dispositivos físicos antes de lançar. |
| Navegação e diagnóstico | Link de salto na própria rota, navegação e abas por teclado, resumo conferível sem frases ou identificadores de sala. | Scanner automático não substitui leitor de tela manual. |

## Testes locais sem dados pessoais

- No Chromium, use os testes em `frontend/e2e/edition3-public-flows.spec.ts`
  para comparar 320, 390 e 768 px, fluxo por teclado, troca para câmera,
  conversa sem câmera e axe. Para a conversa em Sala entre sessões locais,
  forneça uma API de teste isolada em `E2E_API_URL`.
- `frontend/e2e/training-studio-tutor.spec.ts` verifica links de prática,
  opção sem referência e contribuição com API interceptada. Não usa
  gravações de pessoas. `frontend/e2e/feature-guides.spec.ts` verifica os
  guias de interface.
- Os testes unitários do Tradutor cobrem respostas em ordem inversa e erro
  atrasado. Os de captura e Sala cobrem descartar trilhas de permissões
  tardias; isso não representa uma confirmação com webcam física.
- Na última etapa, repita manualmente T01 a T12 do PDF com zoom de 200%,
  leitor de tela, limitações de rede e câmeras/dispositivos físicos.
  O [roteiro de usabilidade](ROTEIRO_USABILIDADE_SUS.md) e o
  [protocolo de revisão linguística](PROTOCOLO_REVISOR_SURDO.md)
  continuam sendo parte do aceite. Não convide participantes ou colete dados
  sem combinar escopo e consentimento.

## Ainda não liberado como funcionalidade final

Não foram criados por inferência exemplos de Libras/ASL revisados, guias
instrucionais em Libras, múltiplas perspectivas ou percursos cuja frase
final dependa desses clipes. Não foram adicionados coleta de telemetria com
conversas nem um serviço de envio de relatos. Para avaliar o próximo modelo,
separe acertos de sinais isolados, falsas ativações em conversa/repouso,
latência da câmera e tradução de frases.

Verifique página, arquivo de mídia e API separadamente antes da publicação;
um build saudável da Vercel não comprova API ou câmera em funcionamento.
Não troque o artefato do modelo ativo junto com a publicação de interface.
