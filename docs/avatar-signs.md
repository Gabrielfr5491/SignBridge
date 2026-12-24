# Sinais do avatar 3D

Até dezembro de 2026 o avatar fazia poses inventadas por código: duas posições de braço por conceito e dedos só abertos ou fechados. Agora ele reproduz sinais reais de Libras, animados por especialistas do LAViD-UFPB para o dicionário do VLibras. Nenhum sinal novo foi "imaginado" por modelo.

Os sinais ainda não foram revisados por uma pessoa surda neste avatar. Por isso continuam com `PENDENTE_VALIDACAO`.

## O que existe

| Item | Quantidade |
| --- | --- |
| Sinais diferentes | 10.843 movimentos, com 16.886 nomes |
| Alfabeto e números | A a Z e 0 a 9 |
| Verbos com direção (eu → você, você → eu) | 40, como ajudar, dar, pedir, mostrar, ensinar e pagar |
| "Não" junto do verbo | 322 sinais, como NÃO_TER, NÃO_PODER e NÃO_QUERER |

São os sinais que as pessoas usaram ao traduzir frases para Libras, os das palavras mais comuns do português e os de atendimento.

A ASL ainda usa as poses geradas por código em `MvpClipLibraryGenerator`. As variantes `LIBRAS-BA` e `LIBRAS-SP` usam os sinais nacionais: as versões regionais anteriores também eram inventadas.

## Do texto ao sinal

1. Uma rede treinada escolhe os sinais de cada frase e a ordem deles: `TrainedTextToGlossSynthesizer`, explicado em [ml/libras-translation.md](ml/libras-translation.md). "Não", números, nomes e a palavra da pergunta nunca somem.
2. Se ela não consegue dizer a frase inteira, ou está desligada, a frase é feita palavra por palavra, na ordem do português: `RuleBasedTextToGlossSynthesizer` procura expressões ("bom dia") e depois palavras em `words.tsv` (13.146), e deixa de fora artigos, preposições, "ser", "estar" e verbos auxiliares.
3. Palavras ambíguas (banco, manga, ponto) usam o sentido indicado por outra palavra da frase ou pela escolha da pessoa.
4. Nomes de pessoas são soletrados. Uma palavra sem sinal nunca vira um sinal parecido: numa conversa (tradutor, ensaio e sala), ela também é soletrada, até 20 letras por frase.
5. Se nem assim dá para sinalizar tudo, a frase inteira fica só em texto, porque metade de uma frase diz outra coisa. Quem escreveu lê qual palavra não tem sinal.
6. A API entrega o clipe em `/api/clips/signs/{NOME}.glb`, montado na hora por `LibrasSignLibrary` e guardado em um cache de 48 MB.

A tradução ainda erra e não equivale à de um intérprete. As perguntas franzem a testa ou levantam as sobrancelhas, mas o avatar ainda não inclina a cabeça, não usa o espaço para mostrar quem é quem nem classificadores.

## No navegador

`SignPlayer` encadeia os sinais: as mãos sobem no primeiro, passam direto de um para o outro e só descem no fim. Cada GLB traz em `animations[0].extras`:

- `signStart` e `signEnd`: o trecho do sinal, sem a subida e a descida das mãos;
- `faceFps` e `face`: a expressão do rosto quadro a quadro, nos canais ARKit do avatar.

Os clipes ficam um ano no cache do navegador. **Ao mudar os sinais, aumente `SIGN_LIBRARY_VERSION`** em `sign-player.ts`.

Sem 3D ou sem a API, o site mostra vídeos curtos gravados com este mesmo avatar. `frontend/scripts/generate-libras-videos.mjs` refaz esses vídeos quando os sinais mudam. Eles ficam em `assets/videos/sinais`, fora da regra de cache permanente do `vercel.json`, e por isso podem ser regravados com o mesmo nome.

## Na sala de conversa

Na sala (`/room`), cada pessoa está no seu aparelho, e o avatar sinaliza ali o que a outra escreve ou fala:

