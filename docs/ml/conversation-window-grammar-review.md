# Revisão de janelas de conversa e pistas gramaticais

A Via 1 envia uma hipótese cumulativa por janela de silêncio, com `sequenceId` crescente e `tokenCount` do conjunto reconhecido. A interface anterior tratava cada hipótese final como trecho independente, gerando duplicações. Agora a chave da janela é o primeiro sequenceId (= sequenceId - tokenCount + 1) na sessão. Hipóteses novas da mesma janela substituem as anteriores; janelas distintas ficam acumuladas para revisão. Resultados fora de ordem ou duplicados são ignorados. Uma janela com token incerto não retorna a confiável só porque um token posterior foi reconhecido.

Confirmação/limpeza explicitas iniciam uma nova sessão de reconhecimento, sem reiniciar câmera. O servidor reseta spotter, filtros, tokens e avisos por sessão, preserva contador de sequência da conexão e rejeita as 16 últimas sessões aposentadas. Edições manuais não são sobrescritas: uma janela cumulativa que sobrepõe a edição exige ação explícita de substituição, não adição automática.

Pistas faciais da câmera são heurísticas e **não** confirmações linguísticas. Quando a pista sugere uma pergunta/negação não confirmada, ou não há palavra interrogativa, o sintetizador retorna revisão necessária em vez de afirmar outro significado. O frontend não oferece esse resultado como tradução; a pessoa pode corrigir/digitar. O caso lexical de NÃO/NO é restrito a construções simples e não inventa escopo para orações longas.

## Verificação
Build Angular, lint, formatação e testes locais (108 testes antes do teste adicional de revisão, 7 testes do painel após a inclusão). Playwright simula backend e câmera no navegador real e verifica snapshots cumulativos, turno e descarte de sessão antiga. Testes .NET no GitHub devem passar antes de promoção. Não altera pesos ONNX nem promete interpretação facial, tradução natural, clínica ou avatar fluente.
