# Sinais do avatar

10.843 movimentos de sinais de Libras, com 16.886 nomes, adaptados ao avatar do SignBridge.

- **Origem:** sinais livres do LAViD-UFPB (`vlibras-dictionary-sources`, commit `f8ddb378affd0d6da42f04c9fc888dafe1cc1299`), exportados por [PM-Monte/libras-livre-sinais](https://huggingface.co/datasets/PM-Monte/libras-livre-sinais) (revisão `e4d6db7cb993c70c51722b943be5c868ee8d5600`).
- **Licença:** GPL-3.0, no arquivo [LICENSE](LICENSE), que vale para esta pasta e para o que ela contém.
- **Código-fonte correspondente:** os `.blend` originais estão em [PM-Monte/libras-livre-blend](https://huggingface.co/datasets/PM-Monte/libras-livre-blend); as mudanças feitas aqui, em [`tools/avatar_signs`](../../tools/avatar_signs).
- **O que mudou (dezembro de 2026):** os movimentos foram transferidos para outro esqueleto, reamostrados a 20 quadros por segundo e comprimidos. Os sinais feitos com a mão esquerda foram espelhados para a direita.

"VLibras" é só o nome do projeto de onde os sinais vêm. O SignBridge não é o VLibras e não tem o endosso do LAViD, da UFPB nem do governo brasileiro.

Formato e como refazer: [`docs/avatar-signs.md`](../../docs/avatar-signs.md).
