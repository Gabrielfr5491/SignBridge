# Do português para os sinais do avatar

Data: 24/12/2026. Arquivos: [`models/avatar-translation`](../../models/avatar-translation/README.md), versão 2026.12.1.

## O que faz e o que não faz

Antes, o avatar fazia um sinal para cada palavra, na ordem do português. Agora uma rede treinada com frases que pessoas traduziram escolhe os sinais e a ordem deles:

| Português | Antes | Agora |
| --- | --- | --- |
| Eu não posso comer camarão. | EU NÃO PODER COMER, e "camarão" só escrito | EU NÃO-PODER COMER CAMARÃO |
| Eu te ajudo. | AJUDAR | EU-AJUDAR-VOCÊ, um sinal só |
| Me avisa quando ele chegar. | AVISAR QUANDO ELE CHEGAR | QUANDO ELE CHEGAR VOCÊ-AVISAR-EU |
| Desculpa a demora, o médico já vai te atender. | DESCULPA DEMORAR MÉDICO JÁ IR TER ATENDER | DESCULPA DEMORAR MÉDICO JÁ ATENDER VOCÊ |
| O elevador está quebrado, use a escada. | ELEVADOR USAR ESCADA, e "quebrado" só escrito | ELEVADOR QUEBRADO USAR ESCADA |
| Eu nasci em 1988. | EU NASCER 1 9 8 8 | EU NASCER ANO 1 9 8 8 |
| Quanto custa essa blusa azul? | QUANTO CUSTAR AZUL, e "blusa" só escrito | QUANTO CUSTAR BLUSA AZUL |

- **Junta o "não" ao verbo** quando a Libras tem um sinal só (NÃO-PODER, NÃO-QUERER, NÃO-TER).
- **Faz o verbo andar entre as pessoas**: "eu te ajudo" vira um sinal, de mim para você.
- **Deixa de fora o que a Libras não sinaliza**, como artigos, "de" e "está".
- **Números** saem algarismo por algarismo, e **nomes de pessoas** são soletrados.

**Ainda não é a tradução de um intérprete.** Em frases de conversa, 85% dos sinais são os mesmos que as pessoas usaram, e 54% das frases saem com exatamente os mesmos sinais. Uma frase pode ter mais de uma tradução certa, então parte do que falta não é erro. As frases do VLibrasBD foram feitas para o avatar do VLibras, e as de atendimento foram escritas por nós. **Nenhuma pessoa surda revisou o resultado ainda.**

## Como funciona

