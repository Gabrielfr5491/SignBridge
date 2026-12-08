# Piloto com sinais reais: MINDS-Libras

Este piloto mede **reconhecimento de sinais isolados por câmera**, não tradução
de frases, correção linguística de variantes regionais nem animação do avatar.
É um candidato local, não uma substituição do ONNX ativo.

## Fonte e recorte

- Guimarães, G.; Almeida, B.; Rezende, M.; Almeida, M.; Toffolo, R.
  **MINDS-Libras Dataset (RGB-D sensor data)**, 2020.
  [Registro original e arquivos](https://doi.org/10.5281/zenodo.4322984),
  [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/).
- A seção 3.2.2 da [tese da autora do corpus na UFMG](https://repositorio.ufmg.br/server/api/core/bitstreams/4307a8e9-f22e-4374-a900-0f42d88974a8/content)
  documenta participação voluntária e termo assinado de uso da imagem para
  o projeto original. Usamos os arquivos da distribuição original licenciada,
  só para este experimento offline. Nenhum vídeo, coordenada, identificador
  individual ou peso treinado sai da pasta local ignorada pelo Git.
- Somente vídeos RGB do Kinect, sem fluxos de profundidade, sem misturar com
  os vídeos Canon, com sinais do Estúdio ou com Libras sintética. O nome na
  anotação original define o rótulo: **Banheiro** → `NOUN_BATHROOM`,
  **Cinco** → `NUM_FIVE`, **Vacina** → `NOUN_VACCINE`. Essa correspondência
  lexical não é validação de todos os sinais dessas palavras no Brasil.
- Subconjunto fixado antes do teste: primeira repetição dos três sinais,
  entre os sete primeiros participantes do corpus. Split seed 42 com três
  pessoas para treino, duas para validação e duas para teste; não se dividem
  frames ou repetições do mesmo participante entre conjuntos.
- MediaPipe Tasks 1.2.3 em CPU, mesmo ativo Holistic do navegador. Redimensiona
  o lado mais longo para até 640 px, amostra aproximadamente 15 FPS, extrai
  pose e mãos em coordenadas world e reinicia o rastreamento entre clipes.
  A normalização preserva o contrato `[B,30,162] → [B,40]`.
- Treino convolucional do zero, com cópias perturbadas somente no treino.
  Comparam-se os logits completos (sem limitar escolhas às três classes
  de teste), no mesmo conjunto de clipes reservados.

## Resultado local

Todos os 21 clipes produziram coordenadas utilizáveis. Treino: nove clipes
originais mais 72 cópias perturbadas; validação: seis clipes originais; teste:
seis clipes originais. A identidade dos dois sinalizantes de teste não aparece
nos outros conjuntos.

| Sinal no teste | ONNX ativo (BiGRU) | Candidato local (conv. temporal) |
|---|---:|---:|
| Banheiro | 0/2 | 2/2 |
| Cinco | 0/2 | 2/2 |
| Vacina | 0/2 | 2/2 |
| Total | 0/6 | 6/6 |
| Macro-F1 nas classes com amostras | 0,00 | 1,00 |
| Latência p95 do ONNX | 0,612 ms | 0,164 ms |
| Tamanho do ONNX | 827.567 bytes | 239.257 bytes |

Latência medida com ONNX Runtime 1.32.0, CPU, uma thread e quatro rodadas
(24 inferências individuais por modelo); é uma estimativa curta sem captura,
segmentação ou rede. Diferença máxima entre PyTorch e ONNX: `1,19 × 10⁻⁶`.

O resultado de 6/6 é só deste recorte. **Não substituir o modelo ativo**:
o candidato só recebeu exemplos dos três sinais desse teste; não se sabe
se mantém os outros 37 nem como se comporta diante de sinais desconhecidos.
Os testes Python do pipeline passaram (17 testes).

## Reproduzir

Na raiz do repositório, com o arquivo
`frontend/public/assets/mediapipe/holistic_landmarker.task` instalado:

```bash
set -euo pipefail
umask 077
out=tools/data/experiments/minds-kinect-v1
uv sync --project tools --locked
uv pip install --python tools/.venv/bin/python mediapipe==1.2.3
python tools/minds_rgb_subset.py --output "$out/clips" --per-concept 1
OMP_NUM_THREADS=2 tools/.venv/bin/python tools/dataset_miner.py \
  --mode video --input-dir "$out/clips" --output "$out/libras.parquet" --augmentations 8
OMP_NUM_THREADS=2 tools/.venv/bin/python tools/train_export_onnx.py \
  --dataset "$out/libras.parquet" --dataset-source minds-libras-kinect-rgb \
  --architecture temporal-conv --cpu-threads 2 --epochs 30 --batch-size 16 \
  --minimum-test-accuracy 0 --output "$out/libras.onnx" \
  --labels-output "$out/libras.labels.json" --metrics-output "$out/libras.metrics.json"
OMP_NUM_THREADS=1 tools/.venv/bin/python tools/benchmark_onnx.py \
  --baseline models/libras.onnx --candidate "$out/libras.onnx" \
  --dataset "$out/libras.parquet" | tee "$out/benchmark.json"
```

O limiar zero só permite registrar um experimento, não atesta aceitabilidade.
Os modelos são de escopos de treino diferentes; três classes e duas pessoas
de teste não permitem concluir que um melhora o sistema de 40 classes em
produção. O corpus tem fundo controlado; ainda faltam teste com webcams e
sinalizantes fluentes independentes, confundidores e exemplos sem sinal.
