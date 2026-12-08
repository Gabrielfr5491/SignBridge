# Experimento de reconhecimento em CPU

O candidato **temporal-conv** é experimental. Foi treinado em dados
`bootstrap-synthetic` de Libras, por 14 épocas, com seed 42 e duas threads de
treino. O contrato ONNX permanece `[B, 30, 162] → [B, 40]`. O treino e o
benchmark não mudam o arquivo ativo em `models/libras.onnx`.

## Resultado local

Medição no Kali em 8 de dezembro de 2026. Foram usadas as mesmas 480 janelas
sintéticas de teste, com 40 classes e dois IDs sintéticos não usados no treino.
ONNX Runtime 1.32.0, CPU com uma thread, quatro rodadas e uma janela por
inferência. O p95 não inclui câmera, segmentação do gesto nem rede.

| Métrica | BiGRU atual | Convolução temporal |
|---|---:|---:|
| Acurácia e macro-F1 nas janelas sintéticas | 100% | 100% |
| Latência p50 do modelo | 0,335 ms | 0,093 ms |
| Latência p95 do modelo | 0,410 ms | 0,111 ms |
| Tamanho do ONNX | 827.567 bytes | 239.257 bytes |

A diferença máxima PyTorch/ONNX foi `4,77e-6`. Este resultado não confirma
acurácia em Libras real, cobertura de sinais novos, nem velocidade ponta a
ponta. Não promover o candidato só com base nesses números.

## Reproduzir

Use o ambiente Python do projeto. Se necessário, configure as dependências
fixadas em `tools/uv.lock`. Na raiz do SignBridge, com o parquet sintético já
gerado:

```bash
out=tools/data/experiments/temporal-conv
tools/.venv/bin/python tools/train_export_onnx.py \
  --dataset tools/data/libras_mvp.parquet --dataset-source bootstrap-synthetic \
  --architecture temporal-conv --cpu-threads 2 --epochs 14 \
  --output "$out/libras.onnx" --labels-output "$out/libras.labels.json" \
  --metrics-output "$out/libras.metrics.json"
OMP_NUM_THREADS=1 tools/.venv/bin/python tools/benchmark_onnx.py \
  --baseline models/libras.onnx --candidate "$out/libras.onnx" \
  --dataset tools/data/libras_mvp.parquet
```

## Ampliar cobertura com dados reais

O inventário local encontrou seis amostras do estúdio, de dois participantes,
todas do conceito AJUDAR em `LIBRAS-BA`. Não foram usadas neste treino.
O importador de estúdio agora exige variante exata, identificação do
participante, consentimento e formato de coordenadas sem vídeo.

A próxima rodada deve coletar sinais ainda ausentes, com posições naturais e
mais sinalizantes. O divisor atual precisa de **pelo menos cinco participantes
no total** para gerar treino, validação e teste; esse limite operacional não
garante cobertura por classe. Confira a representação de cada sinal nos três
conjuntos, mantenha pessoas diferentes no teste e meça os falsos positivos
para movimento sem sinal. Só incorpore datasets externos após verificar
licença, mapeamento semântico e compatibilidade das coordenadas com a câmera
do aplicativo.
