# Do português para os sinais do avatar

Escolhe os sinais de Libras de uma frase em português e a ordem deles.

- `reader.onnx` lê a frase; `picker.onnx` escolhe um sinal de cada vez; `lexicon.bin.gz` diz que sinais cada palavra pode ter.
- **Origem dos dados:** [VLibrasBD](https://doi.org/10.17632/ryj88ckjww.2), do LAViD-UFPB, com frases traduzidas por pessoas; frequências de palavras do [wordfreq](https://github.com/rspeer/wordfreq); e frases, expressões e sentidos de atendimento escritos neste projeto, em [`tools/libras_translation`](../../tools/libras_translation).
- **Licença:** [CC BY-SA 4.0](https://creativecommons.org/licenses/by-sa/4.0/deed.pt-br), a mesma do VLibrasBD e do wordfreq. Os sinais do avatar, em [`models/avatar-signs`](../avatar-signs), continuam GPL-3.0.
- **O que mudou em relação aos dados (dezembro de 2026):** as frases foram usadas para treinar uma rede e para contar que sinais as pessoas usam para cada palavra. Nenhuma frase do VLibrasBD está nestes arquivos.

"VLibras" é só o nome do projeto de onde os dados vêm. O SignBridge não é o VLibras e não tem o endosso do LAViD, da UFPB nem do governo brasileiro.

Resultados, limites e como refazer: [`docs/ml/libras-translation.md`](../../docs/ml/libras-translation.md).
