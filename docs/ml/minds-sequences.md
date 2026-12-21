# Reconhecimento de sequências montadas com sinais do MINDS-Libras

Este piloto testa a ordem dos sinais e repetições consecutivas. Cada exemplo
combina de dois a quatro clipes isolados da mesma pessoa. Os cortes fornecem
pistas artificiais. As combinações não constituem enunciados anotados em
Libras. Não há interpretação de contexto, troca automática de interlocutor,
detecção de repouso, avaliação de vocabulário desconhecido ou tradução para
português. Mantenha o candidato fora da aplicação.

## Dados e protocolo

Guimarães, G., Almeida, B., Rezende, M., Almeida, M. e Toffolo, R. (2020).
[MINDS-Libras Dataset](https://doi.org/10.5281/zenodo.4322984),
[CC BY 4.0](https://creativecommons.org/licenses/by/4.0/).
O [piloto anterior](minds-rgb-experiment.md) documenta o consentimento no
projeto original. Nesta rodada usamos a [cópia MP4 do IBMEC](https://huggingface.co/datasets/ibmectech/minds-libras-raw)
em pesquisa local. Os nomes dos arquivos identificam as classes e repetições.
A cópia não foi comparada byte a byte ao arquivo original. Não publique
gravações, coordenadas nem pesos no Git.

- Classes Banheiro, Cinco, Medo e Vacina, repetições de 1 a 3. A divisão
  por pessoa precede qualquer combinação. Cinco pessoas fornecem os dados
  de treino, uma de validação e duas de teste.
- MediaPipe Holistic a aproximadamente 10 quadros por segundo, lado maior
  de até 640 pixels. Cada gravação reinicia o rastreador. Descartamos quadros
  sem pose ou sem mãos utilizáveis. A extração segue a ordem dos 186 valores
  de `phraseFrame`. A equivalência numérica entre navegadores e Python
  precisa de verificação em gravações pareadas.
- Mesmo BiGRU do treinador contínuo, com CTC e perda auxiliar por quadro.
  A perda auxiliar supõe que o primeiro e o último quinto de cada clipe
  correspondem a uma pausa. É uma aproximação sem anotação manual.
  No treino, cada clipe é reamostrado para 10 a 24 quadros.
- Em cada uma das 25 épocas sorteamos 24 sequências por participante de
  treino. O menor erro de glosas na validação seleciona os pesos. O teste
  usa os comprimentos originais e 48 sequências por pessoa, 16 por tamanho.
  A reutilização de clipes cria dependência entre exemplos. O erro de
  glosas divide a soma de inserções, exclusões e substituições pelo número
  de sinais da referência. Uma sequência exata exige todos na ordem certa.

## Reprodução local

Em `tools`, use Python 3.12, PyTorch 2.8.0 CPU, MediaPipe 0.10.33,
OpenCV 4.11 e NumPy 1.26.4. Em Linux, MediaPipe requer libGLESv2.
Obtenha o modelo Holistic de `scripts/download-assets.sh` com SHA-256
`e2dab61191e2dcd0a15f943d8e3ed1dce13c82dfa597b9dd39f562975a50c3f8`.
Use uma pasta privada com apenas os clipes autorizados e mantenha o padrão
de nomes do espelho. O extrator grava um arquivo NPY ao lado de cada vídeo.

```sh
python extract_phrase_frames.py ../frontend/public/assets/mediapipe/holistic_landmarker.task data/private/minds/*.mp4
python train_minds_sequences.py data/private/minds --out data/private/piloto
python infer_continuous_libras.py data/private/piloto/minds-sequences.pt data/private/turno1.npy data/private/turno2.npy
```

A última linha recebe turnos previamente separados, em ordem, e devolve
hipóteses independentes de glosas. Cada turno deve conter de 8 a 1.800
quadros válidos. Os pesos também podem ser substituídos por um checkpoint
do [treinador de sequências naturais](continuous-translation.md).

## Passagem para diálogos naturais

Use apenas gravações autorizadas para essa finalidade. Segmente cada turno
por pessoa, mantendo as transições dentro da fala sinalizada. Revise com
sinalizadores fluentes as glosas, a tradução e os marcadores não manuais.
Para o manifesto de sequências naturais, acrescente `conversation_id` e
`turn_index` a cada registro, inclusive controles com identificadores próprios.
O primeiro campo é um pseudônimo da sessão e o segundo um inteiro não
negativo único na sessão. Mantenha todos os participantes de uma sessão
na mesma divisão. O treinador rejeita vazamento de pessoas ou sessões.
Esses campos controlam a divisão dos dados. O modelo ainda processa cada
turno separadamente. Para avaliar contexto, reserve diálogos completos
com referências, perguntas, negações e respostas dependentes de turnos anteriores.

## Resultado experimental

O primeiro treino com peso 1 para a perda CTC gerou saídas vazias em todas
as sequências de validação e teste. Na segunda rodada usamos apenas a
supervisão aproximada por quadro por oito épocas, depois somamos a perda
CTC com peso 0,05. A validação selecionou a época 22. Reutilizamos a divisão
de teste após observar o colapso inicial. A avaliação é exploratória e deve
ser repetida com uma amostra independente antes de qualquer uso no produto.

| Conjunto | Sequências exatas | Erro de glosas |
| --- | ---: | ---: |
| Validação | 45/48 | 3/144 (2,08%) |
| Teste | 29/96 | 163/288 (56,60%) |

No teste, acertou 15/32 sequências de dois sinais, 6/32 de três e 8/32 de
quatro. Nas 41 com repetição consecutiva, acertou 14. A diferença entre
validação e teste indica baixa generalização. A avaliação não mede conversas
naturais. O aplicativo e os modelos ONNX permanecem inalterados.

O [piloto com revisão de glosas](piloto-revisao.md) compara duas versões em gravações adicionais e inclui um tradutor textual para uso local.
