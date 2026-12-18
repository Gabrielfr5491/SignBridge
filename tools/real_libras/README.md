# SignBridge • Modelos experimentais com dados reais

No PR, abra /training/frases, ative a câmera, mostre as mãos e escolha **Testar um sinal**. Aguarde dois segundos e faça um sinal da lista em quatro segundos. O navegador calcula a sugestão localmente. O modelo não aprende com essa captura. A comparação de frases personalizadas continua separada e temporária. Os pesos de produção do Tradutor permanecem intactos.

## Sinais isolados

Fonte [gfmanica/deep-libras](https://huggingface.co/datasets/gfmanica/deep-libras/tree/8ac7a1928db04cf52105f6eed411724cc97d7540), indicada como MIT no cartão. Não redistribuímos os vídeos. São 320 arquivos distintos por SHA-256, 20 classes, oito identificadores de sinalizante e duas repetições por combinação. O agrupamento pressupõe que os identificadores correspondem a pessoas distintas.

O MediaPipe Holistic extrai 24 quadros por vídeo com rastreamento reiniciado. Usamos cotovelos e pulsos em relação aos ombros, presença de cada mão e posições das pontas dos dedos relativas ao pulso. Reamostramos 16 quadros válidos e calculamos média, desvio, extremos e variação absoluta média. O classificador linear Ridge usa 220 atributos. A padronização é ajustada apenas no treino de cada rodada e incorporada aos pesos na exportação. Nenhum nome de arquivo ou identificador entra nos atributos.

Em oito rodadas, cada pessoa ficou uma vez fora do treino. O modelo acertou 283 de 318 exemplos válidos (88,99%, F1 macro 0,889). As duas gravações de Espelho da pessoa 10 não atingiram três quadros utilizáveis. Contando falhas de extração como erros, foram 283 de 320 (88,44%). A acurácia por pessoa variou de 73,68% a 100%.

Na tela, exigimos diferença mínima de 0,25 entre os dois maiores escores. A regra aceitou 217 dos 318 exemplos, com 214 acertos, três erros e 101 abstenções. A margem não é probabilidade. Este conjunto não mede rejeição de sinais desconhecidos, conversas contínuas ou desempenho em câmeras de usuários. O modelo exportado foi reajustado com todos os exemplos válidos após a avaliação. Para os mesmos quadros, Python e TypeScript concordaram no primeiro colocado em 318 de 318 sequências válidas. Essa verificação de implementação não mede generalização.

## Expressões gramaticais

Fernando Freitas, Felipe Barbosa e Sarajane Peres. [Grammatical Facial Expressions](https://doi.org/10.24432/C59S3R), UCI, [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/). Transformamos as coordenadas Kinect em atributos temporais e treinamos um classificador de nove categorias. Avaliamos segmentos positivos já delimitados por anotação, com pelo menos quatro quadros. Em duas rodadas, cada uma com uma pessoa reservada, foram 89 acertos em 462 segmentos (19,26%, F1 macro 0,182). Só há dois participantes e os exemplos da mesma gravação são correlacionados. O modelo face.json é apenas para pesquisa. Não detecta o início das expressões, não é compatível diretamente com os coeficientes faciais do navegador e não participa da interface.

## Reprodução local

Use Python 3.12, curl e duas instalações separadas. Rode a partir de tools/real_libras em diretório limpo. As versões abaixo reproduzem os componentes centrais usados. O MediaPipe 0.10.21 requer tratamento dos pacotes vazios de mãos, feito localmente no processo de extração. A extração em CPU pode variar entre plataformas.

```bash
python3.12 -m venv .extract
.extract/bin/pip install mediapipe==0.10.21 numpy==1.26.4 opencv-contrib-python==4.11.0.86 protobuf==4.25.8
.extract/bin/python prepare.py
.extract/bin/python extract.py
python3.12 -m venv .train
.train/bin/pip install numpy==2.3.5 scikit-learn==1.8.0
OPENBLAS_NUM_THREADS=1 .train/bin/python train.py
```

Confira evaluation.json e os pesos antes de substituir frontend/src/app/translation/sign-weights.ts. As matrizes de confusão têm rótulos reais nas linhas e previsões nas colunas. O script não publica modelos nem envia dados. Mantenha vídeos e coordenadas fora do repositório.
