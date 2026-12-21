# Continuação de pesquisa: dados reais de mãos, face e frases

Data: 21/12/2026. Todos os candidatos relatados são experimentais;
nenhum foi substituído no servidor ou na câmera do SignBridge. A versão
do PR #15 permanece com modelos anteriores em produção.

## Reconhecimento visual: MINDS-Libras

Fonte original: [MINDS-Libras, DOI 10.5281/zenodo.2667329](https://doi.org/10.5281/zenodo.2667329)
(base de vídeos reais, CC BY 4.0). Representações MediaPipe derivadas:
[danielelvs/minds_mediapipe](https://huggingface.co/datasets/danielelvs/minds_mediapipe);
trabalho de Dos Santos et al., [Proper Body Landmark Subset Enables More Accurate
and 5X Faster Recognition of Isolated Signs in LIBRAS](https://doi.org/10.1109/SAS70013.2026.11744134).
A publicação harmonizada dos mesmos pesquisadores,
[Multilingual ISLR MediaPipe](https://huggingface.co/datasets/danielelvs/multilingual-islr-mediapipe),
declara MIT e preservação das condições de origem. A versão individual
minds_mediapipe não tinha uma licença expressa em seu cartão; para
evitar redistribuição indevida, manter os dados derivados e pesos visuais
em pesquisa privada até confirmar as condições específicas.
A origem MINDS é pública e citada; não identificamos pessoas nem extraímos
face da base de movimentos.

O download por intervalos HTTP públicos selecionou 230 colunas de mãos,
corpo e metadados das três partes Parquet, sem baixar os vídeos ou os
pontos do rosto. Total: 109.392 quadros, 800 gravações, 8 sinalizadores
e 20 classes. Os três arquivos compactos locais foram verificados por SHA-256:

- 0000: `8ac8459816973e45ff82411deb1bd45e5acee7dbd43e993eec234ad5fe805b36`
- 0001: `890e7e9f3c61660b661b4d0c7a8005962c5b637af709eeba86bb6df5ab4fbfe6`
- 0002: `2266703b293c87a40ff0bc63f65cf25f0a48fdeae77b72156f154aeb0eafa6a2`

O tamanho das partes originais e offsets foram conferidos; os bytes
originais completos não foram baixados, portanto os hashes acima são
dos arquivos selecionados, não de toda a base. Nomes de vídeo conferidos
contra classe e sinalizador. Treino de 400 gravações de quatro pessoas,
validação de 200 gravações de duas pessoas e teste em 200 gravações de
duas outras pessoas, sem compartilhar quadros ou vídeos entre divisões.
Seleção de época somente pela validação.

Os pontos de coordenadas de imagem foram normalizados por distância dos
ombros e tamanho das mãos. Associação mão-pulso pela distância, máscaras
de presença, sem tratar ausência do rastreamento como gesto. Modelo
convolucional temporal de 48 quadros com duas variantes:

| Variante | Validação | Teste em pessoas inéditas | Resultados aceitos (limiar escolhido na validação) |
|---|---:|---:|---:|
| Mãos + postura | 182/200 | 130/200 (65%) | 116 corretos de 153 aceitos (75,8%) |
| Mãos | 185/200 | 123/200 (61,5%) | 114 corretos de 142 aceitos (80,3%) |

A diferença entre validação e teste evidencia variação importante entre
sinalizadores. Os candidatos operam em coordenadas normalizadas de imagem,
enquanto o ONNX atual do SignBridge usa coordenadas de mundo e outro
formato. Não são intercambiáveis. O teste não possui gestos fora do
vocabulário ou repouso natural; as aceitações não são uma medida de
segurança no atendimento e o problema de reconhecimento contínuo permanece.

## Pistas gramaticais do rosto

Freitas, F.; Barbosa, F.; Peres, S. (2014),
[Grammatical Facial Expressions](https://doi.org/10.24432/C59S3R),
UCI Machine Learning Repository, CC BY 4.0.
ZIP oficial SHA-256:
`ce27508a5f86ebcfc84aa44d40a62c163aeaf4a70ab9f85463f4e840b74344bf`.
Foram lidos 27.936 quadros com rótulos binários e 18 gravações de duas
pessoas (o catálogo informa 27.965 quadros; a diferença não foi imputada).
Treino em uma pessoa e teste na outra, nas duas direções, por cada uma
das nove expressões gramaticais anotadas. Não é reconhecimento de emoções
ou pessoas, nem classificação de todas as expressões simultaneamente.
Usa geometria 2D normalizada, sem imagens ou modelos biométricos salvos.

| Método | Acurácia balanceada média | F1 positivo | Falsas ativações negativas |
|---|---:|---:|---:|
| Geometria estática + regressão logística | 65,1% | 48,7% | 27,2% |
| Histórico causal + floresta | 59,4% | 39,4% | 25,8% |

O histórico melhorou a média de negação (57,9% → 75,5%) mas piorou
outras pistas; perguntas WH e sim/não ficaram próximas de chance.
Com apenas dois sinalizadores e sensores Kinect, não há justificativa
para alterar o modelo facial de produção. Ainda precisamos alinhar
mãos, postura e pistas não manuais com glosas de frases reais completas.

## Reprodução

Python 3.12 em CPU, com PyTorch 2.8, numpy, scikit-learn, pyarrow,
requests, fsspec, aiohttp e sentencepiece 0.2.3 quando necessário.
A partir de tools (pastas data/private: não versionar):

    uv run --with requests --with fsspec --with aiohttp python download_minds_selected.py --out data/private/minds
    uv run python train_minds_landmarks.py --data data/private/minds --out data/private/minds-base --epochs 25
    uv run python train_minds_robust.py --data data/private/minds --out data/private/minds-robust --epochs 35
    uv run python assess_libras_facial_cues.py --data data/private/uci/grammatical_facial_expression --out data/private/face-metrics.json
    uv run --with sentencepiece==0.2.3 python train_text_gloss_copy.py --csv data/private/pt_br2libras_gloss.csv --out data/private/copy-forward --epochs 4
    uv run --with sentencepiece==0.2.3 python train_text_gloss_copy.py --csv data/private/pt_br2libras_gloss.csv --out data/private/copy-reverse --epochs 4 --reverse

Quatro testes mecânicos locais passaram: probabilidades finitas/normalizadas,
máscara de mão ausente, causalidade e ausência de mãos inventadas por
aumento de dados. Eles não medem qualidade linguística.

### Variante temporal robusta e controles estacionários

Um novo candidato convolução + GRU com mudanças de velocidade, ruído leve
e perdas simuladas de rastreamento no treino atingiu 188/200 na validação
e 134/200 (67%) no teste reutilizado. O resultado é exploratório porque
já tínhamos visto a pontuação desse conjunto; não refizemos a divisão para
tentar obter uma nota maior. O limiar de confiança 0,5 escolhido pela
validação aceitou 178/200, dos quais 129 corretos (72,5%).

A confiança sozinha é perigosa: 191 dos 200 quadros centrais congelados
repetidos atingiram confiança ≥0,5. Criamos uma regra experimental de
movimento observável, baseada na variação robusta das coordenadas e
aplicada somente a mãos observadas.

Teste com ruído leve acrescentado a quadros reais congelados
(controles estacionários sintéticos, não repouso natural):
- limiar escolhido pela validação, com pelo menos 97% das gravações válidas passando;
- no teste reutilizado, 200/200 gravações reais preservadas;
- 0/200 controles estacionários sintéticos passaram;
- combinando confiança e movimento, 129/178 traduções de sinais isolados
  aceitas foram corretas. Ainda há erros semânticos, e não foram testados
  movimentos desconhecidos, pessoas novas adicionais nem câmera física.

    uv run python assess_minds_stationary_gate.py --data data/private/minds --model data/private/minds-robust/motion-candidate.pt --out data/private/minds-robust/gate-metrics.json

Não aplicar esse limiar ao Tradutor atual diretamente: o formato,
sensor e leis de normalização são distintos. Não concluir que o sistema
rejeitará todos os gestos inválidos ou poderá traduzir sinais estáticos
fora de uma gravação completa.

## Frases reais: Transformer com mecanismo de cópia

Corpus [VLibrasBD v2](https://doi.org/10.17632/ryj88ckjww.2), CC BY-SA 4.0,
o mesmo CSV verificado pelo SHA-256 e documentado no PR #15. O candidato
novo compartilha tokenização BPE e embeddings, e pode copiar unidades
observadas da entrada em vez de precisar gerar cada palavra do zero.
Treino igual às duas divisões anteriores, somente dados reais:
70.109 exemplos de português para glosa e 55.896 de glosa para português.
Quatro épocas, seleção apenas pela validação, teste em novo bloco de 500
frases por direção (índices 1000–1499 no conjunto reservado ordenado por hash;
as duas rodadas anteriores usaram os blocos 0–499 e 500–999).

A comparação abaixo reavalia os modelos anteriores e os novos nas MESMAS
250 frases de validação por direção, ignorando apenas diferenças de caixa.
Essa mudança de normalização não permite comparar diretamente a métrica
exata publicada anteriormente nos diferentes conjuntos de teste.

| Direção | Erro de tokens, anterior → novo (validação comum) | Teste novo: erro de tokens | Teste novo: frases iguais ignorando caixa |
|---|---:|---:|---:|
| Português → glosa | 40,67% → 34,78% | 32,45% | 118/500 |
| Glosa → português | 67,47% → 55,04% | 55,66% | 39/500 |

No teste reservado, um candidato inválido em cada direção; candidatos
que terminam a sequência ainda podem alterar termos ou significados.
Melhoria experimental mensurável, mas não qualidade aceitável para
tradução automática em atendimento. Nenhum desses pesos foi integrado
ao produto. Todos os dados e pesos ficam fora do GitHub. A tradução de
câmera em frases inteiras ainda exige corpus de sequências temporais
com anotação linguística e condições de uso compatíveis.

Consulta local do candidato textual, com aviso explícito de que não foi
validado para atendimento:

    uv run --with sentencepiece==0.2.3 python infer_text_gloss_copy.py --model-dir data/private/copy-forward "Onde fica o banheiro?"

Esse exemplo público da base foi usado apenas como teste funcional da
carregadora de pesos, não para aumentar a métrica de frases inéditas.
