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
