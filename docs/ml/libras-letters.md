# Nomes e palavras soletradas em Libras

Data: 23/12/2026. Arquivo: `models/libras-letters.onnx`.

## O que faz e o que não faz

Nomes de pessoas, ruas, cidades e empresas quase sempre são **soletrados**: uma mão só, uma letra depois da outra. O site
acha esse trecho no meio dos sinais e pergunta **"Qual palavra você soletrou?"**, com as 3 palavras mais parecidas de uma
lista de 1.883 nomes, sobrenomes, lugares, bancos e siglas.

- Se a palavra não está na lista, a pessoa escreve. As letras que o site leu também aparecem como opção.
- A palavra entra na frase como se escreve: `MEU NOME G-A-B-R-I-E-L` vira "Meu nome é Gabriel."
- A palavra soletrada nunca vai para o treino, porque pode ser o nome de alguém.
- **Números não são lidos.** Um telefone ou um CPF feito com a mão raramente é tomado por uma palavra (14 em 200 nos
  testes), mas também não vira um número na mensagem. É melhor digitar.
- **Palavras de 1 ou 2 letras não são lidas.** As que já viraram um sinal rápido, como PAI, SOL e OI, estão na
  [lista de sinais](libras-signs.md).

**A leitura letra por letra tem erros.** De uma pessoa que o site nunca viu, cerca de 3 em cada 10 letras saem erradas,
faltam ou sobram. Por isso ele compara com a lista e sempre pergunta. Nenhuma pessoa surda testou ainda.

## Como funciona

1. **Que letra é feita em cada quadro** (`libras-letters.onnx`): uma rede de 1,6 milhão de parâmetros olha a forma da
   mão, para onde ela aponta e como se move, e dá a chance de cada letra, de cada algarismo e de nenhum dos dois.
2. **Onde há uma palavra**: três letras ou mais, com menos de 1 segundo entre uma e outra e pouca dúvida de que são letras.
   Muitos algarismos têm a forma de uma letra, e na mão de uma pessoa nova a rede confunde os dois. Por isso as palavras
   são lidas como se não houvesse algarismos. Eles só servem para dizer que o trecho é um número, quando passam de 70% do
   que foi feito.
3. **Que palavra é**: para cada palavra da lista, a chance de alguém fazer aquelas letras, nessa ordem, naqueles quadros.
   Assim uma letra errada ou perdida quase não atrapalha.
4. **O resto do trecho** continua sendo lido [sinal por sinal](libras-signs.md).

O código do servidor está em `LibrasLetterReader`, `LibrasSignReader` e `SpelledText`. O de treino, em `tools/`, usa as
mesmas regras, conferidas por uma rede minúscula em `tests/SignBridge.Tests/Fixtures`. A lista de palavras é
`tools/spelled_words.txt`.

## Dados

Não achamos um conjunto aberto de pessoas soletrando em Libras. Os alfabetos da Espanha e da Bélgica têm a maior parte
das letras iguais às nossas, e as diferentes são aprendidas à parte, para não se misturarem.

