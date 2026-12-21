# Treinamento experimental com os acervos de mãos da UFPR (21/12/2026)

**Não instalado no Tradutor.** São dois problemas de reconhecimento de mãos e um experimento de transferência para a sequência de sinais. Nenhum deles traduz conversas naturais, e nenhum peso ou dado pessoal é redistribuído.

## Proveniência e cobertura

1. [PET Computação UFPR – Tradutor de Libras](https://github.com/PETComputacaoUFPR/tradutor_libras), revisão `aeff670831a34d4e9a45503f47ce21c25370f40d`. Todos os 14 arquivos por participante, com 5.801 exemplos de coordenadas MediaPipe e 21 letras estáticas (A, B, C, D, E, F, G, I, L, M, N, O, P, Q, R, S, T, U, V, W, Y). Não inclui H, J, K, X e Z, com movimento. O projeto documenta coleta voluntária e licença MIT geral de software; licença/consentimento explícitos de redistribuição comercial das coordenadas e pesos derivados ainda precisam de confirmação separada. Uso privado de pesquisa. O download verifica o SHA Git de cada blob, tamanho e digest agregado SHA256 `36f8fa94fbbb986491a9760eea9e3a8acd5d52dcd66f194896748506f8865e02`. Os pickles contêm estruturas primitivas e são lidos com unpickler que proíbe classes/referências externas.
2. [LIBRAS-HC-RGBDS (UFPR, 2013)](https://web.inf.ufpr.br/vri/databases/brazilian-sign-language-libras-hand-configurations-database/), Porfirio, Wiggers, Oliveira e Weingaertner, *LIBRAS Sign Language Hand Configuration Recognition Based on 3D Meshes*, IEEE SMC 2013. Utilizado o [arquivo pré-processado IN_2i do autor](https://web.inf.ufpr.br/vri/alumni/andres-jesse-porfirio-msc-2013/), SHA256 `52b915384c07750d6546154c7d69d1ff6168a0cd609740b9dc4251b15a3c91d9`. Verifiquei **todas as 1.220 silhuetas**, duas vistas por gravação, **610 gravações representadas**, 5 pessoas e 61 classes de configuração de mão numeradas de 0 a 60, duas repetições por pessoa. Sem arquivos ausentes. A fonte autoriza pesquisa não comercial com atribuição. O arquivo bruto de 9.362.575.360 bytes foi acessível e seu índice de 12 arquivos aninhados inspecionado; não foram baixados nem treinados todos os frames RGBD: foram usados todos os frames selecionados e publicados pelos autores no IN_2i. Não confundir 61 formatos de mão com 61 palavras, nem afirmar reconhecimento em câmera com esses recortes.

## Protocolo

Leave-one-person-out: 14 rodadas para PET e 5 para IN_2i. Cada exemplo é avaliado uma vez fora do treinamento do respectivo participante, depois os dois modelos experimentais são ajustados com todos os exemplos. Comparação de classificadores não é uma avaliação independente final, já que a seleção do candidato usa esse mesmo benchmark. O modelo PET compara dados originais, geometria normalizada, geometria com distâncias entre articulações e árvores. O IN_2i mantém proporções das silhuetas, extrai HOG e perfis de ocupação e compara vista inicial, final e a combinação de ambas. Ambas as imagens da mesma gravação e todas as gravações de uma pessoa ficam no mesmo particionamento. Sem metadados de localização/identidade como entradas.

| Tarefa / modelo | Acertos | Acurácia de classificação |
|---|---:|---:|
| PET SVM coordenadas brutas | 4734/5801 | 81,61% |
| PET SVM geometria | 5428/5801 | 93,57% |
| PET SVM geometria + distâncias | 5525/5801 | 95,24% |
| PET ExtraTrees geometria | 5117/5801 | 88,21% |
| IN_2i vista inicial | 415/610 | 68,03% |
| IN_2i vista final | 391/610 | 64,10% |
| IN_2i duas vistas | 554/610 | 90,82% |

As duas vistas oficiais isolam a mão e foram escolhidas manualmente; não equivalem a uma webcam. O melhor PET ainda confunde letras em pessoas inéditas; sinais dinâmicos e negativos naturais faltam. Resultados não devem ser usados para declarar que o SignBridge tem 95% de precisão geral.

## Reprodução

```sh
# Somente em ambiente de pesquisa, respeitando as condições das fontes.
python tools/download_ufpr_hand_research.py --out private/ufpr --research-only
python tools/train_ufpr_hand_research.py --pet private/ufpr/pet/datasets/data --in2i private/ufpr/in2i.tar.gz --out private/ufpr/models
python tools/train_ufpr_transfer_ctc.py --pet private/ufpr/pet/datasets/data --data private/minds-landmarks --out private/ufpr/transfer --epochs 12 --pretrain-epochs 20
PYTHONPATH=tools python -m unittest discover -s tools/tests -p test_ufpr_hand_research.py -v
```

Dependências experimentais: numpy, scikit-learn, pillow, scikit-image, joblib, pyarrow e PyTorch CPU. Os pesos ficam locais e privados; não enviar as coordenadas, silhuetas ou checkpoints para o GitHub. A base IN_2i não tem coordenadas MediaPipe: seus resultados não são misturados diretamente ao encoder de transferência.

## Transferência para reconhecimento contínuo

Pré-treinei uma rede MLP para representar os 5.801 exemplos PET das 21 letras (20 épocas, todos os participantes), com variações de escala, espelhamento e pequenos ruídos. Congelei seu encoder e avaliei as representações de cada mão em um CTC convolucional causal para sequências montadas a partir de gravações MINDS-Libras. Máscaras de presença zeram embeddings de mãos ausentes. Treino, validação e teste MINDS usam os mesmos grupos e sequências do benchmark anterior (1.200/350/350); quatro classes MINDS continuam excluídas. Não sabemos se existe algum participante comum entre as duas fontes; não foi feita identificação pessoal. Nenhuma avaliação usa diálogos contínuos reais.

| Modelo | Erro de glosas validação | Exatas validação | Erro de glosas teste | Exatas teste | Desconhecidos aceitos teste |
|---|---:|---:|---:|---:|---:|
| Conv MINDS anterior, sem PET (limiar .95) | 20,47% | 158/350 | 36,47% | 90/350 | 22/40 |
| Conv + encoder PET, época 4 (limiar .85) | 16,65% | 191/350 | 43,03% | 67/350 | 27/40 |

O novo encoder melhora a validação mas **piora o teste**, inclusive nos controles fora do vocabulário. Não substitui o candidato anterior. Ambos rejeitaram os 87 controles congelados artificiais; isso não prova rejeição de movimentos naturais. Diferenças de câmera, coordenadas e domínio do alfabeto estático podem contribuir; isso precisa de estudo adicional. O resultado explícito desta rodada é a melhoria do reconhecimento estático de letras e configurações de mãos, não ganho comprovado na conversa contínua. Para o uso real, testar em gravações consentidas de frases e diálogos, com tradutores/usuários fluentes avaliando compreensão e autorização comercial das fontes.

Testes mecânicos locais: 5 testes de segurança de leitura, normalização geométrica, proporção de silhueta, rejeição de imagem vazia e transferência causal passaram; não são medidas de acurácia.
O downloader reproduziu os hashes de todos os arquivos em uma segunda pasta de teste.
