# Perda temporária de rastreamento das mãos

Experimento de reconhecimento por câmera, separado da animação do avatar.
A segunda versão do modelo de convolução temporal treinou por 14 épocas do
zero, com os mesmos dados sintéticos de Libras, arquitetura e seed 42 do
[candidato anterior](temporal-conv-experiment.md). O contrato ONNX e o modelo
ativo não mudaram.

Em cada lote de treino, aproximadamente 25% das janelas ficam intactas e o
restante recebe um dos três cenários da tabela com igual probabilidade. Zerar
um trecho contíguo de coordenadas da mão simula o formato que o aplicativo usa
quando não consegue rastreá-la. A pose fica intacta. A escolha do checkpoint
usa a média das acurácias com e sem perda na validação; o teste usa outro
gerador, seed 2042, e a mesma máscara para os dois candidatos.

## Teste sintético

480 janelas de teste, 40 classes e 2 IDs sintéticos fora do treino; nenhum
dos dois candidatos usou essas janelas para seleção.

| Condição | Convolução anterior | Com simulação de perda |
|---|---:|---:|
| Sem perda adicional | 100% | 99,58% |
| Uma mão, 6 a 12 quadros | 88,75% | 99,79% |
| Cada mão, trechos independentes de 12 a 20 quadros | 28,54% | 100% |
| Uma mão, 24 a 30 quadros | 46,46% | 99,17% |
| Latência p95, entrada sem perda adicional | 0,120 ms | 0,122 ms |
| Tamanho do arquivo ONNX | 239.257 bytes | 239.257 bytes |

O benchmark de latência usa ONNX Runtime 1.32.0 no Kali, CPU, uma thread,
quatro passagens e uma janela por inferência. Não mede câmera, segmentação
nem rede. A diferença máxima de saída PyTorch/ONNX foi 1,15 × 10⁻⁵.

Esses números mostram robustez à perturbação simulada, não acurácia em Libras
real. Em particular, a pose sintética permanece intacta mesmo quando as mãos
somem; o modelo ainda pode usar padrões artificiais desse gerador. O
inventário no armazenamento padrão deste checkout encontrou duas amostras
locais elegíveis, de dois participantes, todas AJUDAR em LIBRAS-BA. Não foram
usadas no treino nem incluídas no Git. Sem mais sinais e pessoas, ainda não
há como fazer uma avaliação independente nessa variante. Não promover o
candidato por este resultado.

## Reproduzir

Primeiro gere o candidato anterior conforme
[as instruções de reprodução](temporal-conv-experiment.md). Na raiz do repo:

```bash
set -o pipefail
out=tools/data/experiments/temporal-conv-occlusion
OMP_NUM_THREADS=2 tools/.venv/bin/python tools/train_export_onnx.py \
  --dataset tools/data/libras_mvp.parquet --dataset-source bootstrap-synthetic \
  --architecture temporal-conv --cpu-threads 2 --epochs 14 --train-occlusion \
  --output "$out/libras.onnx" --labels-output "$out/libras.labels.json" \
  --metrics-output "$out/libras.metrics.json"
OMP_NUM_THREADS=1 tools/.venv/bin/python tools/benchmark_onnx.py \
  --baseline tools/data/experiments/temporal-conv/libras.onnx \
  --candidate "$out/libras.onnx" --dataset tools/data/libras_mvp.parquet \
  --occlusion-seed 2042 | tee "$out/benchmark.json"
```
