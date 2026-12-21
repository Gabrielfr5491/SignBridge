# Experimentos de tradução textual com um corpus real

Data: 21/12/2026.

## Proveniência

Fonte: Lima, Manuella; França, Daniel; Silva, Diego; Albuquerque, Dilainne;
Lacerda, Daniel; Costa, Rostand; Souza Filho, Guido; Araújo, Tiago (2025),
[pt-br2libras-gloss, v2](https://doi.org/10.17632/ryj88ckjww.2), Mendeley Data.
[Artigo dos autores](https://doi.org/10.1016/j.dib.2025.111911).
Licença do corpus: [CC BY-SA 4.0](https://creativecommons.org/licenses/by-sa/4.0/).
O ZIP oficial de 11,4 MB foi baixado pela página do Mendeley, e o CSV extraído
(31.292.736 bytes) teve SHA-256 verificado contra o catálogo:
`de0f1ddf8368b7f343b07c00e5f122ac46193d1aea2c36b642e0805c5c73fcbf`.
São 127.349 pares anotados em português e glosa, uma representação escrita de
Libras. Não inclui vídeos, articulação das mãos, expressões faciais ou movimentos
de avatar. Não se deve interpretar um resultado textual como reconhecimento de
câmera ou tradução linguística validada.

Nenhum dado bruto, pesos, modelos de tokenização ou amostra individual foram
publicados. Antes de redistribuir artefatos derivados, revisar atribuição,
indicação de alterações e condições de compartilhamento da licença.

## Treino inicial: unidade de palavra

Usa a divisão determinística por entrada normalizada do treinador do PR #14;
agrupa duplicatas e exclui fontes ambíguas; amostra pseudoaleatória fixa de
20.000 pares de treino curtos (até 16 tokens antes da codificação), vocabulário
aprendido exclusivamente no treino. As três épocas selecionam o checkpoint
pela validação de 250 frases. Teste separado: 500 frases de cada direção.
Entradas longas e ambiguidades são excluídas; o teste não representa tradução
de conversa livre. O erro é distância de edição por token, não uma "acurácia
percentual" semântica.

| Direção | Treino | Época escolhida | Erro de tokens no teste | Frases exatamente iguais |
| --- | ---: | ---: | ---: | ---: |
| Português → glosa | 20.000 | 3 | 55,45% | 3/500 |
| Glosa → português | 20.000 | 2 | 78,70% | 0/500 |

Não promover nenhum desses modelos para produção.

## Reprodução

Ambiente de pesquisa CPU, Python 3.12, PyTorch 2.8.0+cpu,
SentencePiece 0.2.3 para o candidato por subpalavras. A partir de tools:

    uv run python train_text_gloss_word_experiment.py --csv data/private/pt_br2libras_gloss.csv --out data/private/word-forward --epochs 3
    uv run python train_text_gloss_word_experiment.py --csv data/private/pt_br2libras_gloss.csv --out data/private/word-reverse --epochs 3 --reverse
    uv run --with sentencepiece==0.2.3 python train_text_gloss_subword.py --csv data/private/pt_br2libras_gloss.csv --out data/private/subword-forward --epochs 4
    uv run --with sentencepiece==0.2.3 python train_text_gloss_subword.py --csv data/private/pt_br2libras_gloss.csv --out data/private/subword-reverse --epochs 4 --reverse

Use uma pasta fora de versionamento. Os checkpoints são experimentais e não
são carregados pelo servidor de produção. Avalie em exemplos inéditos com
sinalizadores fluentes antes de exportar ou integrar qualquer modelo.

## Movimentos reais da câmera

A versão v4 de [LIBRAS-EQT-UECE](https://doi.org/10.5281/zenodo.21398895)
declara CC BY-NC 4.0 tanto no registro quanto no LICENSE.txt. O download
do arquivo de landmarks não concluiu. Não foi usado no treinamento e não
serve automaticamente ao futuro uso comercial da SignBridge. Os dados
do Captar-Libras exigem acesso autorizado e a licença publicada restringe
o uso comercial. Precisamos de sequências anotadas com consentimento e
licença compatíveis com o produto; os dados textuais acima não resolvem a
extração de sinais da câmera nem a animação dos sinais sem clipe.

## Segunda rodada: subpalavras e mais dados

O tokenizador BPE conjunto (4.096 unidades, aprendido apenas no conjunto de
treino de cada direção) preserva a caixa, representação de pontuação e
marcadores; usa todas as entradas não ambíguas de até 16 tokens em cada
direção. O Transformer compartilha os embeddings de entrada e alvo, treina
quatro épocas e escolhe o menor erro de validação. O teste desta rodada usa
outro bloco determinístico de 500 frases reservadas, sem sobreposição
com o teste inicial. A validação usa as mesmas 250 frases por direção,
permitindo comparar a tendência, mas as amostras de teste são distintas.

| Direção | Treino | Erro de tokens na validação (palavra → subpalavra) | Época escolhida | Erro de tokens no teste | Frases exatamente iguais |
| --- | ---: | ---: | ---: | ---: | ---: |
| Português → glosa | 70.109 | 54,25% → 40,67% | 4 | 39,71% | 99/500 |
| Glosa → português | 55.896 | 80,52% → 68,96% | 3 | 67,99% | 11/500 |

A redução no erro de validação é promissora, mas ambos os modelos continuam
longe do nível necessário para atendimento. A correspondência exata não é
uma medida de equivalência linguística: não substitui avaliação por
sinalizadores fluentes e não demonstra reconhecimento de câmera. O modelo
pode inventar termos ou omitir significado; não publicar os pesos na aplicação.

Para inspecionar localmente um checkpoint experimental:

    uv run --with sentencepiece==0.2.3 python infer_text_gloss_subword.py --model-dir data/private/subword-forward "Onde fica o banheiro?"

A ferramenta carrega apenas pesos e gera um candidato textual explicitamente
não validado. Ela é de pesquisa, não uma API de tradução ou atendimento.