| Fonte | O que tem | Licença |
| --- | --- | --- |
| [LSE-FS-UVigo](https://doi.org/10.5281/zenodo.15797079) (Espanha) | 2.985 palavras soletradas por 42 pessoas | CC BY 4.0 |
| [LSFB](https://lsfb.info.unamur.be) (Bélgica) | 940 palavras soletradas no meio de conversas, por 80 pessoas | CC BY-NC-SA 4.0 |
| [LIBRAS-EQT-UECE](https://doi.org/10.5281/zenodo.21398895) | CONTA e CPF soletrados 55 vezes por 5 pessoas, e 5.107 frases sem letras | CC BY-NC 4.0 |
| [Synae](https://doi.org/10.5281/zenodo.20724652) | o alfabeto de Libras por uma pessoa, e sinais | CC BY 4.0 |
| Sinais do avatar (VLibras, LAViD-UFPB) | o alfabeto, os algarismos e 50 palavras soletradas | GPL-3.0 |
| [ASLNow!](https://huggingface.co/datasets/sid220/asl-now-fingerspelling) (Estados Unidos) | 1.070 fotos de 14 letras iguais às de Libras | MIT |
| As da [lista de sinais](libras-signs.md#dados) | sinais sem letras, para a rede saber o que não é soletrar | várias |

Onde cada palavra e cada algarismo de Libras aparece nesses conjuntos está em `tools/spelled_in_libras.tsv`, achado e
conferido no olho.

## Treino

A maior parte dos exemplos é **montada**: as letras de uma palavra, cada uma recortada da gravação de alguém, passam uma
para a outra na mão de uma pessoa só, de 2 a 6 letras por segundo, com pedaços de sinais antes e depois. Os outros são de
verdade: palavras soletradas na Espanha, na Bélgica e no Brasil, números, e conversas sem nenhuma letra.

Duas armadilhas, para quem treinar de novo:

- **Quem só aparece soletrando** ensina a rede a ver letras em tudo o que essa pessoa faz. O primeiro treino via palavras
  em 8% das frases do LIBRAS-EQT-UECE. Agora as frases dessas pessoas também entram, sem letras.
- **Quem só aparece fazendo sinais** ensina o contrário: a rede deixa de ver as letras dela. Um nome soletrado por uma
  pessoa assim ficava entre as 3 opções em 54% das vezes. Agora metade das palavras montadas é feita com a mão de quem só
  sinaliza, e quem fica de fora de um teste fica de fora de tudo.

## Resultados

Tudo aqui é de pessoas que ficaram **inteiramente** de fora do treino.

| Palavras da lista | Quantas | Achou a palavra | A certa em 1º | A certa entre as 3 |
| --- | ---: | ---: | ---: | ---: |
| Nomes, de 2 a 4 letras por segundo | 200 | 95% | 85% | 92% |
| Nomes, de 4 a 6 letras por segundo | 200 | 96% | 86% | 93% |
| Nomes no meio de uma conversa, com outros sinais | 240 | 92% | 88% | 91% |
| CONTA e CPF, soletradas de verdade por 2 pessoas | 19 | 19 | 18 | 18 |

**Os nomes são de uma pessoa só**, a do Synae, e foram montados com as letras que ela fez uma a uma, porque não há gravação
dela soletrando nomes. Só CONTA e CPF foram soletradas de verdade em Libras. Na terceira linha a conversa inteira passou pelo
código do servidor, e em volta dos nomes só 4 de 365 sinais se perderam.

| O que não é palavra | Quantos | Tomados por uma palavra |
| --- | ---: | ---: |
| Sinais sozinhos | 2.624 | 6 (0,2%) |
| Frases inteiras em Libras, sem letras | 2.042 | 17 (0,8%) |
| Números de 3 a 11 algarismos | 200 | 14 (7%) |

A forma da mão foi testada também com palavras soletradas de verdade em outros países, por pessoas de fora do treino e sem
ajuda de uma lista. Na Espanha, onde as pessoas soletram devagar, 10% de 7.642 letras saem erradas (23 pessoas).

O arquivo publicado aprendeu também com as pessoas dos testes, com o mesmo programa. Os números acima são da mesma volta do
treino em que ele foi guardado, a décima de 16. As voltas 12 e 14 deram o mesmo resultado, dentro do acaso.

### O que ainda atrapalha

- **Quem soletra muito rápido.** No meio das conversas belgas as pessoas fazem de 4 a 12 letras por segundo. A 15 quadros
  por segundo, sobram de 1 a 4 quadros por letra, e 58% das letras saem erradas (772 letras, 16 pessoas).
- **Nomes de 3 letras**, como Ana e Zoé: 8 de 22 não foram vistos, porque basta perder uma letra para sobrarem só duas.
- **Letras parecidas.** Na pessoa do teste, F sai como T, U como R, A como S e G como L.
- **Letras com poucas gravações**: G, H, J, K, Q, X e Ç vêm só do avatar e de uma pessoa, porque nos outros países são
  diferentes. As mais comuns, como A, E e O, vêm de mais de 90 pessoas.

## Custo no servidor

A rede lê um trecho de 5 segundos em 4 ms e um de 16 segundos em 11 ms, em um núcleo inteiro. Ela só roda quando a pessoa
para de sinalizar ou completa 16 segundos sem parar. Em 120 conversas simuladas, o servidor inteiro trabalhou 13% a mais.
A memória ficou quase igual, com 2 MB a mais. O arquivo tem 6,6 MB.

## Como desligar

`SIGNBRIDGE_LIBRAS_LETTERS=off` desliga a leitura de palavras soletradas, sem novo deploy. Sem a lista de sinais
(`SIGNBRIDGE_LIBRAS_SIGNS=off`) ela também não funciona. A versão em uso aparece em `/health`, em `onnx.librasLetters`.

## Reprodução

Na pasta `tools`, com os conjuntos baixados. `sinais` é a pasta que `sign_clips.py` monta, `signs.npz` são os sinais do
avatar e `world.npz` são as frases do LIBRAS-EQT-UECE ([comandos](libras-signs.md#reprodução)).

    python extract_spelling.py spanish RAW_KPS.zip letras
    python extract_spelling.py pictures asl_now letras
    python extract_spelling.py alphabet videos_synae holistic_landmarker.task letras
    # Ninguém anotou onde está cada letra. Uma primeira rede acha, e as letras recortadas montam as palavras da seguinte.
    python train_letter_reader.py train run/primeira.pt letras sinais signs.npz world.npz --epochs 8
    python train_letter_reader.py cut run/primeira.pt letras sinais world.npz
    # Teste, com pessoas de fora
    python train_letter_reader.py train run/teste.pt letras sinais signs.npz world.npz --leave-out SYNAE SIGNBANK "UECE 4" "UECE 5"
    python evaluate_letter_reader.py run/teste-10.pt letras sinais signs.npz world.npz
    # Arquivo publicado
    python train_letter_reader.py train run/todos.pt letras sinais signs.npz world.npz --everything
    python train_letter_reader.py export run/todos-10.pt ../models/libras-letters.onnx --version 2026.12.7

**Para acrescentar uma palavra** não é preciso treinar: basta escrevê-la em `spelled_words.txt` e repetir o último
comando.

## Licença

O arquivo **só pode ter uso não comercial** (CC BY-NC-SA 4.0), como pedem o LSFB e o LIBRAS-EQT-UECE. O que veio do avatar
continua GPL-3.0. Ele guarda só os pesos da rede e a lista de palavras, e nenhuma gravação.
