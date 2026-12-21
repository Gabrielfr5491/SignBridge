# Redução de erros no reconhecimento de sinais (pesquisa, 21/12/2026)

## Escopo

Reexperimento com 800 gravações reais de 8 sinalizantes, 20 sinais isolados, derivados de MINDS-Libras ([fonte original CC BY 4.0](https://doi.org/10.5281/zenodo.2667329), [derivado MediaPipe](https://huggingface.co/datasets/danielelvs/minds_mediapipe)). Foram selecionadas apenas coordenadas das mãos e pose e metadados de classe/indivíduo/ordem de quadro; 109.392 quadros. Não houve acesso a coordenadas faciais para o treino. A licença expressa do derivado não foi confirmada; nenhuma mídia, trajetória ou peso é publicado. O layout não é o do ONNX de produção. A base já foi examinada repetidamente: avaliação exploratória, não uma auditoria independente.

Quatro dobras externas de 4 pessoas de treino, 2 validação e 2 teste; cada pessoa aparece no teste uma vez. Cada dobra tem 14 sinais conhecidos, duas classes de exposição a desconhecidos no treino, duas classes desconhecidas exclusivas da validação e duas outras exclusivas do teste. Por dobra: 140 clipes conhecidos no teste e 60 sequências compostas de 2–5 sinais, 20 misturas com desconhecido, 20 desconhecidos reais isolados e 12 congelados sintéticos. As sequências são construídas de clipes isolados do mesmo sinalizante, com ordens disjuntas e pausas artificiais, não conversas naturais. Nenhuma fronteira de referência é fornecida ao decodificador.

## Treino

Compara a mesma linha de base semi-Markov/SVM do experimento anterior com dois modelos multivisão. As três visões combinam pose e movimento dos pulsos, pose + geometria das duas mãos e pose + geometria da direita. A postura global é normalizada pelos ombros; interpolações de pontos observados e aumentos com perdas de rastreamento curtas reduzem a dependência de máscaras binárias. As visões são classificadores PCA/SVM treinados separadamente, combinados por confiabilidade das mãos e acordo de predição. O terceiro candidato inclui outliers reais de classes disjuntas no treino.

A seleção de limiar é feita em validação: mínimo de 90% de turnos corretos entre os oferecidos, pelo menos 10% de cobertura e no máximo 10% de falsa aceitação em cada classe de controles (mistura, desconhecido e congelado). Dobras que não passam permanecem indisponíveis para propostas. A perda simulada da mão direita durante 25% do clipe é um teste de robustez separado; não é vídeo real de mão ocluída.

## Resultados agregados

| Métrica no teste | Baseline | Multivisão | Multivisão + outliers |
| --- | ---: | ---: | ---: |
| Clipes isolados corretos (14 sinais) | 358/560 (63,93%) | 488/560 (87,14%) | 461/560 (82,32%) |
| Clipes corretos com perda simulada de mão | 309/560 (55,18%) | 479/560 (85,54%) | 459/560 (81,96%) |
| Sequências compostas inteiramente corretas, sem gate | 68/240 (28,33%) | 134/240 (55,83%) | 113/240 (47,08%) |
| Erro de glosas (edições / 848) | 385 (45,40%) | 162 (19,10%) | 195 (23,00%) |
| Desconhecidos reais indevidamente oferecidos antes do gate | 80/80 | 80/80 | 65/80 |
| Misturas indevidamente oferecidas antes do gate | 80/80 | 80/80 | 47/80 |
| Controles congelados oferecidos | 0/48 | 0/48 | 0/48 |
| Dobras aprovadas durante validação | 2/4 | 2/4 | 2/4 |
| Turnos certos / oferecidos após gate, dobras não aprovadas recusam tudo | 9/11 (81,82%) | 35/38 (92,11%) | 36/40 (90,00%) |
| Cobertura global após gate | 11/240 (4,58%) | 38/240 (15,83%) | 40/240 (16,67%) |
| Desconhecidos reais aceitos após gate | 0/80 | 0/80 | 0/80 |
| Misturas aceitas após gate | 0/80 | 2/80 | 2/80 |

Em uma das quatro dobras, o multivisão sem exposição acertou 139/140 sinais isolados (99,29%) e 53/60 sequências compostas (88,33%). Na dobra historicamente mais difícil, 101/140 contra 14/140 da baseline, porém só um turno passou o gate. Não generalizar o melhor resultado local. Em duas dobras, a validação não conseguiu selecionar um limiar que satisfizesse os critérios. A versão sem gate continua oferecendo desconhecidos indevidamente. O resultado de 92,11% após gate inclui três sequências erradas e rejeita a maioria dos turnos.

Esta rodada demonstra ganho relevante **contra a linha de base clássica do mesmo experimento**, não equivalência ao modelo atualmente publicado, não 100% de precisão, nem tradução de frases reais. Não promover pesos. Para promoção futura serão necessários dados de vídeo em condições reais, sinalizantes nunca usados nas decisões anteriores, vocabulário mais amplo, cuidados com direitos/consentimento e avaliação linguística.

## Reprodução

Use Python 3.12 ou compatível, numpy, scipy, scikit-learn e pyarrow, com os arquivos privados de landmarks selecionados e autorização apropriada:

```bash
python tools/train_minds_precision_ensemble.py --data /dados/minds --out precision-metrics.json --folds 4 --turns 60
python -m unittest discover -s tools/tests -p test_minds_precision_ensemble.py -v
```

Quatro testes mecânicos passaram: interpolação de lacunas, ausência de mão sem NaN, preservação dos demais canais e ausência de decodificação em quadros congelados. Métricas agregadas por dobra: [minds-precision-ensemble-metrics.json](minds-precision-ensemble-metrics.json). Nenhum peso ou dado pessoal exportado.
