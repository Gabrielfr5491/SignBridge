# Conversa sinal por sinal em Libras

Data: 24/12/2026. Arquivos: `models/libras-signs.onnx`, `models/libras-segments.onnx` e `models/libras-context.json.gz`.

## O que faz e o que não faz

A [leitura de frases](libras-sequence.md) conhece 167 frases de atendimento. Quando ela não reconhece o que a pessoa
sinalizou, o site lê **sinal por sinal**, numa lista de **10.940 sinais**: quase todos os que o avatar 3D faz (10.379 de
10.436), os do Libras Signbank e os gravados por pessoas. Ficam de fora 31 sinais do avatar feitos com as mãos abaixo do
cotovelo, que a câmera toma por mãos em descanso, e 26 que são ofensas ou nomes que não soubemos dizer o que são.

- A pessoa pode fazer vários sinais seguidos, sem baixar as mãos.
- Cada sinal vira uma pergunta com 4 opções, e "Ver mais" mostra 12. A pessoa também pode procurar o sinal pelo nome ou
  dizer "Não era um sinal". Só entra direto na mensagem um sinal que várias pessoas gravaram ou que esta pessoa já
  confirmou, e com muito pouca dúvida.
- A pergunta não para a conversa: dá para continuar sinalizando e responder depois, e trocar qualquer sinal a qualquer
  momento.
- Quando a pessoa confirma um sinal, o servidor lembra como **ela** faz esse sinal. Da segunda vez em diante ele acerta
  quase sempre sozinho. São só números sobre o movimento, guardados na memória e só enquanto ela está conectada. "Apagar
  conversa" os apaga.
- Quem quiser pode ligar **Ajudar o site a aprender**: os sinais que essa pessoa confirma vão para a equipe conferir e
  entram no próximo treino. Começa desligado. Veja [GRAVACOES.md](../GRAVACOES.md).
