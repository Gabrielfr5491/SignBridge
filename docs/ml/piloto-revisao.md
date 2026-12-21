# Sinais, revisão de glosas e português

O piloto roda localmente e mantém os modelos ONNX do site inalterados.
Cada arquivo representa um turno já separado. O modelo visual só conhece
BANHEIRO, CINCO, MEDO e VACINA. Pode repetir sinais, omitir termos e
atribuir uma dessas quatro classes a movimentos desconhecidos. O modelo
textual pode inventar uma frase plausível. Não use as saídas para atendimento
médico, urgências ou decisões que dependam de interpretação fiel.

## Como usar os pesos do pacote local

Na pasta extraída, use Python 3.12. Para ler NPY ou glosas basta instalar
PyTorch, NumPy e SentencePiece. Para MP4, instale também MediaPipe 0.10.33
e OpenCV. No Linux esta versão do MediaPipe requer libGLESv2. Baixe o
[modelo Holistic](https://storage.googleapis.com/mediapipe-models/holistic_landmarker/holistic_landmarker/float16/latest/holistic_landmarker.task)
do Google para a pasta local. O [protocolo do piloto](minds-sequences.md)
indica o hash usado no experimento.

```sh
python -m pip install torch==2.8.0 numpy==1.26.4 sentencepiece==0.2.3
python tools/infer_text_gloss_subword.py --model-dir texto "EU QUERER ÁGUA [PONTO]"
python tools/review_signbridge.py --visual visual/minds-sequences.pt --texto texto turno1.npy turno2.npy
```

Para usar vídeos autorizados, substitua os dois caminhos NPY no último comando por
`--holistic holistic_landmarker.task turno1.mp4 turno2.mp4`. O programa
extrai as coordenadas em arquivos temporários e os remove antes da revisão.
Os vídeos originais permanecem no local. Cada turno precisa de 8 a 1.800
quadros válidos na representação de 186 atributos.

Confira cada hipótese visual com o vídeo. Digite as glosas revisadas para
obter uma sugestão de português ou pressione Enter para pular. Não há
envio automático. Um turno não fornece contexto linguístico ao seguinte.
Os dois modelos foram treinados separadamente, sem pares vídeo–português.

## Como reproduzir no repositório

A partir de `tools`, em um ambiente com as dependências do projeto e
SentencePiece 0.2.3, use os arquivos de origem separados dos pesos.
O [treino visual anterior](minds-sequences.md) explica a extração. Mantenha as
repetições 1 a 3 em `data/private/minds` e as 4 e 5 das duas pessoas de teste
em `data/private/novas`. O último comando requer o checkpoint do piloto anterior.

```sh
python train_text_gloss_subword.py --reverse --epochs 5 --csv data/private/pt_br2libras_gloss.csv --bilingual data/private/dataset.csv --out data/private/texto
python train_minds_sequences.py data/private/minds --varied-tempo --epochs 25 --out data/private/visual
python evaluate_minds_sequences.py data/private/novas data/private/piloto/minds-sequences.pt data/private/visual/minds-sequences.pt
```

## Origem e transformações

- Guimarães, Almeida, Rezende, Almeida e Toffolo (2020), [MINDS-Libras](https://doi.org/10.5281/zenodo.4322984),
  [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/), via
  [espelho do IBMEC](https://huggingface.co/datasets/ibmectech/minds-libras-raw).
  Extração de movimentos, montagem de sequências e treino de BiGRU.
- Lima, França, Silva, Albuquerque, Lacerda, Costa, Souza Filho e Araújo (2025),
  [pt-br2libras-gloss v2](https://doi.org/10.17632/ryj88ckjww.2).
- Silva, Lima, Moreira, Campos, Costa, Albuquerque, França, Lacerda, Costa e Araújo
  (2025), [libras_bilingual_dataset v1](https://doi.org/10.17632/v7gyc4fvrc.1).
  As duas fontes textuais são [CC BY-SA 4.0](https://creativecommons.org/licenses/by-sa/4.0/).
  Os pesos textuais e o tokenizador derivados são disponibilizados no pacote
  local sob a mesma licença. Os arquivos originais não integram o pacote.

As duas fontes têm 195.378 linhas no total. A união usa Unicode NFC,
espaços normalizados e comparação sem distinção de caixa, mantendo a
primeira grafia encontrada. A segunda base acrescentou 2.787 pares distintos
antes dos filtros. Excluímos entradas ambíguas e agrupamos pela glosa antes
da divisão determinística. O Transformer recebeu 56.346 pares de treino,
com até 16 tokens por lado e até 64 subpalavras por lado. Aprendemos o
vocabulário de 4.096 subpalavras apenas no treino. Selecionamos a época pelo
menor erro de tokens em 250 frases de validação. A amostra de teste tem
500 frases reservadas. Correspondência exata é igualdade dos tokens,
incluindo pontuação. O erro é distância de edição dividida pelo total de
tokens de referência. Nenhuma medida atesta equivalência semântica.

Para o modelo visual mantivemos a divisão de pessoas e os 60 clipes de
treino. Variamos o comprimento de cada sinal de 10 a 55 quadros e simulamos
perdas de até quatro quadros de uma mão quando a outra estava visível.
A validação em 12 clipes de uma pessoa selecionou a época 5 de 25, ainda
na fase com supervisão aproximada por quadro, antes de entrar a perda CTC.
Os 24 clipes do teste anterior e as 16 gravações adicionais pertencem às
mesmas duas pessoas, ausentes do treino. Cada teste de sequências recombina
clipes, inclusive com repetições. Não equivale a 96 conversas independentes.

## Comparação visual

| Avaliação | Referência | Variação de velocidade |
| --- | ---: | ---: |
| Sequências exatas, teste anterior | 29/96 | 38/96 |
| Erro de glosas, teste anterior | 56,60% | 33,68% |
| Novos clipes isolados exatos | 11/16 | 11/16 |
| Sequências exatas, novos clipes | 26/96 | 26/96 |
| Erro de glosas, novos clipes | 37,85% | 45,14% |

As 16 gravações adicionais não entraram na seleção das épocas. Nelas,
a nova configuração cometeu 130 erros de edição em 288 sinais, contra
109 na referência. A vantagem observada na primeira amostra não se
confirmou. Por isso o comando de revisão usa a referência. Para testar
a variante troque o arquivo visual por `visual/variacao.pt`.

## Resultado de glosas para português

A quinta época apresentou o menor erro de validação (64,82%).
Em 500 frases de teste houve 20 correspondências exatas (4%) e 63,86%
de erro de tokens. A amostra depende da união e da filtragem das bases.
Não atribua uma diferença em relação a experimentos anteriores apenas ao
novo corpus, pois a composição do teste e o número de épocas mudaram.
A sugestão precisa de revisão humana. O teste parte de glosas escritas,
sem erros do reconhecedor visual. Não há medida de tradução de ponta a ponta.

A [continuação do piloto](continuacao.md) inclui a avaliação de sinais desconhecidos e a nova comparação textual.
