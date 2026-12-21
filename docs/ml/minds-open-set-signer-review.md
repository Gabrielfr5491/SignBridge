# Reconhecimento temporal e rejeição de sinais desconhecidos (pesquisa)

## Dados, escopo e critérios

800 gravações isoladas reais do MINDS-Libras (8 sinalizantes, 20 classes), derivadas das trajetórias MediaPipe privadas previamente obtidas. Origem do corpus RGB: [DOI 10.5281/zenodo.2667329](https://doi.org/10.5281/zenodo.2667329), CC BY 4.0. O derivado usado não tem licença de redistribuição expressa confirmada; nenhuma trajetória, imagem, modelo ou peso sai da área privada. Não é o layout MediaPipe world-landmarks da produção.

O mesmo corpus já foi utilizado em rodadas anteriores. Esta análise é exploratória e **não é uma auditoria independente**, embora cada dobra separe integralmente as pessoas entre treino, validação e teste. Foram quatro dobras externas, com quatro pessoas no treino, duas na validação e duas no teste. Cada pessoa foi testada uma vez. Todas as escolhas de limiar dentro de uma dobra usam apenas a validação, mas o corpus foi repetidamente analisado.

Para sequência: 14 classes conhecidas. Bala/Banco são outliers reais usados **exclusivamente** no treino do candidato. Amarelo/América são desconhecidos exclusivos da validação. Espelho/Sapo são desconhecidos exclusivos do teste. Não existe interseção entre essas classes. Baseline e candidato têm o mesmo vocabulário de 14 sinais. As sequências são **composições artificiais** de 2–5 clipes isolados reais da mesma pessoa, reamostrados em duração, com pausas artificiais e ordens distintas entre validação/teste. Não são falas naturais em Libras, não capturam coarticulação, expressão facial ou sintaxe.

Treino de representação de janela temporal, normalização, PCA (48 componentes) e SVM-RBF, com aumentos geométricos leves. Decodificação semi-Markov por duração variável sem receber fronteiras reais dos sinais. O decodificador mantém repetições, retém regiões incertas, e bloqueia a proposta de turno inteiro quando algum segmento é desconhecido, baixa confiança ou excessivamente distante das referências de treino. Um modelo sem outliers reais é comparado com outro exposto a classes fora do vocabulário. Fronteiras de referência não são usadas na inferência.

Gate por validação: precisão ≥90% entre turnos oferecidos, cobertura ≥10% dos turnos conhecidos e no máximo 10% de aceitação em cada grupo de negativos (desconhecidos reais isolados, misturas com desconhecido e controles congelados). Sem gate, o ponto diagnóstico não constitui aprovação.

## Resultados

Primeira tentativa ensinava recortes curtos de sinais conhecidos como fundo. Isso foi inadequado: recortes podem conter sinais válidos, e o decodificador colapsou para rejeição. A queda do ambiente interrompeu a quarta dobra; nas três completas GER ficou próximo de 100%. Não é um candidato utilizável.

Segunda tentativa remove os recortes negativos e usa o controle de movimento para repouso artificial, mantendo o experimento com outliers reais. Nos quatro testes, agregados (não observações independentes de 240 conversas):

| Métrica | Sem exposição a outliers | Com exposição a outliers |
|---|---:|---:|
| Sequências conhecidas inteiramente corretas, antes do limiar | 68/240 | 59/240 |
| Erro de glosas bruto | 385/848 = 45,40% | 391/848 = 46,11% |
| Misturas com desconhecido oferecidas antes do limiar | 80/80 | 56/80 |
| Desconhecidos reais isolados oferecidos antes do limiar | 80/80 | 61/80 |
| Controles congelados oferecidos | 0/48 | 0/48 |
| Clipes conhecidos isolados corretos (14 classes) | 358/560 | 353/560 |
| Dobras que passaram o gate na validação | 2/4 | 1/4 |

O benefício preliminar da exposição a outliers é reduzir algumas falsas aceitações, mas diminui a exatidão total e deixa erros graves. A única dobra candidata aprovada na validação não ofereceu **nenhuma** sequência das pessoas inéditas no teste. Não promover qualquer peso. Os pontos diagnósticos da grade, inclusive empates com zero acertos, servem só para análise, não para operação. O controle congelado é sintético, não repouso natural.

## Diagnóstico de mudança de domínio das mãos

A avaliação adicional treina a mesma classe de SVM para os 20 sinais isolados, e testa ablações (mão direita e pose, ou espelhar apenas para alinhar mão de maior movimento, removendo a mão auxiliar). Espelhamento e remoção não são equivalências linguísticas universais: não reutilizar em produção sem revisão e métricas de sinais bimanuais/direcionais.

Nos seis primeiros códigos de participante, o canal esquerdo está visível em cerca de 19–30% dos quadros; nos dois últimos, 82,46% e 99,50%. Isso indica forte mudança de padrões de rastreamento ou aquisição. O modelo pode usar o canal de presença como atalho; é uma hipótese, não prova da causa nem inferência da identidade.

| Representação (20 classes) | Mesmo split histórico (200 clipes inéditos para os ajustes atuais) | 4 dobras, 800 clipes |
|---|---:|---:|
| SVM pose + duas mãos | 18/200 = 9,0% | 471/800 = 58,88% |
| SVM pose + direita (ablação) | 42/200 = 21,0% | 497/800 = 62,13% |
| SVM pose + dominante canônica (ablação) | 17/200 = 8,5% | 489/800 = 61,13% |

O CNN/GRU robusto previamente medido conseguiu 134/200 no mesmo split histórico; portanto nenhuma das ablações é avanço sobre ele. A mudança de presença explica uma parte da fragilidade desta representação clássica, não resolve a generalização. Necessário testar real captura com câmera, mão auxiliar imóvel/ativa, sinais de duas mãos, perdas de detecção e sinalizantes novos.

## Próxima fonte: dados voluntários do próprio Studio (sem coletar automaticamente)

O Studio existente exporta ou envia apenas amostras isoladas, com autorização (a decisão de praticar não implica contribuir); o modo frase pessoal permanece local e explicitamente bloqueado para envio/exportação de treino geral. Não devemos contornar esse contrato nem converter frases pessoais em corpus sem autorização específica.

Para futura expansão: criar fluxo separado e voluntário de contribuição de frases, com aceite específico para treino geral, revogação e política de retenção; código pseudônimo por sinalizante, clipe natural completo, tradução portuguesa e glosas ordenadas e revisadas por pessoas fluentes, anotação de não manuais (quando licenciada/consentida), e controles reais como sinais fora do vocabulário e repouso. A separação por pessoa deve ocorrer antes de qualquer aumento. O treinador contínuo existente exige manifesto com consentimento e licença verificados, 186 atributos e splits sem vazamento; a autorização de frases, revisão linguística e qualidade da coleta ainda faltam. Não usar gravação de atendimentos ou dados biométricos sem consentimento adequado.

## Reproduzir

Dependências: Python 3.12, numpy, scipy, scikit-learn e pyarrow (experimentado 27.0.0).

```sh
# Executar com os dados privados já obtidos e as permissões adequadas.
python -B tools/train_minds_segmental_open_set_v2.py --data /dados/minds --out metrics-v2.json --folds 4 --turns 60
python -B tools/assess_minds_full_vocabulary_svm.py --data /dados/minds --out full-vocabulary.json
python -B tools/assess_minds_hand_visibility_shift.py --data /dados/minds --out hand-visibility.json
python -B -m unittest discover -s tools/tests -v
```

Primeira tentativa (não recomendada): train_minds_segmental_open_set.py --folds 4 --turns 80, com parâmetros de dados/saída iguais. O primeiro experimento parou antes da última dobra devido à reconexão do cloud. Segunda tentativa e ablações concluídas. 11 testes de lógica passaram, incluindo repetição de sinais, detecção de janela incerta, recusa do turno misto, congelamento, grupos desconhecidos não sobrepostos, fonte por sinalizante, reflexão reversível e ablação que não altera outro canal. Testes mecânicos não validam Libras natural.