- Nomes e outras palavras podem ser [soletrados com a mão](libras-letters.md) no meio dos sinais.
- Os sinais confirmados viram uma [frase simples em português](#a-frase-em-português): `MÉDICO REUNIÃO` vira "O médico
  está em reunião."

**Não é tradução livre.** Na primeira vez que alguém faz um sinal, o certo é a primeira opção em cerca de 3 de cada 10
vezes, e em metade das vezes não está entre as 4. Por isso a pessoa confirma antes de enviar. Nenhuma pessoa surda
testou ainda.

## Como funciona

1. **Onde cada sinal começa e termina** (`libras-segments.onnx`): uma rede de 400 mil parâmetros diz, para cada quadro,
   se ele está dentro de um sinal e se um sinal começa nele. Ela não conhece nomes de sinais.
2. **Juntar pedaços**: "bom dia" são dois movimentos e um sinal só. Até três pedaços vizinhos viram um sinal quando
   juntos se parecem mais com um sinal da lista do que cada um sozinho, em média.
3. **Com o que se parece** (`libras-signs.onnx`): duas redes de 446 mil parâmetros comparam o sinal com os exemplos da
   lista. Metade da semelhança vem do sinal inteiro e metade do começo e do fim, em ordem.
4. **O que o leitor de frases também viu**: 65 das frases conhecidas têm um sinal só, como "Banco" ou "Sim". Quando ele vê
   uma delas, o movimento mais próximo fica 0,2 mais parecido com esse sinal. É uma pista, e não uma resposta.
5. **O que costuma vir junto** (`libras-context.json.gz`): quantas vezes um sinal segue outro em 113 mil frases. Metade
   do peso vai para os sinais das listas de atendimento do projeto. A conta usa a sequência inteira: um sinal confirmado
   muda as opções dos vizinhos.
6. **Como esta pessoa sinaliza**: o que ela confirmou vale como exemplo, com 0,05 de vantagem na semelhança.
7. **Frase em português** (`LibrasSentenceComposer`): só regras, explicadas [abaixo](#a-frase-em-português).

O código do servidor está em `LibrasSignReader` e `LibrasSignConversation`. O de treino, em `tools/`, tem a mesma
lógica, conferida por redes minúsculas em `tests/SignBridge.Tests/Fixtures`.

### Nomes e sentidos

Cada sinal tem um nome, um texto em português e outro em inglês, em `tools/sign_names.tsv`.

- Nomes que querem dizer a mesma coisa são um sinal só, e os movimentos de todos são exemplos dele. "Comprar" e "comprar
  com dinheiro", por exemplo. A lista está em `tools/joined_sign_names.json`.
- Quando sinais diferentes têm a mesma palavra, um aviso entre parênteses diz qual é: "abrir (porta)". Ele aparece nas
  opções e na busca, e nunca na mensagem.
- A palavra mostrada é a que as pessoas mais usam nas frases do VLibrasBD, e não a forma do dicionário do avatar.
- As gravações do Libras Signbank levam o nome do sentido que mostram: a de "quarto" é a do cômodo, e não a de "quarto
  lugar" (`SENSES`, em `tools/extract_signbank.py`).

### A frase em português

O servidor só usa regras, em `src/SignBridge.Nlp`. Elas põem as palavras na ordem do português, escolhem a pessoa e o
tempo do verbo, completam artigos e preposições e reconhecem perguntas, pedidos e agradecimentos:

| Sinais | Frase |
| --- | --- |
| `BANCO EU IR AMANHÃ` | Eu vou para o banco amanhã. |
| `VOCÊ FILHO QUANTIDADE` | Quantos filhos você tem? |
| `POR_FAVOR REPETIR DEVAGAR` | Por favor, repita devagar. |
| `OBRIGADO 2S_AJUDAR_1S` | Obrigado por me ajudar. |
| `REMÉDIO EU PRECISAR` | Eu preciso de remédio. |

O que as regras não cobrem fica como foi sinalizado, e a frase nunca diz mais do que os sinais. O que cada palavra é
(uma ação, um lugar, uma pessoa) está em `portuguese-words.txt`, tirado de um dicionário do português e conferido com 142
mil frases montadas com cada um dos sinais.

As regras foram escritas depois de ler o que elas faziam com 26.112 frases de conversa do VLibrasBD, que pessoas
escreveram nas duas línguas. Outras 2.801 ficaram separadas para a medida:

| 2.801 frases de conversa | Palavras iguais às da pessoa | Iguais em qualquer forma da palavra | Pares de palavras vizinhas iguais | Frases inteiras iguais |
| --- | ---: | ---: | ---: | ---: |
| Os sinais, um depois do outro | 50% | 67% | 31% | 0,5% |
| A frase montada | **61%** | **72%** | **44%** | **10%** |

Uma ideia pode ser dita de muitos jeitos, então nem toda diferença é um erro: "Você me ajuda?" conta como diferente de
"Pode me ajudar?". Os números são a medida F1. Nenhuma pessoa fluente em Libras revisou as frases.

Em inglês, para quem usa ASL do outro lado, a mensagem ainda é uma palavra depois da outra.

### Na sala de conversa

Na sala, cada pessoa está no seu aparelho, e um erro da leitura chegaria à outra como se fosse a fala de quem sinalizou.
Por isso o que a câmera lê volta **só para quem sinalizou**, no quadro "Sua mensagem em Libras":

- As perguntas são as mesmas do tradutor. O sinal sem resposta não vai na mensagem.
- Se nada foi pergunta, a mensagem vai sozinha depois de 3 segundos. Dá tempo de ler e apagar. Um toque no quadro para a
  contagem, e "Enviar sozinho quando não houver dúvida" a desliga.
- A pessoa pode continuar sinalizando enquanto a mensagem sai: o que vier depois entra na seguinte.
- A outra pessoa recebe a mensagem escrita, com o aviso "Tradução automática", e pode ouvi-la em voz alta.
- Se a conexão cai, o que já foi decidido continua no quadro.
- O texto sai na língua de quem recebe. Quando a outra pessoa usa ASL, quem sinaliza em Libras também vê as opções em
  inglês.

O código do site está em `frontend/src/app/room/signed-message.ts`, e o do servidor, em `BilingualRoomCoordinator`.

O caminho de volta, do português escrito ou falado para os sinais do avatar, está em
[Sinais do avatar 3D](../avatar-signs.md#na-sala-de-conversa).

## Dados

| Fonte | O que tem | Para quê | Licença |
| --- | --- | --- | --- |
| Sinais do avatar (VLibras, LAViD-UFPB) | 10.811 movimentos, 3.658 deles usados no treino | lista e treino | GPL-3.0 |
| [Libras Signbank](https://signbank.libras.ufsc.br) (UFSC) | 3.013 vídeos de 2.429 sinais | lista e treino | CC BY-NC-SA 4.0 |
| [Synae](https://doi.org/10.5281/zenodo.20724652) | 216 gravações, 208 sinais, 9 pessoas | lista, treino e teste | CC BY 4.0 |
| [MINDS-Libras](https://doi.org/10.5281/zenodo.2667329) | 500 gravações, 20 sinais, 12 pessoas | lista, treino e teste | CC BY 4.0 |
| [SignEdu-LIBRAS](https://doi.org/10.5281/zenodo.24954075) | 283 gravações, 12 cumprimentos, 1 pessoa | lista, treino e teste | CC BY 4.0 |
| [LIBRAS-EQT-UECE](https://doi.org/10.5281/zenodo.21398895) | 1.359 gravações de 45 palavras e 1.429 de frases, 5 pessoas | lista, treino e teste | CC BY-NC 4.0 |
| [LSFB](https://lsfb.info.unamur.be) (Bélgica) | conversas com 116.599 sinais, 99 pessoas | só treino | CC BY-NC-SA 4.0 |
| [SWL-LSE](https://doi.org/10.5281/zenodo.13691887) (Espanha) | 7.446 gravações, 294 sinais | só treino | CC BY 4.0 |
| [BIM-SIGN](https://doi.org/10.5281/zenodo.21631884) (Malásia) | 15.227 gravações, 117 sinais | só treino | CC BY-NC 4.0 |
| [USL](https://doi.org/10.5281/zenodo.24916763) (Paquistão) | 1.607 gravações, 33 sinais | só treino | CC BY 4.0 |
| [VLibrasBD](https://doi.org/10.17632/ryj88ckjww.2) (LAViD-UFPB) | 113 mil frases em português com os sinais | contar quais sinais vêm juntos | CC BY-SA 4.0 |

As línguas de sinais de outros países não acrescentam sinais à lista. Com elas a rede aprende como duas pessoas fazem o
mesmo sinal, em casa, na frente da webcam, e como a mão sai de um sinal e chega ao outro no meio de uma conversa. Não há
conjunto aberto assim em Libras.

De onde vêm os exemplos dos 10.940 sinais: 8.418 têm só o avatar, 542 só o Signbank e 1.686 os dois. Só 294 têm
gravações de outras pessoas, e em 31 deles elas vêm só do meio de frases. São 14.752 exemplos: um por pessoa e movimento,
e mais um quando ela também fez o sinal dentro de uma frase.

O SignEdu-LIBRAS só traz a mão principal, e os braços vêm sem profundidade. Por isso ele é um teste mais difícil do que
a câmera do site.

Os dados ficam fora do Git (`tools/data/` é ignorado). No repositório entram só os três arquivos do modelo e os textos
de cada sinal, em `tools/sign_names.tsv`. Esses textos foram escritos a partir do nome de cada sinal e **ainda não foram
revistos por uma pessoa fluente em Libras**.

## Treino

A rede aprende uma coisa só: se dois movimentos são o mesmo sinal. Em cada passo ela recebe 200 pares de gravações e
precisa achar o par de cada uma no meio de todas as outras. Metade dos pares é de Libras: duas pessoas fazendo o mesmo
sinal ou, quando só há uma gravação, a mesma gravação com o corpo, as mãos, a câmera, o ritmo e o caminho da mão
mudados. Sinais parecidos entram juntos no mesmo passo. A outra metade vem das conversas belgas (30%) e das webcams
(20%).

Nomes iguais nem sempre são o mesmo sinal: o avatar e as pessoas usam muitas vezes variantes diferentes. O VACINA das
gravações, por exemplo, se parece mais com o INJEÇÃO do avatar, e o BARULHO, com o SOM. Um primeiro treino, sem os pares
entre o avatar e as pessoas, decide quais gravações com o mesmo nome têm o mesmo movimento (`train_sign_matcher.py
look`). Só essas formam pares no treino final.

Cada rede leva 4.000 passos, cerca de 40 minutos em um núcleo, e a versão publicada usa duas lado a lado. Cada exemplo
da lista é a média entre a gravação e 8 variações dela.

A versão 2026.12.9 usa as mesmas redes de comparação da 2026.12.6. Um sinal novo não precisa de treino: a rede já sabe
comparar dois movimentos, e basta um exemplo dele na lista.

### Frases feitas sem parar

Dentro de uma frase o sinal é mais rápido, começa onde o anterior terminou e acaba a caminho do seguinte. As gravações de
um sinal sozinho não mostram isso. O LIBRAS-EQT-UECE tem 1.429 gravações de frases inteiras, mas não diz quando cada
sinal foi feito. `cut_sentence_signs.py` descobre: o leitor de frases, que conhece essas frases, diz mais ou menos onde
está cada sinal, e a rede de corte diz onde ele começa e termina. Saem 3.744 recortes de 77 sinais, usados de dois
jeitos:

- **A rede de corte treina com essas frases** (30% dos exemplos), além das conversas belgas (30%) e das gravações de um
  sinal só postas em fila (40%). Antes ela nunca tinha visto uma frase em Libras.
- **Os recortes entram na lista como exemplos**, ao lado do sinal feito sozinho pela mesma pessoa. As redes de comparação
  ainda não treinaram com eles.

## Resultados

Todos os números são de sinais e de pessoas que a rede não viu no treino, procurados na lista inteira de 10.940. Cada
sinal pesa o mesmo, tenha quantas gravações tiver. As partes medidas com a lista anterior, de 4.794 sinais, dizem isso.

### Um sinal, sem nada antes

O que mais pesa é quantos exemplos o site tem do sinal.

| Exemplos do sinal na lista | Sinais testados | 1ª opção | Entre 4 | Entre 12 |
| --- | ---: | ---: | ---: | ---: |
| Só o avatar ou o Signbank, em sinais das listas de atendimento | 226 | 27% | 51% | 65% |
| O mesmo, se esses sinais não estivessem nas listas | 226 | 9% | 23% | 40% |
| Também uma outra pessoa: LIBRAS-EQT-UECE | 41 | 59% | 89% | 95% |
| Também uma outra pessoa: MINDS-Libras | 20 | 66% | 89% | 98% |
| Também uma outra pessoa: SignEdu-LIBRAS | 10 | 32% | 55% | 66% |
| Também 4 outras pessoas: LIBRAS-EQT-UECE | 41 | 78% | 97% | 99% |
| Também 11 outras pessoas: MINDS-Libras | 20 | 91% | 100% | 100% |

A primeira linha é o caso da maior parte da lista em um atendimento. A segunda é o de um sinal fora do assunto.

### Numa conversa

Só com o exemplo do avatar ou do Signbank.

| O que já se sabe | Sinais testados | 1ª opção | Entre 4 | Entre 12 |
| --- | ---: | ---: | ---: | ---: |
| Nada | 205 | 28% | 52% | 67% |
| O sinal anterior | 205 | 36% | 55% | 69% |
| O anterior e o seguinte | 205 | 37% | 60% | 75% |
| Frase inteira de 2 a 8 sinais, sem nenhuma resposta | 114 | 29% | 54% | 68% |
| A mesma frase, respondendo cada sinal antes do próximo | 114 | 36% | 58% | 71% |
| **A mesma pessoa, pela segunda vez no mesmo sinal** | 65 | **92%** | **97%** | **98%** |

É a última linha que faz a conversa andar: a pessoa responde uma vez por sinal, e não a cada vez. Ter ensinado outros 12
sinais não atrapalha os que ela ainda não fez (35%, 54% e 68%).

### Quando o site não pergunta

Um sinal entra direto na mensagem com pelo menos 90% de certeza **e** se foi gravado sozinho por duas ou mais pessoas (76
sinais) ou se esta pessoa já o confirmou. Sem a segunda condição, de cada 10 sinais que entravam direto na primeira vez,
de 1 a 3 estavam errados. Quem só fez o sinal no meio de uma frase não conta: em frases feitas sem parar, contar essas
pessoas deixava entrar 1 sinal certo e 2 errados a mais em cada 100.

| O sinal feito | Entra direto e certo | Entra direto e errado |
| --- | ---: | ---: |
| Só o avatar ou o Signbank o mostram: o site sempre pergunta | 0% | 1% a 2% |
| Gravado por várias pessoas | 26% a 48% | 0,6% a 0,9% |
| Já confirmado por esta pessoa | 76% | 0,1% |
| No meio de uma frase feita sem parar | 8% | 2% |

O que entra direto aparece marcado, e a pessoa pode trocar. A tabela não conta a pista do leitor de frases, que vem a
seguir.

### Os dois modelos juntos

O leitor de frases conhece poucos sinais, com muitas gravações de cada um. Nesses ele acerta mais do que a lista, mas toma
muitos dos outros por um deles: PRIMA virava "Ainda", e CONTA BANCÁRIA, "Banco". Antes, uma frase de um sinal só ia direto
para a mensagem, e os sinais feitos antes e depois dela se perdiam. Agora ela é uma pista na escolha do sinal.

| O que a pessoa fez | | Direto e certo | Direto e errado | Pergunta, com o certo entre 4 | Pergunta, sem ele | Nada |
| --- | --- | ---: | ---: | ---: | ---: | ---: |
| De 2 a 5 sinais seguidos: os que o leitor de frases conhece (1.280) | antes | 59% | 5% | 13% | 4% | 19% |
| | agora | 55% | 4% | 32% | 8% | 1% |
| De 2 a 5 sinais seguidos: os outros (1.227) | antes | 2% | 14% | 23% | 21% | 40% |
| | agora | 2% | 5% | 45% | 41% | 8% |
| Um sinal sozinho que ele conhece (997) | antes | 67% | 4% | 25% | 3% | 0% |
| | agora | 63% | 3% | 31% | 3% | 0% |
| Um sinal sozinho que ele não conhece (1.305) | antes | 3% | 12% | 47% | 29% | 9% |
| | agora | 3% | 4% | 53% | 32% | 9% |

São 720 sequências, montadas com gravações de um sinal só, e 2.302 sinais sozinhos. Nenhum dos dois modelos foi treinado
com a pessoa que sinaliza. O corte e a contagem de sinais vizinhos são os da lista de 4.794 sinais. A vantagem de 0,2
foi escolhida com essas mesmas gravações, mas entre 0,15 e 0,2 o resultado quase não muda.

### Nem todo movimento é um sinal

| Semelhança mínima para perguntar | 0,4 | **0,5** | 0,55 | 0,6 |
| --- | ---: | ---: | ---: | ---: |
| Um sinal gera pergunta | 100% | **98%** | 93% | 85% |
| Mãos que só sobem e descem geram pergunta | 42% | **38%** | 29% | 16% |

O que segue foi medido com o corte anterior e a lista de 4.794 sinais.

O que fica abaixo do limite faz pouca falta: ali, o sinal certo só estava entre as 4 opções uma vez em cada cinco.

Quem só assiste ao que a outra pessoa sinaliza recebe cerca de uma pergunta a cada dois minutos. São 120 minutos de 9
pessoas das conversas belgas que ficaram fora do treino, nos trechos de 10 segundos ou mais sem nenhum sinal anotado.

### Vários sinais seguidos

**Frases de verdade.** São 628 gravações de frases do LIBRAS-EQT-UECE feitas sem parar, com 1.708 sinais da lista. Nem a
rede de corte, nem a de comparação, nem os exemplos da lista vêm da pessoa que fez a frase, ou de outra pessoa fazendo a
mesma frase.

| | Corte de antes (2026.12.1) | Corte atual (2026.12.2) |
| --- | ---: | ---: |
| Sinais que saem do corte e da junção como um só | 57% | **86%** |
| O certo é a 1ª opção / entre 4 / entre 12: só exemplos de sinais feitos sozinhos | 15 / 24 / 29% | 24 / 33 / 41% |
| O mesmo, com os recortes de outras frases na lista | 18 / 31 / 38% | 29 / 47 / 54% |
| O mesmo, com a ajuda dos sinais em volta, como no site | 16 / 31 / 37% | **30 / 44 / 52%** |

O sinal que o corte perde conta como errado. Do que sai do corte, 84% é um dos sinais que a pessoa fez, e o resto são
movimentos entre dois sinais ou um sinal lido em dois pedaços, que também viram pergunta. São frases curtas, de 1 a 6
sinais, ditas a pedido e sobre energia elétrica. **Uma conversa espontânea em Libras ainda não foi medida**, porque não há
nenhuma marcada sinal por sinal em dados abertos.

- Nas conversas belgas que ficaram fora do treino, 74% dos começos de sinal são achados, e 67% dos achados estão certos,
  como com o corte de antes.
- Dos 1.294 sinais em Libras feitos sozinhos, 1.221 (94%) saem do corte e da junção como um sinal só.
- O site pergunta quando a pessoa [para de sinalizar](libras-sequence.md#quando-a-pessoa-para-de-sinalizar). Quem segue
  sem parar é lido em partes, a cada 16 segundos, e o último sinal de cada parte espera pela seguinte. Antes, o que passava
  de 16 segundos se perdia.
- **O que a pessoa sinaliza junto com uma frase conhecida de dois sinais ou mais, sem parar, se perde.** O site mostra só
  a frase. Ler também o resto acharia o sinal feito antes da frase em 6% a 39% das vezes e o feito depois em 40% a 62%,
  mas faria uma pergunta falsa em 13% a 30% das frases que vêm sozinhas. Por isso ficou de fora.

### O que a sala envia sozinha

Antes, a sala enviava direto o que o leitor de frases reconhecia, sem mostrar a quem sinalizou. Em 240 falas montadas,
cada uma com um nome soletrado e até 3 sinais em volta:

| | Antes | Agora |
| --- | ---: | ---: |
| Falas em que algo foi enviado sem perguntar | 117 | 4 |
| Falas em que o site pergunta antes de enviar | 0 | 237 |

O que era enviado estava quase sempre errado, como "Sim." ou "Bala". Das 4 de agora, 3 têm uma frase errada e em 1 falta
um sinal.

Em 2.160 falas de pessoas que ficaram fora do treino, com os 3 segundos de espera e a lista de 4.794 sinais:

| A pessoa fez | Falas | Enviadas sozinhas | Inteiras e certas | Certas, faltando um sinal | Com algo errado |
| --- | ---: | ---: | ---: | ---: | ---: |
| Um sinal ou uma frase que o site conhece | 720 | 507 | 471 | 0 | 36 |
| Uma frase conhecida e outros sinais, antes ou depois | 360 | 189 | 1 | 157 | 31 |
| Vários sinais, conhecidos ou não | 1.080 | 114 | 24 | 41 | 49 |

Parte do que conta como errado diz quase o mesmo ("Eu desejo minha luz de volta" vira "Eu quero minha energia de volta").
Outra parte muda o sentido: "Dia 15" vira "Dia 1º". É para esses casos que a mensagem espera 3 segundos na tela.

### Computadores lentos e pessoas canhotas

| As mesmas gravações | Entre 4, só o avatar ou o Signbank | Entre 4, com gravações de outras pessoas |
| --- | ---: | ---: |
| Como foram gravadas, a 15 quadros por segundo | 53% | 93% |
| A 5 quadros por segundo | 53% | 91% |
| Espelhadas, como as de uma pessoa canhota | 51% | 89% |

Medido com a lista de 4.794 sinais. Depois de alguns sinais com uma mão só, o servidor sabe que a pessoa é canhota e lê
no espelho também os sinais de duas mãos. A última linha é de antes disso.

### Comparação com a versão anterior

| | 2026.12.8 | 2026.12.9 |
| --- | ---: | ---: |
| Em frases de verdade, sinais que saem do corte como um só | 57% | 86% |
| Em frases de verdade, o certo entre 4 | 24% | 44% |
| Entre 4, só com o avatar ou o Signbank | 51% | 51% |
| Entre 4, com exemplo de uma outra pessoa: LIBRAS-EQT-UECE | 89% | 89% |
| Entre 4, com exemplo de uma outra pessoa: MINDS-Libras | 85% | 89% |
| Entre 4, a mesma pessoa pela segunda vez | 96% | 97% |
| Pergunta quando as mãos só sobem e descem | 39% | 38% |

Na troca anterior, da 2026.12.6 para a 2026.12.8, a lista foi de 4.794 para 10.940 sinais. Ela passou a ter 92% dos sinais
usados nas frases de conversa do VLibrasBD (eram 83%) e 88% dos de todas as frases (eram 70%), e o acerto caiu no máximo
3 pontos. O que costuma ser dito pesa na escolha: um sinal raro só aparece na frente de um comum quando o movimento é bem
mais parecido.

O que foi testado e não melhorou: uma rede mais larga, descontar os sinais que se parecem com tudo e exigir que a opção
mais provável fosse também a mais parecida.

## Custo no servidor

Tempo de processador em um núcleo inteiro desta máquina de testes. O plano atual do servidor tem um décimo de núcleo, e
lá os tempos são cerca de 10 vezes maiores.

| Passo | Tempo |
| --- | ---: |
| Ler 14 sinais feitos em 15 segundos, letras soletradas incluídas | 50 a 70 ms |
| Juntar mais um sinal à conversa, mesmo com 30 já feitos | 1 a 5 ms |
| Guardar a resposta da pessoa e refazer a frase | 5 a 13 ms |
| Carregar os três arquivos ao iniciar | 0,5 a 1 s |

A leitura leva o mesmo tempo que com 4.794 sinais. A lista maior dobraria a parte mais lenta da comparação, que era
separar os exemplos de cada sinal. Agora os sinais com o mesmo número de exemplos ficam juntos no arquivo, e essa parte
quase some. O servidor usa cerca de 50 MB a mais de memória.

O servidor faz uma leitura vazia ao iniciar (`LibrasSignWarmUp`), porque a primeira demora cinco vezes mais.

## Como foi testado

- Cada treino de teste deixou de fora metade dos sinais e metade das pessoas (`--fold`). As tabelas só usam gravações de
  um sinal que ficou de fora, feitas por uma pessoa que ficou de fora. Os sinais do Synae e do SignEdu são quase todos
  de uma pessoa só, e nesse caso só o sinal ficou de fora.
- As gravações passam pelos mesmos passos do site: corte, junção, comparação com a lista inteira e contexto. As que o
  corte não viu como um sinal só ficam fora das tabelas e são contadas à parte.
- A contagem de sinais vizinhos vem de nove décimos das frases, e os lugares em que os sinais são testados, do outro
  décimo.
- Nas frases de verdade, quem marcou onde está cada sinal foi o próprio leitor de frases do site. Uma pessoa não conferiu.
- O servidor e o programa de treino dão a mesma resposta, até a terceira casa, com as redes minúsculas de
  `tests/SignBridge.Tests/Fixtures`.

**O que não foi testado:** pessoas surdas usando o site, conversas espontâneas em Libras e os 8.418 sinais que só o
avatar mostra. Para esses não há gravação de ninguém, e o acerto pode ser menor do que o das tabelas.

## Como desligar

`SIGNBRIDGE_LIBRAS_SIGNS=off` desliga a leitura sinal por sinal e deixa só a leitura de frases, sem novo deploy. A
versão em uso aparece em `/health`, em `onnx.librasSigns`.

## Reprodução

Na pasta `tools`, com os conjuntos baixados. `clips` são os sinais em JSON que `avatar_signs/build.py` baixa, `sinais` é
a pasta que `sign_clips.py` monta e `gloss.csv` é o VLibrasBD.

    # Coordenadas. As do LIBRAS-EQT-UECE (world.npz) e as do MINDS-Libras saem dos comandos de libras-sequence.md.
    python extract_avatar_landmarks.py clips avatar.glb signs.npz
    python extract_open_signs.py synae videos_synae holistic_landmarker.task synae.npz
    python extract_open_signs.py signedu deteccoes_videos.pkl signedu.npz
    python extract_signbank.py holistic_landmarker.task signbank.npz --workers 4
    python extract_foreign_signs.py lsfb lsfb sinais
    python extract_foreign_signs.py swl MEDIAPIPE.zip ANNOTATIONS.zip swl.npz
    python extract_foreign_signs.py bim keypoints_258.zip metadata.zip bim.npz
    python extract_foreign_signs.py usl usl.zip usl.npz
    # Onde cada sinal começa e termina
    python train_sign_splitter.py train corte-a.pt sinais
    python sign_clips.py sinais corte-a.pt minds.npz synae.npz signedu.npz signbank.npz world.npz swl.npz bim.npz usl.npz --avatar signs.npz
    python train_sign_splitter.py train corte-b.pt sinais --start corte-a.pt --libras avatar signbank synae minds signedu
    # O mesmo com as frases feitas sem parar: dois treinos de teste e o publicado
    python cut_sentence_signs.py sinais corte-b.pt ../models/libras-sequence.onnx world.npz
    python train_sign_splitter.py train corte-0.pt sinais --start corte-b.pt --sentences --libras avatar signbank synae minds signedu --fold 0
    python train_sign_splitter.py train corte-1.pt sinais --start corte-b.pt --sentences --libras avatar signbank synae minds signedu --fold 1
    python train_sign_splitter.py train corte.pt sinais --start corte-b.pt --sentences --libras avatar signbank synae minds signedu
    python train_sign_splitter.py export corte.pt ../models/libras-segments.onnx --version 2026.12.2
    # Com o que cada sinal se parece: dois treinos de teste, os sinais iguais e parecidos, e os dois treinos publicados.
    # As redes publicadas treinaram sem sinais/sentences.*, que só entrou na lista.
    python train_sign_matcher.py train run/primeiro-0.pt sinais --fold 0
    python train_sign_matcher.py train run/primeiro-1.pt sinais --fold 1
    python train_sign_matcher.py look iguais.json sinais --runs run/primeiro-0.pt run/primeiro-1.pt
    python train_sign_matcher.py train run/teste-0.pt sinais --alike iguais.json --steps 4000 --fold 0
    python train_sign_matcher.py train run/teste-1.pt sinais --alike iguais.json --steps 4000 --fold 1
    python evaluate_sign_matcher.py sinais gloss.csv --runs run/teste-0.pt run/teste-1.pt --splitters corte-0.pt corte-1.pt
    python train_sign_matcher.py train run/a.pt sinais --alike iguais.json --steps 4000 --seed 0
    python train_sign_matcher.py train run/b.pt sinais --alike iguais.json --steps 4000 --seed 1
    python train_sign_matcher.py export ../models/libras-signs.onnx sinais --runs run/a.pt run/b.pt --version 2026.12.9
    # O que costuma vir junto
    python count_sign_pairs.py gloss.csv ../models/libras-signs.onnx ../models/libras-context.json.gz --version 2026.12.2

**Gravações feitas no site** entram com `contributed_recordings.py --signs`, que monta o `contributed.npz` para
`sign_clips.py` ([GRAVACOES.md](../GRAVACOES.md#do-site-para-o-treino)). Depois basta o comando `export` acima. Elas não
entram nas tabelas de resultados: um sinal confirmado no Tradutor é um que o site já tinha achado, então o acerto
pareceria maior do que é.

**Para acrescentar um sinal** não é preciso treinar. Basta a gravação de uma pessoa em um dos conjuntos, o texto do
sinal em `sign_names.tsv` e os dois últimos comandos. Depois, `avatar_signs/recording_list.py` refaz a lista da página de
gravação. Gravações de mais pessoas são o que mais melhora um sinal: veja a
tabela.

## Licenças

Os três arquivos **só podem ter uso não comercial**. Em 22/12/2026 o responsável confirmou que o projeto não é
comercial. Se isso mudar, retire os arquivos ou obtenha autorização dos autores.

- `libras-signs.onnx` e `libras-segments.onnx`: CC BY-NC-SA 4.0, como pedem o Libras Signbank e o LSFB. Os exemplos
  tirados do avatar continuam GPL-3.0. O arquivo guarda números calculados pela rede, e nenhuma gravação.
- `libras-context.json.gz`: CC BY-SA 4.0, como o VLibrasBD. Guarda só contagens, e nenhuma frase.

Os autores estão nos dados de cada arquivo, na página inicial e no Tradutor. Citação pedida pelo Signbank: Quadros, R.
*Libras Signbank*. Versão 2.0. 2023.