- **Uma mensagem de cada vez, na ordem.** Os sinais da próxima são pedidos enquanto o avatar ainda sinaliza a atual, para não haver espera entre elas.
- **Quem escreveu sabe quando continuar.** A sala mostra o que o avatar está sinalizando, quantas mensagens faltam, quando ele terminou e o que ficou só em texto, com o motivo.
- **O que a câmera leu não é repetido em sinais**, porque a outra pessoa já viu os sinais no vídeo.
- **"Falar" transcreve com o reconhecimento de voz do navegador.** Cada pausa envia uma mensagem. O microfone fecha enquanto o aparelho lê uma mensagem em voz alta, para não escrever o que ele mesmo disse. O SignBridge não recebe o áudio, mas o navegador pode mandá-lo para um servidor (o Chrome usa o do Google), e por isso o botão some no modo LGPD.
- **Sem 3D, sem sinal ou sem servidor**, a mensagem continua chegando por escrito.

O código está em `frontend/src/app/room`: `avatar-interpreter.ts` (a fila de mensagens), `room-voice.ts` (o microfone) e `signing-progress.ts` (o que quem escreveu fica sabendo). `frontend/e2e/room-voice.spec.ts` testa tudo com dois navegadores e o servidor de verdade.

**O que não foi testado:** pessoas surdas lendo o avatar na sala, e a voz de verdade, porque os testes usam um reconhecedor de mentira. Dois limites conhecidos: a transcrição do navegador costuma vir sem ponto de interrogação, e então a pergunta pode sair sem a expressão de pergunta; e alguns celulares não dividem o microfone com a chamada de vídeo.

## Como os movimentos foram adaptados

`tools/avatar_signs/retarget.py` compara os dois esqueletos na pose de descanso e transfere a rotação de cada osso. Depois corrige o que muda com o tamanho do corpo:

- cada mão mantém a distância que tinha do rosto, do peito e da outra mão, e o braço é recalculado para alcançar esse ponto;
- dedos que se tocavam no original voltam a se tocar;
- sinais feitos com a mão esquerda são espelhados, para o avatar não trocar de mão no meio da frase. Ficam como no original os sinais em que o lado importa, como DIREITA e ESQUERDA.

## Refazer o pacote

```bash
pip install numpy wordfreq simplemma
scripts/download-assets.sh
python tools/avatar_signs/build.py               # baixa cerca de 1 GB na primeira vez; uns 12 minutos em 4 núcleos
python tools/avatar_signs/build.py --words-only  # só o vocabulário, em segundos
```

Os sinais vêm de duas listas:

- `tools/avatar_signs/translation_signs.txt`, os sinais de que a tradução de frases precisa, escrita por `tools/libras_translation/avatar_signs.py`;
- `tools/avatar_signs/lexicon.py`, o vocabulário da tradução palavra por palavra: palavras frequentes, termos de consulta e balcão, correções de lematização e expressões.

Dois nomes são o mesmo sinal quando os arquivos têm o mesmo tamanho e a mesma duração, e o programa confere o movimento de cada um. Em 45 casos eram sinais diferentes, como RG e HIPOPÓTAMO: eles estão em `tools/libras_translation/different_movements.txt`, escrito por `compare_clips.py`.

## Formato

- `signs.json`: ossos, canais do rosto, sinal de cada conceito e a posição de cada sinal em `signs.bin`.
- `signs.bin`: um bloco zlib por movimento, em little-endian (formato 2). O servidor lê do disco só o sinal pedido:
  - cabeçalho: `u16` quadros, `u8` quadros por segundo, `u16` início e `u16` fim do sinal em ms, `u8` número de ossos;
  - um `u8` por osso: parado (1) ou não (0). Osso parado guarda um quadro só;
  - os componentes x, y, z e w do quatérnio de cada osso, um componente por vez, multiplicados por 4095: o primeiro valor, o primeiro passo e, daí em diante, quanto cada passo muda em relação ao anterior. Cada número `n` é guardado como `2n` ou, se negativo, `-2n - 1`, primeiro o byte baixo de todos e depois o byte alto de todos;
  - rosto: `u8` número de canais e, por canal, `u8` índice e um `u8` por quadro (0 a 255).
- `words.tsv`: palavra ou expressão, tabulação, sinal.

## Licença

Os sinais são GPL-3.0 e ficam separados do código, em [`models/avatar-signs`](../models/avatar-signs/README.md), com a origem e os créditos.
