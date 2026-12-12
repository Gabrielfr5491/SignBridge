# MINDS-Libras: variação de ritmo e repetições novas

## Experimento de ritmo sobre o conjunto anterior

Foi mantida a arquitetura temporal-conv de 40 saídas, 32 épocas e o mesmo
processo de seleção por validação. Adicionamos duas variações monotônicas de
ritmo por gravação real **do treino** (140 exemplos): expoentes 0,72 e 1,35,
sem mudar os extremos do movimento. Os mesmos 30 clipes do teste anterior
foram reutilizados apenas para comparação com o candidato anterior. O teste
já era conhecido, portanto não é nova evidência independente de generalização.

| Nos mesmos 30 clipes | Candidato anterior | Candidato de ritmo |
| --- | ---: | ---: |
| Primeiro palpite correto | 18/30 | 21/30 |
| F1 macro nas 10 classes cobertas | 0,523 | 0,655 |
| Acertos aceitos no limiar 0,55 | 16 | 19 |
| Erros aceitos no limiar 0,55 | 8 | 7 |
| Janelas recusadas | 6 | 4 |
| Janela sintética, corpo estático sem mãos, acima do limiar | 0/30 | 0/30 |
| Janela sintética, quadro de meio de sinal congelado, acima do limiar | 20/30 | 23/30 |

Aluno (1→3), Medo (2→3) e Cinco (0→1) melhoraram neste recorte.
Maçã caiu de 3/3 para 2/3; Conhecer continuou em 0/3. O filtro isolado ficou
mais confiante em quadros congelados (isso não equivale à taxa de falsas
ativações da câmera, que aplica segmentação). Não é seguro promover o
candidato à produção nem inferir ganho para tradução contínua.

## Experimento pré-definido com gravações novas