1. **Preparar o texto.** Uma mensagem com várias frases é traduzida uma frase de cada vez. Acentos esquecidos são repostos ("voce", "nao"), e o jeito de escrever no celular vira o jeito que a rede conhece ("vc", "pfv", "n sei", "a gente").
2. **Que sinais cada palavra pode ter.** Uma lista já calculada (`lexicon.bin.gz`) diz, para 124.815 palavras e para expressões como "por favor" e "sala de espera", até 12 sinais que as pessoas usaram para ela ou que têm o nome dela no dicionário, e com que frequência. Só entram sinais que o avatar sabe fazer.
3. **Leitura da frase** (`reader.onnx`). A rede lê as palavras com os sinais possíveis de cada uma.
4. **Escolha, um sinal de cada vez** (`picker.onnx`). A cada passo ela aponta para um dos sinais possíveis, para a própria palavra, que então é soletrada, ou para o fim da frase. Como só pode apontar para o que está na lista, não inventa um sinal que não tem nada a ver com a frase. Três traduções são montadas ao mesmo tempo e fica a melhor.
5. **Conferência.** Uma regra diz o que nunca pode se perder: "não" e outras negações, números, nomes, palavras sem sinal e a palavra da pergunta. Se a primeira tradução perde uma delas, ou uma palavra que as pessoas quase sempre sinalizam, há uma segunda busca, mais larga, que insiste nela. Se nem assim, a frase é feita palavra por palavra, como antes. A rede também não pode negar o que a frase não nega.
6. **Rosto.** Perguntas com "qual", "quem", "onde", "quando", "quanto", "como" e "por que" franzem a testa, e as que se respondem com sim ou não levantam as sobrancelhas, como ensina o [material de Libras da UFSC](https://www.libras.ufsc.br/colecaoLetrasLibras/eixoFormacaoEspecifica/linguaBrasileiraDeSinaisII/assets/482/Lingua_de_Sinais_II_para_publicacao.pdf). A inclinação da cabeça, que faz parte dessas expressões, ainda não existe no avatar.

### Regras em volta da rede

A rede aprende com o que as pessoas fizeram. As regras cuidam do que muda o sentido da frase, e as medidas em "Resultados" já são com elas.

- **Quem faz e quem recebe.** As palavras em volta do verbo dizem a direção do sinal: "me avisa" é você para mim, "vou te avisar" é eu para você. A legenda embaixo do avatar só diz quem é quem quando a frase diz.
- **Pedidos e ordens** ("Preencha a ficha") não ganham um EU que ninguém disse.
- **Cada parte da frase guarda o seu "não"**: em "não toque, está quente", o que se nega é tocar.
- **O sinal do que acabou fica**: "o remédio acabou" não é o mesmo que "acabou tendo febre".
- **Palavras com dois sentidos** seguem as palavras vizinhas (`senses.txt`): "conta de luz" e "conta do banco" são sinais diferentes. Quando as vizinhas não dizem, banco, manga e ponto continuam perguntando qual é.

O código do servidor está em `src/SignBridge.Nlp`: `LibrasTranslator`, `LibrasSearch`, `LibrasSignChoices`, `LibrasMusts`, `LibrasVerbs`, `SentenceParts`, `PortugueseRewording`, `LibrasFace` e `TrainedTextToGlossSynthesizer`. O de treino está em `tools/libras_translation`. Os testes conferem que os dois separam as palavras, aplicam as regras e traduzem do mesmo jeito.

## Dados

| Fonte | O que tem | Licença |
| --- | --- | --- |
| [VLibrasBD](https://doi.org/10.17632/ryj88ckjww.2) (LAViD-UFPB) | 127.227 frases com os sinais escolhidos por pessoas; a maior parte é de textos do governo | CC BY-SA 4.0 |
| `service_sentences.txt` | 3.149 jeitos de falar em balcão, clínica, loja, banco, escola e no dia a dia, com os sinais, que geram 11.867 frases. Escritos por nós, na forma do VLibrasBD | do projeto |
| `expressions.txt` | 362 expressões de atendimento que o VLibrasBD quase não tem | do projeto |
| `senses.txt` | que palavras em volta dizem o sentido de uma palavra: 139 linhas, 22.387 combinações | do projeto |
| [Dicionário do VLibras](https://huggingface.co/datasets/PM-Monte/libras-livre-sinais) | os nomes dos sinais, e quais deles são o mesmo movimento | GPL-3.0 |
| [wordfreq](https://github.com/rspeer/wordfreq) | as palavras mais usadas do português | CC BY-SA 4.0 |

Um décimo das frases do VLibrasBD (12.707) só serve de teste, e a rede treinou com as outras 114.520. Frases que só mudam na pontuação ficam sempre do mesmo lado. As frases do teste também não entram na contagem de que sinais cada palavra pode ter.

## Resultados

Frases do teste, com os sinais que o avatar tem. Dois sinais são iguais quando o movimento é o mesmo. "Antes" é a tradução palavra por palavra que estava no site, contada do mesmo jeito.

| Frases | Quantas | Acertos antes | Acertos agora | Frases iguais antes | Frases iguais agora |
| --- | --- | --- | --- | --- | --- |
| Conversa | 1.424 | 64,7% | **85,2%** | 20,4% | **54,4%** |
| Outras (notícias, livros, enciclopédia) | 1.500 | 54,0% | **79,0%** | 12,1% | **32,1%** |
| Governo | 1.500 | 47,9% | **85,2%** | 3,4% | **36,3%** |

"Acertos" é a média harmônica entre quantos dos sinais das pessoas aparecem e quantos dos que aparecem são das pessoas (F1): 87,0% e 83,4% nas de conversa. Contando também a ordem, são 84,3%, 78,6% e 85,0%. "Frases iguais" são as que saem com exatamente os mesmos sinais.

Metade das frases do teste serviu para escolher as regras. **A tabela é só da outra metade, que nunca foi usada para escolher nada.** Em nenhuma das 4.424 frases faltou um "não", um número, um nome ou a palavra da pergunta.

As frases de atendimento escritas por nós não estão na tabela, porque quem escreveu as frases escreveu também as regras.

### O que ainda atrapalha

- **Ninguém que usa Libras todo dia revisou** as frases de atendimento, as expressões, os sentidos nem o resultado.
- **Palavras com dois sentidos sem regra** podem sair com o sinal errado: "eu toco violino" sai com o TOCAR de encostar.
- **O passado quase nunca é marcado**, porque as pessoas do VLibrasBD também quase não marcam. "Ontem" e "já" ajudam.
- **Palavras raras são soletradas**, e textos longos ou de governo perdem mais detalhes.
- **O avatar não usa o espaço** para mostrar quem é quem, não tem classificadores e não mexe a cabeça.

## Custo no servidor

Uma frase leva cerca de 8 ms de processador, contra 1,5 ms da tradução palavra por palavra. Com um décimo de processador, como no plano grátis do Render, isso dá perto de 0,1 segundo. A memória sobe cerca de 35 MB. São 12 MB de arquivos, lidos em 0,35 segundo quando o servidor liga. As frases repetidas ficam guardadas e não custam nada.

## Como desligar

`SIGNBRIDGE_LIBRAS_TRANSLATION=off` volta à tradução palavra por palavra, sem mudar o código. Sem os arquivos em `models/avatar-translation` acontece o mesmo. A versão em uso aparece em `/health`, em `onnx.librasTranslation`.

## Como corrigir

| O que está errado | Onde escrever | Precisa treinar? |
| --- | --- | --- |
| Uma expressão ("fora do ar") | `expressions.txt` | não |
| O sentido de uma palavra pelas vizinhas | `senses.txt` | não |
| Uma frase inteira | `service_sentences.txt`, com os sinais certos | sim, duas voltas curtas |

Quando não precisa treinar, basta repetir o último comando abaixo. Depois de mexer em `senses.txt`, compare a linha nova com o que as pessoas sinalizaram:

    python tools/libras_translation/check_senses.py --corpus gloss.csv "CONTA&BANCÁRIA"

Ele mostra em quantas frases a regra vale, em quantas as pessoas usaram aquele sinal e as frases em que não usaram. Um número baixo nem sempre é erro da regra, porque pode haver dois sinais certos.

## Reprodução

    pip install torch onnx onnxruntime numpy wordfreq simplemma
    # gloss.csv é o do VLibrasBD
    python tools/libras_translation/prepare_translation.py --corpus gloss.csv --out dados
    python tools/libras_translation/train_translation.py --data dados --out dados/model.pt
    # Depois de mudar frases: prepare outra vez em "novos" e continue da rodada anterior, em "dados"
    python tools/libras_translation/train_translation.py --data novos --out novos/model.pt --start dados --epochs 2 --rate 6e-4
    python tools/libras_translation/evaluate_translation.py --model dados/model.pt --lexicon dados/lexicon.pkl --pack models/avatar-signs/signs.json
    python tools/libras_translation/translate.py --model dados/model.pt --lexicon dados/lexicon.pkl "Você tem febre?"
    # Que sinais o avatar precisa saber (depois disso, refaça o pacote: docs/avatar-signs.md)
    python tools/libras_translation/avatar_signs.py --lexicon dados/lexicon.pkl --out tools/avatar_signs/translation_signs.txt
    # Arquivos do site
    python tools/libras_translation/export_translation.py --model dados/model.pt --lexicon dados/lexicon.pkl \
        --pack models/avatar-signs/signs.json --out models/avatar-translation --version 2026.12.1 \
        --examples tests/SignBridge.Tests/Fixtures/libras-translations.tsv

Uma volta do treino leva cerca de 7 minutos com 4 processadores, sem placa de vídeo. A rede publicada treinou do zero e depois em rodadas curtas de duas voltas, uma para cada leva de frases novas.

`compare_clips.py` compara os movimentos do dicionário e escreve em `different_movements.txt` os que têm o mesmo tamanho de arquivo, mas são sinais diferentes (RG e HIPOPÓTAMO). Rode-o quando o avatar ganhar sinais.

## Licença

Os arquivos de `models/avatar-translation` são **CC BY-SA 4.0**, como o VLibrasBD e as frequências do wordfreq. Os sinais do avatar continuam GPL-3.0. "VLibras" é só o nome do projeto de onde os dados vêm: o SignBridge não é o VLibras e não tem o endosso do LAViD, da UFPB nem do governo brasileiro.
