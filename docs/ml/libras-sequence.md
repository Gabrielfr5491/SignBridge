# Leitura contínua de frases em Libras

Data: 23/12/2026. Modelo: `models/libras-sequence.onnx`.

## O que faz e o que não faz

Lê frases inteiras enquanto a pessoa sinaliza, sem exigir pausa entre sinais ou entre frases. Reconhece
**167 frases e palavras** de atendimento de uma companhia de energia e **20 sinais isolados** de outros assuntos
(`tools/uece_sentence_texts.json`). Uma frase fora da lista não é traduzida: ela é recusada ou, pior, confundida com uma
frase parecida. Por isso a revisão humana antes de confirmar continua obrigatória. **Não é tradução de
conversa livre** e não foi avaliada por pessoas surdas nem por intérpretes.

Quando nenhuma frase é lida com confiança, o site lê sinal por sinal, numa lista de 4.794, e pergunta à pessoa quando tem
dúvida. Veja [Conversa sinal por sinal](libras-signs.md). As 65 frases de um sinal só, como "Banco", também passam por
essa lista, e este modelo só [dá uma pista](libras-signs.md#os-dois-modelos-juntos). Na sala de conversa elas continuam
saindo direto, porque lá o site não faz perguntas.

## Dados

[LIBRAS-EQT-UECE](https://doi.org/10.5281/zenodo.21398895), Moraes et al. (2026), CC BY-NC 4.0: 5.347
gravações de 5 pessoas, cerca de 6 por frase. Os movimentos foram extraídos dos vídeos com o mesmo modelo
MediaPipe Holistic do navegador. Nenhum vídeo ou coordenada de pessoas é publicado neste repositório.

[MINDS-Libras](https://doi.org/10.5281/zenodo.2667329), Almeida et al. (2019), CC BY 4.0: 533 gravações de 12
pessoas, com 20 sinais isolados: acontecer, aluno, amarelo, América, aproveitar, bala, banco, banheiro, barulho,
cinco, conhecer, espelho, esquina, filho, maçã, medo, ruim, sapo, vacina e vontade.

A licença do primeiro conjunto **proíbe uso comercial**. Em 22/12/2026 o responsável confirmou que o projeto não é comercial. Se
isso mudar, remova `models/libras-sequence.onnx` ou obtenha autorização dos autores.

O conjunto só traz a frase em português, sem glosas. O treino usa palavras de conteúdo dessa frase como
alvo (`tools/uece_sentences.py`). São um recurso de treino, não uma descrição linguística dos sinais.
As frases em inglês foram traduzidas do português para este projeto.

### Os mesmos nomes do avatar

O objetivo é reconhecer os 4.355 sinais que o avatar 3D faz. Para isso o reconhecimento e o avatar chamam cada sinal
pelo mesmo nome (`tools/libras_vocabulary.py`): uma gravação rotulada com o nome do sinal, ou com uma frase em
português, entra no treino sem tabela de conversão. Nomes com o mesmo movimento, como PAGAR e PAGO, contam como um só.

Hoje 96 dos 119 sinais da rede existem no avatar, e 54 deles são lidos também sozinhos. Os outros precisam de gravações de
pessoas. `tools/sign_priority.txt` traz a ordem sugerida, começando pelo atendimento. Treinar só com os movimentos do
avatar não funciona com pessoas reais (veja as tentativas abaixo).

## Como funciona

1. Quadros de 162 valores a 15 por segundo entram numa rede convolucional treinada com CTC.
2. O decodificador procura o melhor caminho por uma sequência de frases conhecidas. O fim de uma frase e o
   começo da outra saem desse caminho, não de uma pausa.
3. Uma frase é entregue quando nenhuma leitura concorrente resta ("Sim" ainda pode virar "Sim, confirmo") ou
   quando a pessoa [para de sinalizar](#quando-a-pessoa-para-de-sinalizar).

Python (`tools/libras_decoder.py`) e .NET (`LibrasSentenceDecoder`) têm a mesma lógica, conferida por um
modelo minúsculo de movimentos inventados em `tests/SignBridge.Tests/Fixtures`.

## Resultados

### Quanto tempo a tradução demora

Até a versão 2026.12.2, só a primeira regra existia. Quem fazia "Sim" e parava ficava esperando: em 32% a 42% das
frases certas, a tradução só saía mais de 10 s depois de a pessoa baixar as mãos. A versão 2026.12.3 tem os mesmos
pesos, uma leitura a cada 4 quadros em vez de 8 e mais uma regra: 0,4 s sem nenhuma mão levantada, isto é, à vista da
câmera e acima do cotovelo, também encerram a frase.

Mesmos três modelos da seção seguinte, com as pessoas 3, 4 e 5 fora do treino. As conversas são 240 simulações com
2 a 4 gravações reais; em metade das emendas a pessoa descansa as mãos de 0,5 a 2 s.

| Medida, média dos três modelos | Versão 2026.12.2 | Versão 2026.12.3 |
| --- | ---: | ---: |
| Uma frase e depois repouso: metade sai em até | 0,7 a 0,8 s | 0,3 s |
| Uma frase e depois repouso: 90% saem em até | cerca de 14 s | 0,3 s |
| Conversa: metade das frases sai em até | 0,7 s | 0,3 s |
| Conversa: 90% das frases saem em até | 3,5 s | 0,4 s |
| Conversa: frases que o site mostra certas | 52% | 62% |
| Conversa: das mostradas, quantas estão certas | 84% | 82% |
| Conversa: erro de frases, antes da recusa | 40% | 28% |

O tempo conta do fim do último sinal até o servidor ter a frase, sem a rede e o navegador.

### Quando a pessoa para de sinalizar

A regra dos 0,4 s errava de três jeitos:

- Cortava um sinal feito com as mãos baixas, ou em que a câmera perdia a mão. Um intervalo assim aparece em 3% das
  gravações do LIBRAS-EQT-UECE e em 11% das do MINDS-Libras.
- Não percebia que parou quem descansa as mãos em uma mesa ou na frente do corpo, onde a câmera ainda as vê. O site ficava
  sem responder.
- Um sinal que repete o movimento, como "banheiro", saía escrito duas vezes.

A versão 2026.12.5 tem os mesmos pesos e três regras no lugar daquela (`SigningTurn`, igual em Python e em .NET). A
vez da pessoa termina com o que vier primeiro:

| O que a câmera vê | Por quanto tempo |
| --- | ---: |
| As duas mãos bem abaixo do cotovelo (0,12 da largura dos ombros) ou fora da imagem | 0,3 s (`pause`, 4 quadros) |
| Nenhuma mão levantada, mas alguma pode estar em um sinal baixo ou ter se perdido | 1 s |
| As mãos à vista, paradas e não muito altas | 1,3 s |

E um sinal isolado que é lido de novo até 1,3 s depois ainda é o mesmo.

Três modelos com as pessoas 3, 4 e 5 fora do treino, em 280 conversas simuladas novas:

| Medida | 2026.12.4 | 2026.12.5 |
| --- | ---: | ---: |
| Frases do LIBRAS-EQT-UECE (501): o site mostra a certa | 63% | 63% |
| Sinais do MINDS-Libras (328): o site mostra o certo | 61% | 60% |
| Dos sinais do MINDS-Libras mostrados, quantos estão certos | 89% | 97% |
| Sinais do MINDS-Libras escritos duas vezes | 17 | 0 |
| Metade das frases sai em até | 0,3 s | 0,2 s |
| 90% das frases saem em até | 0,3 s | 0,5 s |
| Quem descansa as mãos à vista tem resposta em até 2 s | 17% | 78% |

A última linha vem das gravações do SignEdu-LIBRAS, em que a pessoa começa e termina com as mãos paradas à vista. Os
tempos e as alturas foram escolhidos com essas mesmas gravações, então os números podem estar um pouco otimistas.

### Pessoas canhotas

Todas as pessoas dos dois conjuntos sinalizam com a mão direita. Com a imagem espelhada, como faria uma pessoa canhota,
o site quase não lia nada. O leitor agora conta em quantos quadros cada mão sinaliza sozinha. Quando a esquerda passa a
direita em 5 quadros, ele lê o espelho dos movimentos. Os pesos são os mesmos.

| Frases em sequência que o site mostra certas, média das pessoas 3, 4 e 5 | Sem a regra | Com a regra |
| --- | ---: | ---: |
| Pessoa destra | 60% | 60% |
| A mesma gravação espelhada | 4% | 58% |

São 120 conversas simuladas com a versão 2026.12.3. Com os pesos e o limite da 2026.12.4, 62% e 59%. Nenhuma pessoa canhota de verdade foi medida. Sinais em que o lado muda o sentido, como
DIREITA e ESQUERDA, não estão na lista; quando entrarem, precisam de cuidado com esta regra.

### Onde o modelo é usado

No tradutor e na sala de conversa entre duas pessoas. Na sala, a frase chega à outra pessoa como legenda e voz, em
português ou em inglês, sem o avatar. Quem sinaliza em ASL continua no classificador sinal por sinal.

### Custo no servidor

O servidor gasta cerca de 1,3 s de processador por 133 s de câmera (antes, 0,9 s).

### Pesos atuais (versão 2026.12.4): treino com conversas

O treino anterior juntava gravações da mesma pessoa, sem descanso entre elas. Agora 40% dos exemplos são conversas: metade
tem pausas com as mãos baixas e um quarto mistura pessoas. As proporções do corpo também variam mais. O número de épocas é o
mesmo (22).

O modelo novo ficou mais seguro de tudo, inclusive de sinais que não conhece. Por isso o limite de confiança para mostrar
uma frase subiu de 0,65 para 0,85 (`MIN_CONFIDENCE`), o ponto em que ele confunde sinais desconhecidos tanto quanto o anterior.

Mesmos três modelos com as pessoas 3, 4 e 5 fora do treino, agora em 330 conversas simuladas novas:

| Medida, média dos três modelos | 2026.12.3, limite 0,65 | Novo, limite 0,65 | **2026.12.4, limite 0,85** |
| --- | ---: | ---: | ---: |
| Conversa: frases que o site mostra certas | 62,0% | 70,5% | **63,4%** |
| Conversa: das mostradas, quantas estão certas | 84,2% | 87,8% | **89,4%** |
| Sinal isolado do MINDS-Libras: o site mostra o certo | 47,9% | 66,5% | **61,7%** |
| Sinal isolado do MINDS-Libras: o site mostra algo errado | 10,6% | 9,2% | **5,8%** |
| Sinais que o modelo não conhece e lê como conhecidos (Synae) | 17,3% | 23,8% | **17,3%** |

Antes do limite, a frase isolada certa na primeira opção foi de 81,2% para 84,5%, e o erro de frases em conversa, de 28,6%
para 23,4%. A demora não mudou: metade das frases sai em até 0,3 s e 90% em até 0,5 s.

O modelo publicado usa todas as pessoas, por isso não há medida de acerto dele próprio. Nos 129 vídeos de sinais que ele não
conhece, mostrou alguma palavra em 17% (a versão 2026.12.3, em 20%).

Cuidados ao ler a tabela:

- O limite foi escolhido com essas mesmas pessoas e vídeos, então os números podem estar um pouco otimistas.
- Nos sinais do MINDS-Libras, parte do ganho vem de mais gente no treino: os modelos novos viram 4 pessoas a mais.
- Os 129 vídeos do Synae são quase todos de uma só pessoa.
- **Correção:** as versões anteriores deste documento davam 7% a 14% de sinais desconhecidos lidos como conhecidos. Em 34%
  desses vídeos a mão principal é a esquerda, e o leitor antigo quase não os lia. Com a regra para pessoas canhotas ele passou a ler,
  e a errar também: 17%.

### Versões 2026.12.2 e 2026.12.3: 20 sinais a mais

Três modelos, cada um sem nenhuma gravação de uma pessoa do LIBRAS-EQT-UECE (3, 4 ou 5) e de 2 ou 3 pessoas do
MINDS-Libras. Outras 4 pessoas do MINDS-Libras ficaram fora dos três. A temperatura da confiança passou de 3,0
para 2,0, escolhida nesses mesmos três modelos, então os números podem estar um pouco otimistas.

| Medida, média dos três modelos | Versão 2026.12.1 | Versão 2026.12.2 |
| --- | ---: | ---: |
| Frase da lista de energia certa, gravação isolada | 82,6% | 81,2% |
| Frases de energia em sequência que o site mostra certas | 61,8% | 61,2% |
| Das mostradas, quantas estão certas | 87,4% | 87,2% |
| Erro de frases em sequência, antes da recusa | 25,4% | 28,0% |
| Sinais do dia a dia que o modelo não conhece e lê como conhecidos (Synae) | 7,0% | 10,1% |

| Os 20 sinais novos, em pessoas fora do treino | 8 pessoas | Outras 4 pessoas |
| --- | ---: | ---: |
| Sinal certo na primeira opção | 76% | 82% |
| O site mostra o sinal certo | 49% | 58% |
| O site mostra algo errado | 5% | 3% |
| O site não mostra nada | 46% | 39% |

O modelo publicado usa todas as pessoas, por isso não há medida de acerto dele próprio. Nos 129 vídeos de sinais
que ele não conhece, mostrou uma palavra errada em 14%. Os 20 sinais foram gravados
isolados, em estúdio, com fundo verde. Dentro de frases eles não foram testados.

As medidas abaixo são das versões anteriores, só com as 167 frases.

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

Nessas versões o site só mostrava a frase com confiança de 0,65 ou mais. A temperatura da confiança (3,0) foi escolhida com as
pessoas 1, 3 e 5. Nas pessoas 2 e 4, que ficaram fora dessa escolha, o site mostraria 86% e 82% das frases
lidas, das quais 85% e 90% estão certas. A penalidade do decodificador foi ajustada antes, com 4 das 5 pessoas.

### Frases fora da lista

Uma frase só é mostrada quando os sinais vistos concordam com ela. Ela é recusada quando algum sinal dela quase
não apareceu (menos de 0,2) ou quando a rede viu com clareza (0,9 ou mais) um sinal que ela não tem. Os dois
limites (`weakestSign` e `foreignSign`, nos metadados do modelo) foram escolhidos com a pessoa 3 e outro sorteio
de frases retiradas.

Medição em dois modelos treinados sem 8 frases, com 96 gravações dessas frases feitas pelas pessoas 3 e 5, que
também ficaram fora do treino:

| O que o site mostraria | Sem a recusa | Com a recusa |
| --- | ---: | ---: |
| Algo errado, em geral uma frase parecida | 36 | 12 |
| Só partes verdadeiras ("Quero mudar." e "Dia 1º.") | 48 | 44 |
| Nada | 12 | 40 |

O ganho veio quase todo da pessoa 3 (28 para 10); na pessoa 5 foi de 8 para 2. São só 8 frases: o número varia
com o sorteio.

A recusa tem custo. Nas frases **da lista**, em sequência e com a pessoa fora do treino (média das 5), o site
passa a mostrar certas 61% das frases sinalizadas em vez de 67%. Das mostradas, 88% estão certas (antes 87%). A
pessoa precisa repetir mais, e em troca aparece menos tradução errada. A revisão antes de confirmar continua
obrigatória.

Sinais soltos do dia a dia que o modelo não conhece (170 vídeos do Synae, quase todos de uma só pessoa) viram
uma palavra conhecida em 4% a 12% das vezes, conforme o modelo, média de 8%, antes da regra para pessoas canhotas (hoje 17%). A
recusa não muda esse número.

### Quantas pessoas um sinal precisa

Comparação direta de movimentos, com 226 sinais possíveis (os 20 do MINDS-Libras e os do Synae), em pessoas que
não serviram de exemplo:

| Pessoas de exemplo por sinal | Certo na primeira opção | Entre as 5 primeiras |
| ---: | ---: | ---: |
| 1 | 35% | 52% |
| 2 | 39% | 58% |
| 4 | 53% | 76% |
| 7 | 73% | 93% |

Por isso os cerca de 250 sinais do Synae, gravados quase só por uma pessoa, não entraram na leitura de frases. A
comparação treinada de [Conversa sinal por sinal](libras-signs.md) melhorou esses números, e é assim que esses sinais
entraram no site.

### Tentativas de ampliar o vocabulário (22/12/2026)

Nenhuma entrou no site.

| Tentativa | Resultado |
| --- | --- |
| Aprender 543 sinais do dia a dia só com o avatar do VLibras e testar em pessoas reais | Rede: 4% a 10% de acerto na primeira opção. Comparação direta pela direção dos dedos: 14% a 21%. |
| Trocar as posições das mãos pela direção de cada osso dos dedos | Frase isolada: média de 83,4% para 85,8% (pessoas 1 a 4), mas sinais desconhecidos lidos como conhecidos: 19% a 35%. |
| O mesmo, treinando também com cerca de 5 mil sinais para ignorar (avatar e MINDS-Libras) | Frases fora da lista: 7 erradas em 96, contra 12. Sinais desconhecidos lidos como conhecidos: 9% a 17%, contra 4% a 9% do modelo atual nas mesmas pessoas (3, 4 e 5). |

A última versão mostra um pouco mais de frases certas, porém inventa mais diante de sinais que não conhece. Sem
ganho claro, os pesos publicados não mudaram.

Fontes: Synae no Zenodo (IFCE, CC BY 4.0), MINDS-Libras (CC BY 4.0) e as animações do avatar do VLibras
no Hugging Face (`PM-Monte/libras-livre-sinais`, GPL-3.0). Nada delas está no modelo publicado.

O classificador anterior (`models/libras.onnx`), treinado com movimentos sintéticos, acertou 0 de 10 gravações
reais de "sim" e "quero", os únicos sinais comparáveis encontrados na amostra medida.

No navegador, com quatro vídeos reais no lugar da câmera e um modelo que nunca viu a pessoa, duas frases saíram
certas e duas foram retidas por baixa confiança. Uma delas teria sido lida errado ("poste" em vez de "árvore").

## Como desligar

`SIGNBRIDGE_LIBRAS_SEQUENCE=off` volta ao classificador anterior, sinal por sinal, sem novo deploy.
`/health` mostra em `onnx.librasSequence` a versão em uso.

`SIGNBRIDGE_LIBRAS_SIGNS=off` desliga só a leitura sinal por sinal. A versão dela aparece em `onnx.librasSigns`.

## Reprodução

A partir de `tools/`, com `RGB.zip` baixado do Zenodo e `holistic_landmarker.task`:

    python extract_uece_landmarks.py RGB.zip holistic_landmarker.task data/uece/world
    python extract_uece_landmarks.py --pack data/uece/world data/uece/world.npz
    python extract_minds_landmarks.py videos_minds holistic_landmarker.task data/minds/clips
    python extract_minds_landmarks.py --pack data/minds/clips data/minds/minds.npz
    python train_libras_sequence.py data/uece/world.npz --extra data/minds/minds.npz --out data/run --epochs 22 \
        --signers "INFORMANTE 3+MINDS 01+MINDS 02+MINDS 05"
    python train_libras_sequence.py data/uece/world.npz --extra data/minds/minds.npz --out data/run --epochs 22 --final
    python export_libras_sequence.py data/run/final.pt ../models/libras-sequence.onnx --version 2026.12.5

A leitura sinal por sinal tem os próprios dados e comandos, em [Conversa sinal por sinal](libras-signs.md#reprodução).

## O que falta para conversa livre

Os dados abertos encontrados não bastam: não há um conjunto livre de conversas em Libras com tradução. O que mais
ajudaria são gravações com consentimento de:

- frases inteiras com a tradução em português, sobre cumprimentos, família, saúde, compras, tempo e trabalho;
- pelo menos 5 pessoas diferentes, cada uma repetindo cada frase de 5 a 6 vezes;
- câmera de frente, com as mãos e o tronco sempre visíveis.

Isso amplia a lista de frases conhecidas, assunto por assunto. Tradução sem lista exige muito mais dados. Estes
conjuntos dependem de pedido aos autores: V-LIBRASIL (UFPE, 1.364 sinais, 3 pessoas), LIBRAS-UFOP (56 sinais, 5
pessoas), Apoema-Libras560 (560 sinais) e o corpus Libras-UFPel (cerca de 1.200 frases traduzidas, ainda não
liberado).
