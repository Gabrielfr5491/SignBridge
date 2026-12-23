# Pistas gramaticais em frases: preservação e investigação facial

## Diagnóstico real

Chamadas ao endpoint oficial `/api/translate/gloss-to-sentence` em 21/12/2026:
- QUERER + ÁGUA, sem pista: "Eu quero água."
- Mesmas glosas, `NEGATION_HEAD_SHAKE` no predicado: ainda "Eu quero água." (omissão da pista).
- `QUESTION_RAISED_BROWS`: "Eu quero água?"
- BANHEIRO + `WH_QUESTION`: "Preciso ir ao banheiro?" (a pista não permite deduzir onde, quem ou quando).

O detector atual usa picos de coeficientes faciais, não mede diretamente um movimento negativo da cabeça; rotular franzimento das sobrancelhas/boca como `NEGATION_HEAD_SHAKE` não fornece prova linguística da negação.

## Candidato conservador

- `facialExpressionConfirmed` é falso por padrão. Nenhum frame/chute do classificador configura o campo. Somente um consumidor que obteve confirmação linguística explícita pode enviá-lo.
- Uma negação lexical explícita no início de uma cláusula curta e conhecida confirma o escopo; uma negação exclusivamente facial requer confirmação explícita **e** predicado suportado. Uma glosa NÃO isolada continua sendo NÃO.
- Uma negação no final da cláusula exige confirmação explícita do predicado antes de reordenar. Negação com mais cláusulas, marcador de pergunta combinado, SIM+NÃO, escopo direcional ou vocabulário fora do subconjunto retorna revisão, não afirmação.
- Pergunta sim/não por expressão requer confirmação explícita. Uma expressão WH não identifica o interrogativo lexical e retorna revisão. Não há regra que invente "onde".
- A revisão é sinalizada por `requiresReview: true`, `reviewReason` e frase vazia, engine `REVIEW_REQUIRED`; live SignalR usa `refinedSentence:null`, `isLowConfidence:true`. O rascunho e as glosas podem ser revisados manualmente.
- Pistas gramaticais seguem o caminho determinístico restrito, não o LLM. O cache distingue confirmação e conteúdo lexical para não reaproveitar a inferência de uma observação não confirmada.

O candidato não valida sinais reais, não treina um classificador facial de produção e não deve ser apresentado como compreensão natural de Libras.

## Evidência de treino facial exploratório

Base pública UCI *Grammatical Facial Expressions*, Freitas, Barbosa & Peres (2014), [DOI 10.24432/C59S3R](https://doi.org/10.24432/C59S3R), CC BY 4.0. A avaliação reutiliza as duas pessoas das avaliações anteriores, cada uma completamente fora do treino na sua dobra. São 18 gravações de 9 pistas, total 27.936 quadros. Não armazenamos face, vídeo ou pesos.

| Modelo | Acurácia balanceada | F1 classe positiva | Falso positivo |
| --- | --- | --- | --- |
| Logística estática (baseline) | 65,07% | 48,67% | 27,16% |
| Estática + diferenças causais | 62,19% | 48,44% | 27,28% |
| Apenas diferenças causais + referência online | 65,66% | 60,17% | 32,76% |

O último modelo melhora a sensibilidade, não a confiabilidade. WH: 51,93% → 67,52% de acurácia balanceada; negação: 57,85% → 60,06%; sim/não: 51,95% → 48,98%. A piora de falsos positivos impede promoção. Com somente duas pessoas e medições Kinect, os resultados não são um teste independente de usuários de webcam; as coordenadas Kinect não equivalem aos coeficientes MediaPipe.

## Auditoria de marcadores textuais

VLibrasBD v2, Lima et al. (2025), [DOI 10.17632/ryj88ckjww.2](https://doi.org/10.17632/ryj88ckjww.2), CC BY-SA 4.0, corpus oficial de 127.349 pares. Separação determinística por hash da glosa, excluindo fontes com mais de uma tradução no subconjunto. Foram 11.041 pares fonte inédita e unívoca no teste (702 grupos ambíguos descartados).

- 567 de 570 glosas explicitamente interrogativas tinham "?" no texto de referência.
- 331 de 337 glosas com NÃO lexical tinham uma palavra de negação visível em português.
- 6 de 6 pares com ambos preservaram ambos.

São propriedades do corpus de referência, **não acurácia de um novo tradutor**. A ausência de uma palavra específica não implica significado incorreto (negação pode ter outras realizações). Este corpus textual não oferece movimentos faciais ou sequência de vídeos sincronizados.

## Reproduzir

```sh
PYTHONPATH=tools python -B -m unittest discover -s tools/tests -p test_causal_facials.py
python -B tools/assess_libras_causal_facials.py --data /dados/grammatical_facial_expression
python -B tools/assess_gloss_grammatical_markers.py /dados/pt_br2libras_gloss.csv
dotnet test SignBridge.sln --filter 'FullyQualifiedName~GlossGrammaticalReview|FullyQualifiedName~GlossToSentenceServiceTests'
```

Testes mecânicos Python de causalidade, gravação estacionária e primeiro quadro passaram. A avaliação completa C# e integração HTTP devem passar no CI antes de publicação.
