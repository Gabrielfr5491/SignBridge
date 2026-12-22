# SignBridge · revisão de frases v5

## Aplicativo

Em Conversar neste dispositivo, a API envia a sequência ordenada da janela,
inclusive direção e pistas faciais sem confirmação. Isso permite usar
**Revisar frase inteira** mesmo quando outro sinal cancela o processamento
anterior. Uma atualização cumulativa substitui a janela correspondente.
A sugestão só entra no rascunho com aprovação. Se um trecho for incerto,
limpe o rascunho e repita a frase ou edite manualmente. A revisão automática
fica desabilitada para evitar a omissão silenciosa do trecho.

O teste de integração da API usa classificações simuladas para EU QUERER AGUA.
Os testes do painel simulam atualizações do servidor. Esses testes verificam
o transporte e a revisão, sem medir reconhecimento visual de frases.

## Modelo textual local

O piloto recebe glosas escritas. A câmera do piloto v4 continua limitada
a quatro classes. O modelo textual v5 não foi ativado no serviço web.
Não use o resultado para decisões importantes. Há omissões, invenções e
repetições. Por exemplo, EU TER MEDO [PONTO] gerou “Eu tenho medo medo.”

No pacote extraído, use Python 3.12 e execute os comandos abaixo.

```sh
python -m pip install torch==2.8.0 numpy==1.26.4 sentencepiece==0.2.3
python tools/infer_text_gloss_subword.py --model-dir texto --beam 4 "VOCÊ QUERER CAFÉ [INTERROGAÇÃO]"
python tools/infer_text_gloss_subword.py --model-dir texto --beam 4 "EU PRECISAR AJUDA [PONTO]"
```

Saídas observadas em exemplos manuais foram “Você quer café?” e
“Eu preciso de ajuda.” Esses exemplos podem ocorrer no treino.

## Avaliação

Partimos da época 13 do [piloto v4](treino-v4.md), com o mesmo tokenizador.
Filtramos glosas curtas com EU, VOCÊ, VOCÊS, NÓS ou TU e referência em
português terminada em ponto, interrogação ou exclamação. Isso seleciona
frases com pronomes, sem garantir que pertençam a um diálogo.
Mantivemos a divisão original por glosa, excluindo os primeiros 2.000
itens de teste ordenados por hash antes do filtro. Restaram 8.435 pares de
treino, 1.082 de validação e 768 de teste. Usamos 250 para selecionar a
época pelo menor erro de tokens e os mesmos 500 para comparar os métodos.

| Pesos | Alternativas por etapa | Frases exatas | Erro de tokens |
| --- | ---: | ---: | ---: |
| v4 | 1 | 49/500 | 41,17% |
| época 14 | 1 | 55/500 | 41,39% |
| v4 | 4 | 54/500 | 40,49% |
| época 16 | 4 | 60/500 | 39,20% |

A comparação inclui pontuação e diferencia maiúsculas. Um erro de token
pode trocar o sentido. A correspondência exata também rejeita paráfrases
corretas. O ganho observado é pequeno e não demonstra fluência ou precisão
em vídeos. As duas rodadas reutilizam o conjunto de avaliação.

Para reproduzir a partir do modelo textual v4, use os dois CSVs originais
na mesma ordem. Para a primeira rodada substitua 4 por 1 e use outra saída.

```sh
python tools/train_text_gloss_subword.py --reverse --refine --dialogue --beam 4 --epochs 5 --csv verified.csv --bilingual base.csv --warm-start texto4 --out texto5
```

Fontes dos pesos e do tokenizador adaptados sob [CC BY-SA 4.0](https://creativecommons.org/licenses/by-sa/4.0/):
Lima et al., [VLibrasBD v2](https://doi.org/10.17632/ryj88ckjww.2) e
Silva et al., [corpus bilíngue](https://doi.org/10.17632/v7gyc4fvrc.1).
O pacote inclui o modelo da época 16, as métricas e o código, sem os CSVs.