- A fonte continua [MINDS-Libras RGB do Kinect, CC BY 4.0](https://zenodo.org/records/4322984).
- As 100 gravações a acrescentar são a segunda repetição: 70 de sete
  pessoas no treino e 30 de outras três pessoas no teste. A validação
  fica nas duas pessoas originais, com 20 clipes e nenhuma alteração.
- No treino haverá 140 originais (primeira + segunda repetição) e seis
  aumentos por original. O teste novo terá somente a segunda repetição,
  enquanto o teste anterior tinha a primeira. As mesmas três pessoas
  continuam fora de treino e validação; não são três novas pessoas.
- O novo conjunto é reservado para comparar modelos já fixados.
  A seleção de checkpoints depende da validação, não do resultado no teste.
- Os scripts preservam o cache local, verificam divisão por pessoa e
  não incluem gravações, coordenadas ou pesos no Git.

Com os 120 clipes e pontos do experimento v2 preparados:

    v2=tools/data/experiments/minds-kinect-v2
    v3=tools/data/experiments/minds-kinect-v3
    umask 077
    mkdir -p "$v3/clips"
    cp -anl "$v2/clips/." "$v3/clips/"
    tools/.venv/bin/python tools/minds_rgb_subset.py --output "$v3/clips" \
      --concept-set mvp-overlap --signers 10 11 12 1 2 3 4 5 6 7 --jobs 4 --per-concept 2
    OMP_NUM_THREADS=1 OPENBLAS_NUM_THREADS=1 tools/.venv/bin/python tools/minds_repeat_dataset.py \
      --base "$v2/original-landmarks" --clips "$v3/clips" --output "$v3" --workers 2
    OMP_NUM_THREADS=2 OPENBLAS_NUM_THREADS=1 tools/.venv/bin/python tools/train_export_onnx.py \
      --dataset "$v3/libras.parquet" --dataset-source minds-libras-kinect-rgb-v3 \
      --architecture temporal-conv --train-occlusion --cpu-threads 2 --epochs 32 \
      --batch-size 32 --minimum-test-accuracy 0 --output "$v3/libras.onnx" \
      --labels-output "$v3/libras.labels.json" --metrics-output "$v3/libras.metrics.json"
    tools/.venv/bin/python tools/benchmark_onnx.py --baseline "$v2/libras.onnx" \
      --candidate "$v3/libras.onnx" --dataset "$v3/libras.parquet" --occlusion-seed 1709
    tools/.venv/bin/python tools/evaluate_repeat_confidence.py --dataset "$v3/libras.parquet" \
      --model atual=models/libras.onnx --model anterior="$v2/libras.onnx" --model repeticoes="$v3/libras.onnx"

A avaliação mede classes isoladas e a saída do classificador. A validação
de webcam comum, sinais desconhecidos reais, variantes e conversação segue
fora do escopo destes clipes.

## Resultados com novas repetições

Nas mesmas 30 gravações de três pessoas ausentes de treino e validação,
o v2 acertou 22/30, o candidato de ritmo 23/30 e o v3 24/30 (F1 macro 0,794
nas 10 classes). Com confiança mínima de 0,55, o v3 aceitou 22 acertos e
cinco erros; também aceitou 30/30 janelas sintéticas de pose sem as mãos.
O treino opcional `--train-pose-rejection` preservou 24/30 acertos e
reduziu a aceitação sintética de pose sem mãos para 0/30. Ainda aceitou
seis classificações incorretas de sinais reais e 28/30 janelas de um
quadro congelado, contra 29/30 antes. Pose sem mãos não equivale a
negativos naturais de câmera.

## Expansão experimental: Amarelo e Espelho

Acrescentamos a primeira repetição dos dois sinais do mesmo corpus Kinect
RGB, em 24 gravações. O candidato usa 12 classes com um manifesto separado
e incompatível com a ordem de 40 classes em produção:

- Treino: 154 gravações de 7 pessoas e 924 aumentos somente do treino.
- Validação: 24 gravações de 2 outras pessoas.
- Teste: 36 gravações de 3 outras pessoas; 30 da segunda repetição das
  classes anteriores e 6 da primeira repetição das classes novas.
- Resultado: 24/36 (66,7%; F1 macro 0,629). Amarelo: 2/3; Espelho: 2/3.
  Nas 10 classes anteriores o mesmo candidato acertou 20/30; Cinco e
  Vacina tiveram 0/3 cada. A ampliação ainda não substitui o v3.
- A entrada continua sendo mãos e pose do tronco; o novo modelo não aprende
  expressões faciais. Os testes não medem frases contínuas, webcam ao vivo,
  pessoas de outras bases nem variantes regionais. Nenhum peso foi promovido.

Com a base v3 pronta, as opções dos scripts de expansão estão disponíveis
em `tools/minds_added_signs.py --help` e `tools/train_minds_expanded.py --help`.
Mantenha os clipes, coordenadas e pesos no diretório ignorado
`tools/data/experiments/`.

## Protocolo de ampliação para 16 sinais

A coorte nova contém Acontecer, Esquina, Filho e Sapo. Usa a primeira
repetição de cada rótulo nos mesmos 12 sinalizantes do corpus, acrescentando
48 gravações: 28 de treino, 8 de validação e 12 de teste. O teste dos 12 sinais
anteriores permanece inalterado. O catálogo experimental mantém os primeiros
12 índices na mesma ordem, sem alterar os 40 rótulos em produção.

O treinamento combina a oclusão simulada das mãos com rejeição de janelas
sem mãos. Os pesos, coordenadas e clipes ficam no diretório ignorado. Não
use o resultado de sinais isolados como medida de conversação.

    raiz=tools/data/experiments
    base="$raiz/minds-kinect-expand12"
    novo="$raiz/minds-kinect-expand16"
    umask 077
    tools/.venv/bin/python tools/minds_added_signs.py --cohort 16 --output "$novo/clips" --workers 4
    tools/.venv/bin/python tools/train_minds_expanded.py --cohort 16 \
      --base "$base/expanded-12.parquet" --output "$novo"
    tools/.venv/bin/python tools/evaluate_repeat_confidence.py \
      --dataset "$novo/expanded-16.parquet" --model "expandido=$novo/expanded-16.onnx"
    tools/.venv/bin/python tools/evaluate_repeat_confidence.py \
      --dataset "$novo/expanded-16.parquet" --expanded-labels "$novo/expanded-16.labels.json" \
      --shared-labels "$base/expanded-12.labels.json" \
      --model "guardado12=$raiz/minds-kinect-expand12-reject/expanded-12.onnx" \
      --model "expandido=$novo/expanded-16.onnx"

### Resultado da rodada e comparação com peso por classe

No experimento adicional, só mudou a função de perda: cada classe
observada passou a ter peso inverso à frequência nas janelas de treino
(`train_and_export(..., balance_classes=True)`). Mantivemos as mesmas
32 épocas, lote 32, semente, oclusão, rejeição de pose e divisões. Os
checkpoints continuaram a ser escolhidos pela validação, não pelo teste.

| Teste com três pessoas reservadas | 16, original | 16, peso por classe |
| --- | ---: | ---: |
| Primeiro palpite correto, 48 clipes | 33 | 31 |
| Erros aceitos no limiar 0,55, 48 clipes | 13 | 16 |
| Primeiro palpite correto, só os 36 clipes das classes anteriores | 24 | 22 |
| Pose estática sem mãos acima do limiar, 48 simulações | 0 | 0 |
| Quadro de sinal congelado acima do limiar, 48 simulações | 36 | 36 |

Nos dois candidatos: Acontecer 3/3, Esquina 2/3, Filho 1/3, Sapo 3/3.
O candidato de 12 sinais com rejeição acertou 24/36 e aceitou seis
erros no recorte compartilhado, contra 11 do candidato de 16 original.
Assim, nenhum foi promovido: ampliar o vocabulário manteve os acertos
no recorte antigo, mas aumentou as respostas erradas aceitas. Esses
resultados não medem webcam real ou tradução contínua.

### Variação de ritmo para 16 sinais e auditoria independente de clipes

O ensaio de ritmo acrescentou duas variações monotônicas a cada um dos
182 clipes originais de treino (364 janelas), sem modificar nenhum clipe
de validação ou teste. Mantivemos modelo temporal, 32 épocas, lote 32,
semente, oclusão e rejeição sem mãos.

| Mesmos 48 clipes, três sinalizantes reservados | Base de 16 | Com ritmo |
| --- | ---: | ---: |
| Primeiro palpite correto | 33 | 38 |
| Acertos aceitos a 0,55 | 32 | 37 |
| Erros aceitos a 0,55 | 13 | 10 |
| Janelas recusadas | 3 | 1 |
| F1 macro | 0,668 | 0,788 |
| Ativações de pose estática sem mãos, 48 simulações | 0 | 0 |
| Ativações em quadro congelado, 48 simulações | 36 | 35 |

Cinco passou de 0/3 para 2/3 e Vacina de 2/3 para 3/3. Filho ficou
em 1/3. A avaliação ainda não cobre webcam real, frases ou pessoas de
outra base. Nenhum modelo foi promovido.

O script `tools/train_minds_focus.py` testa separadamente o efeito de
gravações reais adicionais de Cinco e Filho. Em cada sinal, incorpora
uma nova gravação de cada uma das sete pessoas de treino. Reserva outras
três gravações por sinal, de pessoas ausentes do treino e já presentes
no grupo de teste da base; são **clipes** novos, não três novos
sinalizantes. A auditoria não altera a seleção dos checkpoints.

### Ritmo com novas gravações e regra experimental de concordância

Após o treino focado, acrescentamos duas variações de ritmo a cada um
dos 196 clipes originais de treino (392 novas janelas). O candidato
combinado usa o mesmo modelo temporal, a mesma divisão, oclusão e
rejeição de pose. Os seis clipes da auditoria não foram usados no
treino nem para seleção do checkpoint. São gravações novas de três
pessoas do grupo de teste já conhecido, apenas dos sinais Cinco e Filho.

| Comparação | Ritmo | Combinado | Só aceita se os dois concordarem |
| --- | ---: | ---: | ---: |
| Primeiro palpite correto no teste de 48 | 38 | 35 | n/a |
| Acertos aceitos no teste de 48 | 37 | 34 | 32 |
| Erros aceitos no teste de 48 | 10 | 10 | 6 |
| Recusas no teste de 48 | 1 | 4 | 10 |
| Acertos aceitos nos seis clipes novos | 2 | 3 | 2 |
| Erros aceitos nos seis clipes novos | 4 | 3 | 2 |
| Recusas nos seis clipes novos | 0 | 0 | 2 |

A concordância exige a mesma classe e confiança mínima de 0,55 em
ambos. Ela troca parte da cobertura por menos respostas erradas, sem
provar melhora na câmera real. O candidato combinado acertou mais um
clipe novo, mas perdeu três acertos no teste maior. Nenhum modelo ou
regra de produção foi alterado. Os quatro modelos congelados e a
comparação ficam separados do site.

    PYTHONPATH=tools tools/.venv/bin/python tools/evaluate_minds_candidates.py

### Reextração a partir de clipes com câmera simulada

Reprocessamos os mesmos seis clipes reservados de Cinco e Filho das
três pessoas do grupo de teste. Partimos da imagem, não de edição das
coordenadas: reencodamos em MP4, limitamos o lado maior a 360 px,
reduzimos os valores RGB à metade no cenário escuro e testamos um
recorte lateral (remoção de 22% à esquerda e 4% à direita). Aplicamos
o extrator de pose e mãos aos arquivos resultantes. O original usa
as coordenadas já extraídas dos mesmos clipes.

| Condição | Base 16, acertos de 6 | Ritmo 16, acertos de 6 | Combinado 16, acertos de 6 | Combinado, erros aceitos / recusas a 0,55 |
| --- | ---: | ---: | ---: | ---: |
| Original | 2 | 2 | 3 | 3 / 0 |
| Lado maior de 360 px | 1 | 2 | 3 | 2 / 1 |
| 360 px e imagem escurecida | 1 | 2 | 3 | 2 / 2 |
| Enquadramento deslocado | 1 | 2 | 2 | 2 / 2 |

Nenhum clipe inteiro ficou sem pontos utilizáveis, o que não implica
detecção contínua das mãos em todos os quadros. No escuro, três primeiros
palpites do combinado estavam certos, mas só dois passaram o limiar.
As versões do mesmo clipe não são observações independentes. Não medimos
uma webcam física, latência de rede, frases completas ou novas pessoas.
Nenhum modelo foi atualizado em produção.

    PYTHONPATH=tools tools/.venv/bin/python tools/evaluate_camera_conditions.py \
      --output tools/data/experiments/minds-camera-conditions

### Treino voltado a oscilações nas coordenadas das mãos

Com o conjunto de ritmo congelado, comparamos dois candidatos de 32
épocas e lote 32. O primeiro deslocou suavemente os 21 pontos da mão
juntos em parte do treino, sem mudar o formato dos dedos ou restaurar
mãos ausentes (`train_hand_drift=True`). O segundo limitou a oclusão de
treino a 6–12 quadros de uma só mão, sem acrescentar deriva
(`train_short_hand_gaps=True`). Ambos mantiveram a rejeição de janelas
sem as mãos, a divisão por pessoa e a validação anteriores.

| Primeiro palpite, mesmos 48 clipes | Referência de ritmo | Deriva no treino | Só perdas breves no treino |
| --- | ---: | ---: | ---: |
| Sem alteração | 38 | 35 | 40 |
| Deriva simulada nas coordenadas | 36 | 34 | 39 |
| Perda breve de uma mão | 36 | 34 | 35 |
| Perda longa de uma mão | 37 | 34 | 30 |
| Perda breve e deriva juntas | 36 | 33 | 36 |

No cenário de deriva, o candidato de perdas breves reduziu erros aceitos
a 0,55 de 12 para 8. Nos seis clipes reservados adicionais, os primeiros
palpites foram 2, 3 e 3, respectivamente. Em perda longa, esse candidato
acertou menos e recusou mais. Isso não é treino do detector de mãos:
testamos o classificador de sinais sobre coordenadas artificialmente
alteradas, não webcam ao vivo. Não promovemos nenhum modelo.

    PYTHONPATH=tools tools/.venv/bin/python tools/evaluate_hand_drift.py

### Mistura de janelas limpas e perdas curtas e longas de uma mão

Mantivemos o conjunto congelado com ritmo, as mesmas validações e a
rejeição sem mãos. O novo candidato (`train_single_hand_mix=True`)
sorteia aproximadamente 50% das janelas intactas, 25% com perda de
6–12 quadros de uma mão e 25% com perda de 24–30. Os dois lados nunca
são removidos juntos por essa transformação.

| Primeiro palpite | Referência de ritmo | Só perdas breves | Perdas breves e longas |
| --- | ---: | ---: | ---: |
| Originais (48) | 38 | 40 | 36 |
| Deriva nos pontos (48) | 36 | 39 | 36 |
| Perda breve (48) | 36 | 35 | 36 |
| Perda longa (48) | 37 | 30 | 34 |
| Perda e deriva juntas (48) | 36 | 36 | 35 |
| Clipes reservados novos de Cinco e Filho (6) | 2 | 3 | 4 |

Em perda longa, a mistura aceitou 26 acertos e 8 erros e recusou 14,
contra 27 acertos, 11 erros e 10 recusas do treino só com perdas breves.
A referência de ritmo manteve 34 acertos aceitos nesse recorte. Os
novos clipes continuam restritos às mesmas três pessoas reservadas.
A melhora de 2/6 para 4/6 não comprova ganho geral; não há troca em
produção nem teste de webcam física.

    PYTHONPATH=tools tools/.venv/bin/python tools/evaluate_hand_drift.py --with-mixed
