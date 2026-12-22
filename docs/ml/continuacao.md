# Continuação do piloto de Libras

A [rodada anterior](piloto-revisao.md) serve de referência. O vocabulário
visual permanece limitado a banheiro, cinco, medo e vacina. Nenhuma etapa
ensina o modelo a usar a resposta de um interlocutor para interpretar a
pergunta do outro. O teste de português começa com glosas escritas.

## Controle de sugestões indevidas

Usamos o mesmo [MINDS-Libras](https://doi.org/10.5281/zenodo.4322984)
de Guimarães et al. (2020), CC BY 4.0, via [IBMEC](https://huggingface.co/datasets/ibmectech/minds-libras-raw).
As 24 gravações adicionais fornecem exemplos em que o sistema deveria
ficar sem sugestão. Elas não representam repouso nem ampliam o vocabulário.

- Aluno e maçã, primeira repetição de cada pessoa. Dez clipes para treino,
  dois para validação e quatro para teste. São pessoas distintas em cada divisão.
- Barulho e ruim, repetições 1 e 2 de cada pessoa de teste. Nenhum exemplo
  dessas classes entrou em treino ou validação. Todas as oito gravações
  contam como sinais desconhecidos.

Uma floresta de 160 árvores usa posição e velocidade dos braços, distâncias
entre pontas dos dedos e extensão dos dedos. Os quadros centrais dos sinais
conhecidos recebem o rótulo do clipe, as bordas recebem o rótulo vazio e
as transições incertas são excluídas do ajuste por quadro. Os exemplos de
controle recebem o rótulo vazio. A combinação calcula a média das probabilidades
da floresta e das duas redes recorrentes anteriores. O algoritmo de Viterbi
penaliza inícios de sinais e permite intervalos sem previsão. Os custos
da combinação foram escolhidos com 48 sequências montadas e dois controles
de validação, todos de uma única pessoa. Os resultados de validação são
otimistas e têm pouca diversidade de participantes.

## Ajuste de glosas para português

O treino recomeçou com os pesos da época 5 e as mesmas 56.346 entradas.
O programa confere a direção, a identificação das bases e o mapeamento
dos tokens antes de carregar os pesos. O otimizador AdamW reinicia com taxa
0,0005, multiplicada por 0,8 após cada época. A rodada termina após quatro
épocas adicionais ou duas sem redução do erro de tokens de validação.
Os pesos originais permanecem elegíveis. A avaliação inclui 500 frases da
rodada anterior e outro bloco de 500, separado por hash da glosa de entrada.
O erro de tokens inclui inserções, remoções e substituições, dividido pelo
total de tokens da referência.

## Reprodução

Use os ambientes, as fontes, as licenças e a organização de arquivos do
[piloto anterior](piloto-revisao.md). Salve em `data/private/controles`
os arquivos NPY gerados com `extract_phrase_frames.py` para os 24 clipes.
Os dois modelos de entrada são o BiGRU original e a variante de velocidade.
Os comandos abaixo rodam em `tools`. Guarde os pesos e dados fora do Git.

```sh
python train_minds_temporal.py data/private/minds data/private/controles --out data/private/novo
python combine_minds.py data/private/minds data/private/controles data/private/novo/temporal.pt data/private/piloto/minds-sequences.pt data/private/visual/minds-sequences.pt --out data/private/novo
python evaluate_minds_temporal.py data/private/minds data/private/novas data/private/controles data/private/piloto/minds-sequences.pt data/private/novo/ensemble.pt
python train_text_gloss_subword.py --reverse --epochs 4 --warm-start data/private/texto --csv data/private/pt_br2libras_gloss.csv --bilingual data/private/dataset.csv --out data/private/texto2
```

## Resultado visual

| Medida | BiGRU de referência | Combinação |
| --- | ---: | ---: |
| Sequências exatas no primeiro conjunto | 29/96 | 40/96 |
| Sequências exatas nas gravações extras | 26/96 | 33/96 |
| Erro de glosas nas gravações extras | 37,85% | 30,21% |
| Clipes isolados extras exatos | 11/16 | 12/16 |
| Recusas corretas em aluno e maçã | 0/4 | 0/4 |
| Recusas corretas em barulho e ruim | 0/8 | 4/8 |

A combinação melhorou as duas avaliações de sequências montadas, mas em
cinco das 96 sequências extras ela não sugeriu nada. Dos 12 controles de
teste, oito ainda receberam hipóteses erradas. O conjunto de sinais conhecidos
foi reutilizado de rodadas anteriores e as sequências compartilham clipes.
Não há evidência de desempenho equivalente em conversas naturais. A combinação
é a opção para experimentar localmente com revisão humana. Não promover para
produção. Consulte as [métricas completas](comparacao-temporal.json).

## Resultado textual

O erro de validação nas épocas 6 a 9 foi 63,50%, 65,15%, 62,46% e 62,68%.
Mantivemos a época 8. Os dois testes usam glosas revisadas de entrada,
não a saída da câmera.

| Amostra | Acertos exatos antes | Acertos exatos depois | Erro de tokens antes | Erro de tokens depois |
| --- | ---: | ---: | ---: | ---: |
| Teste original | 20/500 | 31/500 | 63,86% | 61,48% |
| Teste adicional | 27/500 | 36/500 | 64,67% | 61,75% |

A igualdade dos tokens não mede equivalência de significado. Consulte
as [métricas do treino](continuacao-texto.json). Para experimentar o pacote
extraído, siga o [guia do piloto](piloto-revisao.md) com o arquivo visual
`visual/ensemble.pt` e o diretório de texto `texto`. O novo comando é

```sh
python tools/review_signbridge.py --visual visual/ensemble.pt --texto texto turno1.npy turno2.npy
```

A [quarta rodada](treino-v4.md) compara treinos com 70 e 120 clipes e inclui calibração pessoal para sinais isolados.
