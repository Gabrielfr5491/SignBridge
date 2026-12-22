# Leitura contínua de frases em Libras

Data: 22/12/2026. Modelo: `models/libras-sequence.onnx`.

## O que faz e o que não faz

Lê frases inteiras enquanto a pessoa sinaliza, sem exigir pausa entre sinais ou entre frases. Reconhece
**167 frases e palavras conhecidas** (`tools/uece_sentence_texts.json`), quase todas de atendimento de uma
companhia de energia. Uma frase fora da lista não é traduzida: ela é recusada ou, pior, confundida com uma
frase parecida. Por isso a revisão humana antes de confirmar continua obrigatória. **Não é tradução de
conversa livre** e não foi avaliada por pessoas surdas nem por intérpretes.

## Dados

[LIBRAS-EQT-UECE](https://doi.org/10.5281/zenodo.21398895), Moraes et al. (2026), CC BY-NC 4.0: 5.347
gravações de 5 pessoas, cerca de 6 por frase. Os movimentos foram extraídos dos vídeos com o mesmo modelo
MediaPipe Holistic do navegador. Nenhum vídeo ou coordenada de pessoas é publicado neste repositório.

A licença **proíbe uso comercial**. Em 22/12/2026 o responsável confirmou que o projeto não é comercial. Se
isso mudar, remova `models/libras-sequence.onnx` ou obtenha autorização dos autores.

O conjunto só traz a frase em português, sem glosas. O treino usa palavras de conteúdo dessa frase como
alvo (`tools/uece_sentences.py`). São um recurso de treino, não uma descrição linguística dos sinais.
As frases em inglês foram traduzidas do português para este projeto.

## Como funciona

1. Quadros de 162 valores a 15 por segundo entram numa rede convolucional treinada com CTC.
2. O decodificador procura o melhor caminho por uma sequência de frases conhecidas. O fim de uma frase e o
   começo da outra saem desse caminho, não de uma pausa.
3. Uma frase só é entregue quando nenhuma leitura concorrente resta ("Sim" ainda pode virar "Sim, confirmo").

Python (`tools/libras_decoder.py`) e .NET (`LibrasSentenceDecoder`) têm a mesma lógica, conferida por um
modelo minúsculo de movimentos inventados em `tests/SignBridge.Tests/Fixtures`.

## Resultados

Cada linha é um modelo treinado sem nenhuma gravação da pessoa testada. O número de épocas foi fixado antes.

| Pessoa fora do treino | Gravações | Frase certa, gravação isolada | Erro de frases em sequência | Espera mediana | Frases falsas por minuto em repouso |
| --- | ---: | ---: | ---: | ---: | ---: |
| 1 | 1067 | 83,8% | 23,9% | 0,9 s | 0 |
| 2 | 1074 | 84,6% | 27,1% | 0,9 s | 0 |
| 3 | 1068 | 81,0% | 27,5% | 1,0 s | 0 |
| 4 | 1074 | 84,0% | 27,7% | 1,0 s | 0 |
| 5 | 1064 | 82,7% | 24,4% | 1,1 s | 0 |
| **Média** | | **83,2%** | **26,1%** | | |

"Em sequência" junta de 2 a 4 gravações reais da mesma pessoa, sem a pausa de repouso entre elas, e soma frases
trocadas, perdidas e inventadas. É uma **simulação** de conversa: ninguém sinalizou essas frases de uma vez.

O repouso foi testado com uma pose parada, não com gestos do dia a dia, como coçar o rosto.

O site só mostra a frase com confiança de 0,65 ou mais. A temperatura da confiança (3,0) foi escolhida com as
pessoas 1, 3 e 5. Nas pessoas 2 e 4, que ficaram fora dessa escolha, o site mostraria 86% e 82% das frases
lidas, das quais 85% e 90% estão certas. A penalidade do decodificador foi ajustada antes, com 4 das 5 pessoas.

### Frases fora da lista

Dois modelos treinados sem 12 frases foram testados com essas frases, em 156 gravações de duas pessoas novas:

| O que o site mostraria | Gravações |
| --- | ---: |
| Algo errado, em geral uma frase parecida ("receber no WhatsApp" vira "receber no e-mail") | 49% |
| Só partes verdadeiras ("Quero mudar." e "Dia 1º.") | 38% |
| Nada | 13% |

A confiança **não** protege desses erros: ela compara as frases conhecidas entre si. Também foi testado recusar
frases que explicam mal os sinais, sem ganho que compensasse as frases certas perdidas. A proteção hoje é a
revisão antes de confirmar.

O classificador anterior (`models/libras.onnx`), treinado com movimentos sintéticos, acertou 0 de 10 gravações
reais de "sim" e "quero", os únicos sinais comparáveis encontrados na amostra medida.

No navegador, com quatro vídeos reais no lugar da câmera e um modelo que nunca viu a pessoa, duas frases saíram
certas e duas foram retidas por baixa confiança. Uma delas teria sido lida errado ("poste" em vez de "árvore").

## Como desligar

`SIGNBRIDGE_LIBRAS_SEQUENCE=off` volta ao classificador anterior, sinal por sinal, sem novo deploy.
`/health` mostra em `onnx.librasSequence` a versão em uso.

## Reprodução

A partir de `tools/`, com `RGB.zip` baixado do Zenodo e `holistic_landmarker.task`:

    python extract_uece_landmarks.py RGB.zip holistic_landmarker.task data/uece/world
    python extract_uece_landmarks.py --pack data/uece/world data/uece/world.npz
    python train_libras_sequence.py data/uece/world.npz --out data/uece/run --epochs 22
    python train_libras_sequence.py data/uece/world.npz --out data/uece/run --epochs 22 --final
    python export_libras_sequence.py data/uece/run/final.pt ../models/libras-sequence.onnx --version 2026.12

## Próximo passo para conversa livre

Faltam gravações com consentimento, de mais pessoas e de outros assuntos, com a tradução em português. A
mesma sequência de comandos aceita um conjunto maior; o que limita hoje é o vocabulário dos dados.
