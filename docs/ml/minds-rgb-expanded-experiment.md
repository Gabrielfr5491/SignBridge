# Reconhecimento em câmera: piloto ampliado MINDS-Libras

O objetivo foi aumentar de três para dez sinais isolados sem confundir o
resultado com tradução de frases nem substituir o modelo ativo de 40 classes.

## Recorte e separação

- RGB do sensor Kinect do [MINDS-Libras](https://zenodo.org/records/4322984),
  CC BY 4.0. Os nomes dos sinais foram conferidos na
  [tese da autora do corpus, capítulo 3](https://repositorio.ufmg.br/items/b4a21355-8b2d-445f-a610-d95f07e28b2a).
- Banheiro, Cinco e Vacina se mantêm. Os novos alvos são Aluno, Barulho,
  Conhecer, Maçã, Medo, Ruim e Vontade; são as correspondências do catálogo
  existentes no índice da fonte, não validação de variantes regionais.
- Uma repetição por pessoa e sinal, definida antes do treino. Sete pessoas
  no treino, duas na validação e três novas no teste. O último grupo não
  participou do piloto de três sinais. Nunca dividir quadros de um mesmo
  sinalizante entre conjuntos.
- MediaPipe Holistic em CPU, cerca de 15 FPS, mesma projeção anatômica do
  pipeline anterior. Rotação/perturbação e perda simulada de rastreamento
  das mãos são usadas no treinamento, sem duplicar a validação ou o teste.
- Todo o material de entrada, coordenadas e pesos fica em `tools/data/`,
  ignorado pelo Git. A inferência continua expondo 40 posições para
  compatibilidade, mas os outros 30 sinais não recebem exemplos neste piloto.

## Reproduzir

Na raiz do repositório, com o ativo
`frontend/public/assets/mediapipe/holistic_landmarker.task` disponível:

```bash
set -euo pipefail
umask 077
out=tools/data/experiments/minds-kinect-v2
uv sync --project tools --locked
uv pip install --python tools/.venv/bin/python mediapipe==1.2.3
tools/.venv/bin/python tools/minds_rgb_subset.py --output "$out/clips" \
  --concept-set mvp-overlap --signers 1 2 3 4 5 6 7 8 9 10 11 12 --jobs 3 --per-concept 1
OMP_NUM_THREADS=1 OPENBLAS_NUM_THREADS=1 tools/.venv/bin/python tools/dataset_miner.py \
  --mode video --input-dir "$out/clips" --output "$out/libras.parquet" --augmentations 8 \
  --video-workers 3 --video-val-people minds-08 minds-09 --video-test-people minds-10 minds-11 minds-12
OMP_NUM_THREADS=2 tools/.venv/bin/python tools/train_export_onnx.py \
  --dataset "$out/libras.parquet" --dataset-source minds-libras-kinect-rgb-v2 \
  --architecture temporal-conv --train-occlusion --cpu-threads 2 --epochs 32 --batch-size 32 \
  --minimum-test-accuracy 0 --output "$out/libras.onnx" \
  --labels-output "$out/libras.labels.json" --metrics-output "$out/libras.metrics.json"
OMP_NUM_THREADS=1 tools/.venv/bin/python tools/benchmark_onnx.py \
  --baseline models/libras.onnx --candidate "$out/libras.onnx" \
  --dataset "$out/libras.parquet" --occlusion-seed 1709 | tee "$out/benchmark.json"
```

O limiar de exportação zero só permite registrar a avaliação local. Não é
um limiar de decisão na câmera. Ainda não há avaliação com webcams comuns,
iluminação variável, gestos desconhecidos ou sequências contínuas.

## Resultado em 12 de dezembro de 2026

Os 120 vídeos passaram pela leitura: 70 reais no treino (mais 560 aumentos),
20 na validação e 30 no teste, com três sinalizantes novos. O teste não teve
aumentos nem foi usado para escolher hiperparâmetros. Dois arquivos de cache
vazios da interrupção foram separados e só seus clipes reextraídos. A escolha
de gravações e os grupos não mudaram.

| Medida no mesmo teste | Modelo anterior | Candidato de dez sinais |
| --- | ---: | ---: |
| Acertos na primeira classificação | 0/30 | 18/30 (60%) |
| F1 macro nos dez sinais | 0,000 | 0,523 |
| Inferência p95, ONNX Runtime 1.32.0, CPU de 1 thread | 0,445 ms | 0,135 ms |
| Tamanho do ONNX | 827.567 bytes | 239.257 bytes |

Foram quatro repetições de cronometragem por clipe e modelo. Essa latência
não inclui câmera, extração de pontos, segmentação, rede ou síntese de frases.
A equivalência das saídas PyTorch e ONNX teve diferença absoluta máxima de
2,87 × 10⁻⁶.

| Sinal | Acertos do candidato |
| --- | ---: |
| Aluno | 1/3 |
| Banheiro | 3/3 |
| Barulho | 3/3 |
| Cinco | 0/3 |
| Conhecer | 0/3 |
| Maçã | 3/3 |
| Medo | 2/3 |
| Ruim | 3/3 |
| Vacina | 1/3 |
| Vontade | 2/3 |

Na simulação de pontos ausentes, o candidato acertou 18/30 com uma mão
temporariamente perdida, 17/30 com lacunas nas duas mãos e 20/30 com uma
lacuna mais longa em uma mão. São perturbações dos mesmos 30 clipes e não
mede recuperação com oclusão real.

O piloto mostra ampliação de vocabulário, não ganho uniforme: Cinco e
Conhecer não foram reconhecidos nesse recorte. O modelo de produção foi
mantido. Para decidir uma promoção, usar gravações de câmeras comuns,
negativos em repouso e sinais desconhecidos, revisão de variantes e um
teste separado de Libras contínua → português. Não usar o conjunto acima
para otimizar hiperparâmetros após observar os resultados.
