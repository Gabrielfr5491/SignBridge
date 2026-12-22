# Quarta rodada de reconhecimento e tradução

O piloto usa quatro classes visuais, BANHEIRO, CINCO, MEDO e VACINA.
As avaliações visuais continuam usando clipes isolados e sequências
montadas. O teste de português começa com glosas escritas. Nenhum dos
testes avalia interpretação de diálogos naturais pela câmera.

## Dados de movimento

Acrescentamos gravações do [MINDS-Libras](https://doi.org/10.5281/zenodo.4322984)
de Guimarães et al. (2020), [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/),
via [espelho do IBMEC](https://huggingface.co/datasets/ibmectech/minds-libras-raw).
Mantivemos as pessoas da divisão anterior. Os sinais de controle representam
situações em que o sistema deve ficar sem sugestão.

| Novas gravações | Treino | Validação | Teste |
| --- | ---: | ---: | ---: |
| Quatro classes conhecidas, tomadas 4 e 5 | 40 | 8 | 0 |
| Conhecer e vontade, tomada 1, como controles | 10 | 2 | 0 |
| Amarelo, bala, espelho e sapo, tomada 1, como controles inéditos | 0 | 0 | 8 |

A extração manteve o [formato de 186 atributos](minds-sequences.md).
Os clipes de teste das quatro classes conhecidas e os controles da
[rodada anterior](continuacao.md) foram reutilizados para comparação.
Só os oito vídeos das quatro classes de controle inéditas são um novo
teste. As duas pessoas do teste permanecem fora do treinamento.

## Treinamento das redes visuais

Comparamos as mesmas redes treinadas com 70 clipes da rodada anterior
e com os 120 clipes do conjunto ampliado. São cinco pessoas no treino.
Em cada configuração, três redes de convolução temporal usam sementes
42, 73 e 109. Cada rede recebe 320 atualizações de 20 exemplos. Os
exemplos são combinações aleatórias de um a quatro clipes da mesma pessoa,
com variação de velocidade, pequenas mudanças na posição dos braços e
simulação de perdas de rastreamento de uma das mãos. O centro dos clipes
recebe o sinal esperado. Os extremos e os controles recebem o rótulo
vazio. Essas fronteiras são aproximadas.

Cada rede usa quatro convoluções com dilatações 1, 2, 4 e 1 para observar
movimentos em diferentes intervalos. As entradas incluem geometria dos
dedos, posição e variação dos pulsos e coeficientes faciais. O treinamento
usa AdamW e redução cossenoidal da taxa. A cada 40 atualizações, comparamos
a soma do erro de glosas com a proporção de controles que geraram palavras.
Quanto menor, melhor. Selecionamos os pesos nessa validação e testamos
a média de probabilidades das três redes, sozinha ou com peso igual para
o conjunto anterior. A calibração do decodificador também usa a validação.

A validação tem apenas uma pessoa. As 48 sequências montadas e os quatro
controles dessa pessoa foram avaliados na velocidade original e com a
duração dobrada. São duas versões das mesmas observações, sem independência
estatística. No teste, a taxa de erro de glosas soma inserções, omissões
e substituições e divide pelo número de sinais da referência.

## Reprodução local

Siga as [instruções para o ambiente e os arquivos](piloto-revisao.md) e a
[preparação dos controles anteriores](continuacao.md). Em `tools`, use a
pasta privada `extras` para os 48 clipes das classes conhecidas da tabela
e `outros` para os 20 novos controles. Extraia os NPY com
`extract_phrase_frames.py`. O argumento `novas` recebe as tomadas 4 e 5
das pessoas do teste, já usadas na comparação anterior.

```sh
python train_minds_conv.py data/private/minds data/private/extras data/private/controles data/private/outros --prior data/private/novo/ensemble.pt --original-only --out data/private/referencia4
python train_minds_conv.py data/private/minds data/private/extras data/private/controles data/private/outros --prior data/private/novo/ensemble.pt --out data/private/visual4
python refit_minds.py data/private/minds data/private/extras data/private/controles data/private/outros data/private/novo/ensemble.pt --out data/private/visual4
python evaluate_minds_conv.py data/private/minds data/private/novas data/private/controles data/private/outros data/private/novo/ensemble.pt data/private/visual4/conv.pt data/private/visual4/refit.pt
python train_text_gloss_subword.py --reverse --epochs 6 --refine --warm-start data/private/texto2 --csv data/private/pt_br2libras_gloss.csv --bilingual data/private/dataset.csv --out data/private/texto4
```

## Glosas para português

O ajuste parte da época 8 da rodada anterior, preservando o vocabulário
e os mesmos 56.346 pares de treinamento. Usamos uma taxa inicial menor
(0,00025) e elevamos a desativação aleatória nas camadas Dropout para
18%. O limite é de seis épocas adicionais, com parada após duas épocas
consecutivas sem queda do erro de validação. O novo bloco de 500 frases
usa as posições 1.501 a 2.000 do teste ordenado pelo hash da glosa,
sem sobreposição com os blocos anteriormente publicados.

## Resultados visuais

Testamos ainda uma terceira opção, retreinar a floresta de árvores com
120 clipes, preservando os dois codificadores recorrentes do piloto anterior.
Foi a opção selecionada pela validação. Ela acertou 92/96 sequências e
recusou 8/8 controles na validação. Com as convoluções combinadas à versão
anterior, os acertos de validação passaram de 40/96 para 63/96 ao ampliar
o conjunto de 70 para 120 clipes. A validação com uma pessoa não previu
bem o comportamento das duas outras.

| Teste | Anterior | Convoluções com versão anterior | Floresta retreinada |
| --- | ---: | ---: | ---: |
| Sequências exatas, conjunto original | 40/96 | 46/96 | 40/96 |
| Sequências exatas, tomadas extras | 33/96 | 33/96 | 33/96 |
| Recusas corretas de 20 controles | 8/20 | 0/20 | 10/20 |
| Recusas corretas nos oito controles novos | 4/8 | 0/8 | 4/8 |
| Medo isolado, todas as tomadas | 0/10 | 0/10 | 0/10 |

O modelo selecionado deixou cinco exemplos de medo sem resposta e leu os
outros cinco como vacina. Este é um impedimento para uso em atendimento.
Veja os [resultados por classe](visual-v4.json).

## Calibração opcional para um sinal por vez

Após observar os erros acima, fizemos um experimento exploratório diferente.
O programa reserva a primeira gravação de cada sinal como exemplo pessoal,
compara as trajetórias por alinhamento temporal dinâmico e rejeita
correspondências distantes ou ambíguas. Escolhemos os limites nas seis pessoas
do desenvolvimento. Nenhum exemplo pessoal está no pacote. A referência e a
calibração usam as mesmas 32 consultas das duas pessoas restantes, tomadas
2 a 5. Para cada pessoa a calibração tem acesso a quatro exemplos dela.
Os testes compartilham condições de captura e não são uma nova amostra cega.

| Teste de um sinal isolado | Floresta retreinada | Calibração pessoal |
| --- | ---: | ---: |
| Acertos | 24/32 | 25/32 |
| Sem sugestão em sinais conhecidos | 3/32 | 7/32 |
| Acertos de medo | 0/8 | 6/8 |
| Acertos de vacina | 8/8 | 4/8 |
| Sugestões de vacina em exemplos de medo | 5/8 | 0/8 |
| Recusas corretas fora do vocabulário | 10/20 | 20/20 |

A calibração pessoal deve ser usada apenas com um sinal por arquivo e com
exemplos da mesma pessoa. Os resultados [detalhados](pessoal-v4.json)
não medem uma conversa. Para reproduzir as etapas complementares em `tools`,

```sh
python calibrate_personal_minds.py data/private/minds data/private/extras data/private/novas data/private/controles data/private/outros data/private/visual4/refit.pt
```

## Resultado textual

Das seis épocas adicionais, a época 13 teve o menor erro de validação
(60,81%). O [teste textual](texto-v4.json) mostrou resultados mistos.

| Amostra | Época 8 | Época 13 |
| --- | ---: | ---: |
| Erro de tokens, 500 frases originais | 61,48% | 59,56% |
| Frases exatas, teste original | 31/500 | 29/500 |
| Erro de tokens, 500 novas frases | 61,46% | 61,68% |
| Frases exatas, teste novo | 23/500 | 20/500 |

A redução do erro de validação não se repetiu nas frases novas. O pacote
mantém os dois modelos para revisão local, sem alteração no site.
