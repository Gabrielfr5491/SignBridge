# Reconhecimento contínuo experimental com movimentos reais (21/12/2026)

**Não publicado no produto.** O objetivo é testar um decodificador que mantenha contexto entre blocos de frames, não traduzir uma conversa livre. Não se trata de uma medição de compreensão de Libras natural.

## Dados e metodologia

- Fonte: [MINDS-Libras](https://doi.org/10.5281/zenodo.2667329), CC BY 4.0 no corpus de origem; coordenadas derivadas por `danielelvs/minds_mediapipe`. A licença específica das coordenadas derivadas ainda necessita confirmação antes de distribuição. Nenhum dado ou peso publicado.
- 800 gravações isoladas reais, oito sinalizadores, 20 classes. Quatro classes (Amarelo, America, Espelho, Sapo) inteiramente excluídas do treino e examinadas como movimentos desconhecidos. Restam 16 classes conhecidas.
- Separação de participantes: treino 1, 2, 5, 6; validação 8, 10; teste 11, 12. São os mesmos participantes de pesquisas anteriores, portanto o benchmark é exploratório e não uma auditoria nova ou independente.
- Foram compostas 1.200 sequências de treino, 350 de validação e 350 de teste, com 2–5 sinais reais de um mesmo participante, 18–32 frames reamostrados por sinal e pausas artificiais de 0–6 frames. Combinações de classes separadas por hash antes de treino/avaliação. Ordem aleatória: **não são frases gramaticais em Libras**, nem capturam coarticulação, expressões faciais ou diálogos. A quantidade de sequências não é a quantidade de novas gravações.
- Controles: 87 sequências por divisão de avaliação congeladas artificialmente a partir de um frame real e 40 gravações reais de sinais desconhecidos, sem a respectiva classe no treino. Os controles congelados não são filmagens reais de descanso/ruído. Não se mede latência da câmera.
- CTC com GRU causal, variante com perda de classificação por frame mais forte, variante GRU pré-treinada em sinais unitários e convolução causal dilatada com variação geométrica. Seleção da época e limiar por erro de glosas + 0,3 vezes falso positivo estático e 0,3 vezes falso positivo desconhecido na validação, antes de calcular o teste. O teste foi reutilizado entre experimentos; não serve como confirmação de generalização.
- O estado temporal incremental conserva a última observação, histórico causal e o último símbolo CTC. A saída é hipótese privada, nunca confirma nem envia mensagem. Repetições de um sinal separado por blank podem ser mantidas; máscaras ausentes não viram detecção. Layout de 150 coordenadas normalizadas em imagem, incompatível com a interface pública de 186 coordenadas sem adaptação e calibração.

## Reprodução

Execute no ambiente de pesquisa, após obter os dados autorizados com `download_minds_selected.py` e as dependências PyTorch CPU, NumPy e PyArrow:

```sh
python tools/train_minds_sequence_ctc.py --data private/minds-landmarks --out private/sequence-gru --epochs 12 --count 1200
python tools/train_minds_sequence_ctc.py --data private/minds-landmarks --out private/sequence-frame --epochs 20 --count 1200 --frame-weight .65
python tools/train_minds_sequence_ctc.py --data private/minds-landmarks --out private/sequence-conv --epochs 20 --count 1200 --frame-weight .25 --architecture conv
python tools/train_minds_sequence_ctc.py --data private/minds-landmarks --out private/sequence-pretrain --epochs 12 --count 1200 --pretrain-epochs 15
python tools/assess_sequence_agreement.py --data private/minds-landmarks --checkpoints private/sequence-conv/stream-ctc.pt private/sequence-pretrain/stream-ctc.pt --out private/agreement.json
PYTHONPATH=tools python -m unittest discover -s tools/tests -p 'test_sequence_ctc.py' -v
```

`infer_minds_sequence_ctc.py` recebe um arquivo local `.npy` com a matriz de características compatível e produz glosas hipotéticas sem enviar dados. Não aceita vídeos/câmera diretamente.

## Próxima etapa

O corpus [LIBRAS-EQT-UECE v4](https://doi.org/10.5281/zenodo.21398895) contém frases gravadas, porém seus landmarks não puderam ser baixados (HTTP 403 por acesso direto, download por navegador expirou). A licença CC BY-NC 4.0 limita eventual uso a pesquisa não comercial. [CAPTAR-Libras](https://verlab.github.io/captar-libras/) exige acesso autorizado e possui limitações de uso. Para o objetivo comercial do SignBridge, obter material licenciado e consentido especificamente para o uso previsto; avaliar frases contínuas e diálogos espontâneos reais com participantes inéditos, movimentos fora do vocabulário, pausas reais, condições de câmera e avaliação linguística por pessoas surdas fluentes. O pipeline de texto/glosas não substitui a parte visual da tradução.

## Resultados experimentais

| Modelo | Época | Limiar | Sequências exatas (valid.) | Sequências exatas (teste) | Erro de glosas teste | Falsos desconhecidos (teste) | Falsos congelados (teste) |
|---|---:|---:|---:|---:|---:|---:|---:|
| GRU base | 12 | 0.85 | 134/350 | 2/350 | 90.03% | 7/40 | 0/87 |
| GRU perda de frame .65 | 2 | 0.0 | 0/350 | 0/350 | 100.00% | 0/40 | 0/87 |
| GRU com pré-treino | 12 | 0.95 | 123/350 | 86/350 | 37.84% | 27/40 | 0/87 |
| Conv causal + variação geométrica | 5 | 0.95 | 158/350 | 90/350 | 36.47% | 22/40 | 0/87 |

A configuração de convolução reduziu o erro de glosas no teste de 90,03% para 36,47% em relação à GRU base no limiar escolhido pela validação, mas ainda errou a sequência inteira em 260/350 casos e aceitou 22/40 gestos de classes excluídas. A configuração com perda auxiliar .65 degenerou para blank; zero falsos positivos não implica bom reconhecimento. O limiar não é suficiente para garantir rejeição de sinais desconhecidos. Nenhum candidato atende a uma meta de uso real.

Os oito testes mecânicos passaram localmente, incluindo equivalência entre blocos e lote, ausência de acesso a frames futuros e repetição CTC entre blocos. Não representam a acurácia de Libras.

A concordância entre Conv (limiar .95) e GRU pré-treinado (limiar .95) foi testada sem ajustar parâmetros no teste. Na validação, os dois emitiram a mesma sequência não vazia em 110/350 casos, sendo 80 exatas; no teste, 67/350 foram aceitas, 47 exatas e 20 erradas (70,15% entre aceitas, cobertura 19,14%). Ainda aceitaram 5/40 sinais desconhecidos reais. Divergência/ausência de saída pode sinalizar necessidade de revisão; concordância **não confirma** uma tradução correta.
