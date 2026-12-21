# Revisão temporal de sequências de Libras (experimento)
21/12/2026. **Não disponibilizar os pesos em produção.** O conjunto MINDS-Libras (DOI 10.5281/zenodo.2667329) contém sinais isolados. As sequências deste teste concatenam gravações reais de uma mesma pessoa, mas não são frases naturais, coarticulação ou diálogo em Libras. O arquivo derivado de landmarks não teve seus direitos de redistribuição comercial confirmados. Dados e pesos não estão incluídos.

## Comparação
Usamos os mesmos 800 clips (8 pessoas, 20 classes) e a partição anterior de pessoas, com 16 conceitos conhecidos e quatro desconhecidos, 350 sequências de validação e 350 de teste; a partição de teste já tinha sido usada em outras experiências. A mistura 80% ConvCTC + 20% GRU pré-treinada, limiar .70, duração mínima 2 frames e ponte de até 2 frames em repetições, foi escolhida **somente na validação**, entre quatro misturas e combinações de limiar/duração/ponte. Não confundir ponte de falhas curtas com reconhecimento de repetições linguísticas; uma pausa verdadeira longa é mantida.

| Modelo/revisão | Validação exata | Teste exato | GER teste | Desconhecidos aceitos (40) |
|---|---:|---:|---:|---:|
| ConvCTC anterior | 158/350 | 90/350 | 36,47% | 22 |
| Mistura + revisão temporal | 215/350 | 128/350 | 28,20% | 28 |
| Refinador BiGRU de turno terminado, 10 épocas, seleção na época 4 | 185/350 | 78/350 | 39,38% | 21 |

Todos os três produziram zero sugestões nos 87 controles artificialmente congelados; isso **não** prova rejeição de silêncio ou movimento não linguístico natural. A busca por feixes CTC não funcionou com a mistura dos dois modelos (0/350 exatas e 40/40 desconhecidos aceitos sem filtro), aparentemente porque o posterior combinado insere muitos tokens espúrios. Não promovemos nenhum experimento. A revisão temporal melhora sequências construídas, mas aceita mais sinais desconhecidos e erra 219 das 347 sequências de teste aceitas. O refinador bidirecional usa todo o turno e não é streaming causal. Nenhum novo peso foi implantado.

## Reprodução
Os scripts dependem de torch, numpy, pyarrow e dos treinadores MINDS anteriores. Com os arquivos de landmarks e checkpoints privados já obtidos conforme `continuous-minds-research.md`:
```sh
python tools/assess_minds_prefix_beam.py --data <landmarks> --checkpoints <conv.pt> <pretrain.pt> --out <metrics.json>
python tools/assess_minds_temporal_review.py --data <landmarks> --checkpoints <conv.pt> <pretrain.pt> --out <metrics.json>
python tools/train_minds_whole_turn.py --data <landmarks> --checkpoint <conv.pt> --out <private-directory> --epochs 10
python -m unittest discover -s tools/tests -p 'test_minds_prefix_beam.py'
python -m unittest discover -s tools/tests -p 'test_minds_temporal_review.py'
```

## Dados de diálogo reais
- LIBRAS-EQT-UECE v4: 123 frases controladas, acesso de pesquisa não comercial; arquivo de landmarks (773,6 MB) recusado por HTTP 403 no ambiente e tentativas anteriores no navegador excederam o tempo. Não foi treinado.
- Skelibras (https://github.com/luqsthunder/Skelibras): segmentos extraídos de conversas, licença explicitamente não comercial e sem redistribuição. Primeiro link público do arquivo retornou página inexistente. Não usado.
- CAPTAR-Libras (https://verlab.github.io/captar-libras/): dados de frases reais, glosas e sinais faciais, acesso condicionado. Não foi solicitada autorização, nem feita cópia.
- Corpus Libras UFSC (https://corpuslibras.ufsc.br/espacointerativo/perguntas/view/6): orientações exigem aprovação ética do projeto de pesquisa; não foram baixados vídeos pessoais.

Próximo passo obrigatório: conjunto contínuo licenciado/consentido, novas pessoas, validação independente, frases naturais e negativas em webcam; métricas de compreensão e erro de sentido. Não substituir intérprete ou usar para decisões clínicas.
