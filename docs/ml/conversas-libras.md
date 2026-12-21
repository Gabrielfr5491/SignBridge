# Onde encontrar conversas em Libras

## Inventário de Libras da UFSC

O [catálogo da Universidade Federal de Santa Catarina](https://corpuslibras.ufsc.br/dados/dado/porprojeto/Invent%C3%A1rio%20Libras?lang=ptbr)
inclui conversação livre e conversas temáticas em dupla. Exemplos sobre
[tecnologia](https://corpuslibras.ufsc.br/dados/dado/view?id=328) e
[trânsito](https://corpuslibras.ufsc.br/dados/dado/view?id=329).

O [termo de cadastro](https://corpuslibras.ufsc.br/registrar?lang=ptbr)
prevê pesquisa ou ensino, uso do ELAN, devolução das transcrições e dos
resultados e citação da fonte e do responsável. O acesso às anotações EAF
[exige cadastro](https://corpuslibras.ufsc.br/espacointerativo/perguntas/view/13?lang=ptbr).
A [orientação da UFSC para pesquisa](https://corpuslibras.ufsc.br/espacointerativo/perguntas/view/6?lang=ptbr)
pede submissão do projeto ao comitê de ética. Antes de treinar, confirmar
com a [equipe](https://corpuslibras.ufsc.br/contato) se a finalidade, a
extração de movimentos, o uso comercial e a distribuição dos pesos estão
cobertos. Nenhuma dessas permissões foi presumida.

## Frases com vídeos e anotações

O [Captar-Libras](https://verlab.github.io/captar-libras/) descreve 375 frases
da área médica sinalizadas por 78 pessoas. É um candidato para reconhecer
frases contínuas. Não há evidência de diálogos espontâneos entre pessoas
nessa descrição.

No [inventário de arquivos](https://huggingface.co/datasets/cauamp/captarlibras/tree/b36647939e4bbda673b15704f2fc0f445720a7c4)
há 24.629 arquivos EAF e 24.203 MP4. Ao retirar os diretórios e os sufixos
`_CONV--ZED-RGB.eaf` e `_RAW.mp4`, encontramos 22.358 pares com nomes
correspondentes. São 18.093 em treino, 2.089 em desenvolvimento e 2.176
em teste, conforme as pastas dos vídeos. A comparação é apenas de nomes.
O conteúdo, o sincronismo e a separação dos participantes não foram verificados.

O [formulário dos autores](https://huggingface.co/datasets/cauamp/captarlibras)
exige dados do projeto, responsável e instituição. A aprovação é manual.
A licença CC BY-NC-ND 4.0 restringe o uso comercial e a distribuição de
adaptações. Não publicar os arquivos nem presumir autorização para o produto.

## Anotações linguísticas e texto

- [Estudo de negação em Libras](https://doi.org/10.5281/zenodo.23420446).
  O [registro DataCite](https://api.datacite.org/dois/10.5281/zenodo.23420446)
  declara CC BY 4.0 e descreve arquivos ELAN com 475 frases negativas de
  dez pessoas em 3 h 13 min de material anotado. A fonte é a seção Surdos
  de Referência, distinta do inventário de conversas abaixo. O Zenodo
  devolveu HTTP 403 nesta rede. Não confirmamos o conteúdo dos arquivos
  nem permissão sobre os vídeos originais.
- [Silva et al., libras_bilingual_dataset v1](https://doi.org/10.17632/v7gyc4fvrc.1),
  CC BY-SA 4.0. O CSV verificado contém 68.029 linhas de dados. Depois de
  normalizar Unicode em NFC, aplicar casefold e uniformizar espaços nas duas
  colunas, restam 68.022 pares distintos. Destes, 65.235 também aparecem no
  [VLibrasBD v2](real-training.md). Os 2.787 pares restantes exigem revisão
  antes de uma nova divisão por entrada. São exemplos escritos sem vídeo.
  SHA-256 do CSV verificado contra o catálogo Mendeley
  `2da579cbcfb4a7c5b3e170b32475ef618977071ae7b810cb05816059934a35e6`.

## Outras fontes verificadas

- [Skelibras](https://github.com/luqsthunder/Skelibras/tree/a574f156faee97b4ae77f64b0c34f9d35c58b29d)
  descreve conversas segmentadas e contínuas. O índice CSV contém sinais,
  limites temporais e identificadores locais de interlocutor. Os cinco
  links de download dos esqueletos retornaram HTTP 404 na consulta.
  A [licença](https://github.com/luqsthunder/Skelibras/blob/a574f156faee97b4ae77f64b0c34f9d35c58b29d/LICENSE)
  restringe também métodos e modelos ao uso não comercial e proíbe publicar
  ou redistribuir dados e derivados. Não incorporar ao produto.
- [Libras-UFPel](https://aclanthology.org/2026.propor-1.112/) descreve
  um lote inicial de 1.200 frases lematizadas com acesso em níveis previsto
  após validação. O artigo não comprova liberação para treino comercial.

## Como avaliar os dados antes do treino

1. Conferir no ELAN quais trilhas correspondem a cada pessoa, mão, glosa
   e tradução. Verificar alinhamento com a câmera e registrar lacunas.
   Várias câmeras da mesma sessão não são exemplos independentes.
2. Anotar limites de turnos e sobreposições com pessoas fluentes. Não
   duplicar automaticamente uma glosa bimanual nem tratar falta de
   transcrição como repouso.
3. Criar o [manifesto de treino](continuous-translation.md) com identificadores
   pseudônimos estáveis, `conversation_id` e `turn_index`. Manter a sessão
   e todos os seus participantes na mesma divisão. Registrar a licença e
   verificar o consentimento antes de habilitar o treino.
4. Reservar diálogos completos inéditos para avaliação. Medir erros de
   glosas e revisar se a tradução preserva negação, referência e contexto.

O [piloto MINDS](minds-sequences.md) segue separado. Nenhuma conversa
desses acervos entrou no treino ou foi copiada para o repositório.

## Índice de consulta da UFSC

Das 567 fichas consultadas, 105 continham “conversação” no campo de
tags. Outras cinco tinham a categoria “Conversa” ou “Conversação”.
As 110 fichas abaixo incluem 12 classificadas como conversação livre.
A contagem se refere a registros do catálogo. A disponibilidade e a
qualidade das glosas e traduções por turno ainda precisam de verificação.

| Categoria | Fichas | Links para o catálogo |
| --- | ---: | --- |
| Conversação livre | 12 | [338](https://corpuslibras.ufsc.br/dados/dado/view?id=338), [373](https://corpuslibras.ufsc.br/dados/dado/view?id=373), [407](https://corpuslibras.ufsc.br/dados/dado/view?id=407), [448](https://corpuslibras.ufsc.br/dados/dado/view?id=448), [499](https://corpuslibras.ufsc.br/dados/dado/view?id=499), [549](https://corpuslibras.ufsc.br/dados/dado/view?id=549), [578](https://corpuslibras.ufsc.br/dados/dado/view?id=578), [637](https://corpuslibras.ufsc.br/dados/dado/view?id=637), [780](https://corpuslibras.ufsc.br/dados/dado/view?id=780), [853](https://corpuslibras.ufsc.br/dados/dado/view?id=853), [888](https://corpuslibras.ufsc.br/dados/dado/view?id=888), [946](https://corpuslibras.ufsc.br/dados/dado/view?id=946) |
| Assi. surdo | 16 | [332](https://corpuslibras.ufsc.br/dados/dado/view?id=332), [363](https://corpuslibras.ufsc.br/dados/dado/view?id=363), [413](https://corpuslibras.ufsc.br/dados/dado/view?id=413), [455](https://corpuslibras.ufsc.br/dados/dado/view?id=455), [456](https://corpuslibras.ufsc.br/dados/dado/view?id=456), [457](https://corpuslibras.ufsc.br/dados/dado/view?id=457), [458](https://corpuslibras.ufsc.br/dados/dado/view?id=458), [464](https://corpuslibras.ufsc.br/dados/dado/view?id=464), [542](https://corpuslibras.ufsc.br/dados/dado/view?id=542), [572](https://corpuslibras.ufsc.br/dados/dado/view?id=572), [643](https://corpuslibras.ufsc.br/dados/dado/view?id=643), [779](https://corpuslibras.ufsc.br/dados/dado/view?id=779), [814](https://corpuslibras.ufsc.br/dados/dado/view?id=814), [852](https://corpuslibras.ufsc.br/dados/dado/view?id=852), [887](https://corpuslibras.ufsc.br/dados/dado/view?id=887), [945](https://corpuslibras.ufsc.br/dados/dado/view?id=945) |
| Conversa | 5 | [374](https://corpuslibras.ufsc.br/dados/dado/view?id=374), [497](https://corpuslibras.ufsc.br/dados/dado/view?id=497), [548](https://corpuslibras.ufsc.br/dados/dado/view?id=548), [556](https://corpuslibras.ufsc.br/dados/dado/view?id=556), [580](https://corpuslibras.ufsc.br/dados/dado/view?id=580) |
| Conversação | 3 | [468](https://corpuslibras.ufsc.br/dados/dado/view?id=468), [471](https://corpuslibras.ufsc.br/dados/dado/view?id=471), [815](https://corpuslibras.ufsc.br/dados/dado/view?id=815) |
| Copa 2014 | 14 | [323](https://corpuslibras.ufsc.br/dados/dado/view?id=323), [333](https://corpuslibras.ufsc.br/dados/dado/view?id=333), [412](https://corpuslibras.ufsc.br/dados/dado/view?id=412), [454](https://corpuslibras.ufsc.br/dados/dado/view?id=454), [465](https://corpuslibras.ufsc.br/dados/dado/view?id=465), [502](https://corpuslibras.ufsc.br/dados/dado/view?id=502), [541](https://corpuslibras.ufsc.br/dados/dado/view?id=541), [573](https://corpuslibras.ufsc.br/dados/dado/view?id=573), [642](https://corpuslibras.ufsc.br/dados/dado/view?id=642), [778](https://corpuslibras.ufsc.br/dados/dado/view?id=778), [813](https://corpuslibras.ufsc.br/dados/dado/view?id=813), [851](https://corpuslibras.ufsc.br/dados/dado/view?id=851), [886](https://corpuslibras.ufsc.br/dados/dado/view?id=886), [944](https://corpuslibras.ufsc.br/dados/dado/view?id=944) |
| Escola surdo ouvinte | 14 | [324](https://corpuslibras.ufsc.br/dados/dado/view?id=324), [325](https://corpuslibras.ufsc.br/dados/dado/view?id=325), [334](https://corpuslibras.ufsc.br/dados/dado/view?id=334), [453](https://corpuslibras.ufsc.br/dados/dado/view?id=453), [466](https://corpuslibras.ufsc.br/dados/dado/view?id=466), [501](https://corpuslibras.ufsc.br/dados/dado/view?id=501), [540](https://corpuslibras.ufsc.br/dados/dado/view?id=540), [574](https://corpuslibras.ufsc.br/dados/dado/view?id=574), [641](https://corpuslibras.ufsc.br/dados/dado/view?id=641), [777](https://corpuslibras.ufsc.br/dados/dado/view?id=777), [812](https://corpuslibras.ufsc.br/dados/dado/view?id=812), [850](https://corpuslibras.ufsc.br/dados/dado/view?id=850), [885](https://corpuslibras.ufsc.br/dados/dado/view?id=885), [943](https://corpuslibras.ufsc.br/dados/dado/view?id=943) |
| Manifestação | 16 | [327](https://corpuslibras.ufsc.br/dados/dado/view?id=327), [335](https://corpuslibras.ufsc.br/dados/dado/view?id=335), [371](https://corpuslibras.ufsc.br/dados/dado/view?id=371), [410](https://corpuslibras.ufsc.br/dados/dado/view?id=410), [452](https://corpuslibras.ufsc.br/dados/dado/view?id=452), [467](https://corpuslibras.ufsc.br/dados/dado/view?id=467), [500](https://corpuslibras.ufsc.br/dados/dado/view?id=500), [535](https://corpuslibras.ufsc.br/dados/dado/view?id=535), [539](https://corpuslibras.ufsc.br/dados/dado/view?id=539), [575](https://corpuslibras.ufsc.br/dados/dado/view?id=575), [640](https://corpuslibras.ufsc.br/dados/dado/view?id=640), [776](https://corpuslibras.ufsc.br/dados/dado/view?id=776), [811](https://corpuslibras.ufsc.br/dados/dado/view?id=811), [849](https://corpuslibras.ufsc.br/dados/dado/view?id=849), [884](https://corpuslibras.ufsc.br/dados/dado/view?id=884), [942](https://corpuslibras.ufsc.br/dados/dado/view?id=942) |
| Tecnologia | 15 | [328](https://corpuslibras.ufsc.br/dados/dado/view?id=328), [336](https://corpuslibras.ufsc.br/dados/dado/view?id=336), [376](https://corpuslibras.ufsc.br/dados/dado/view?id=376), [409](https://corpuslibras.ufsc.br/dados/dado/view?id=409), [450](https://corpuslibras.ufsc.br/dados/dado/view?id=450), [451](https://corpuslibras.ufsc.br/dados/dado/view?id=451), [498](https://corpuslibras.ufsc.br/dados/dado/view?id=498), [538](https://corpuslibras.ufsc.br/dados/dado/view?id=538), [576](https://corpuslibras.ufsc.br/dados/dado/view?id=576), [639](https://corpuslibras.ufsc.br/dados/dado/view?id=639), [775](https://corpuslibras.ufsc.br/dados/dado/view?id=775), [810](https://corpuslibras.ufsc.br/dados/dado/view?id=810), [848](https://corpuslibras.ufsc.br/dados/dado/view?id=848), [883](https://corpuslibras.ufsc.br/dados/dado/view?id=883), [941](https://corpuslibras.ufsc.br/dados/dado/view?id=941) |
| Transito | 15 | [329](https://corpuslibras.ufsc.br/dados/dado/view?id=329), [337](https://corpuslibras.ufsc.br/dados/dado/view?id=337), [408](https://corpuslibras.ufsc.br/dados/dado/view?id=408), [449](https://corpuslibras.ufsc.br/dados/dado/view?id=449), [469](https://corpuslibras.ufsc.br/dados/dado/view?id=469), [470](https://corpuslibras.ufsc.br/dados/dado/view?id=470), [534](https://corpuslibras.ufsc.br/dados/dado/view?id=534), [537](https://corpuslibras.ufsc.br/dados/dado/view?id=537), [577](https://corpuslibras.ufsc.br/dados/dado/view?id=577), [638](https://corpuslibras.ufsc.br/dados/dado/view?id=638), [774](https://corpuslibras.ufsc.br/dados/dado/view?id=774), [809](https://corpuslibras.ufsc.br/dados/dado/view?id=809), [847](https://corpuslibras.ufsc.br/dados/dado/view?id=847), [882](https://corpuslibras.ufsc.br/dados/dado/view?id=882), [940](https://corpuslibras.ufsc.br/dados/dado/view?id=940) |
