# Reprodução de frases completas a partir de referências existentes (pesquisa)

Este experimento é privado, separado do Tradutor publicado. Não usa o serviço
VLibras como API para atendimento. Não altera o modelo de produção. O objetivo
é verificar uma biblioteca real de animações e um avatar compatível, evitando
compor poses inventadas ou perder glosas, concordância direcional e marcadores.

## Fontes e restrições

- [VLibrasBD v2](https://data.mendeley.com/datasets/ryj88ckjww/2), Lima et al.
  (2025), DOI 10.17632/ryj88ckjww.2, CC BY-SA 4.0. CSV de 127.349 pares
  Português–glosa. As frases da amostra são procuradas por igualdade exata;
  anotação, ordem e marcadores são mantidos como estão no corpus. Não se
  traduz texto livre com este protótipo.
- [Repositório de fontes LAViD/UFPB](https://gitlab.lavid.ufpb.br/vlibras-public/vlibras-dictionary/vlibras-dictionary-sources),
  revisão `f8ddb378affd0d6da42f04c9fc888dafe1cc1299`, [LICENSE GPL-3.0](https://gitlab.lavid.ufpb.br/vlibras-public/vlibras-dictionary/vlibras-dictionary-sources/-/raw/f8ddb378affd0d6da42f04c9fc888dafe1cc1299/LICENSE),
  confirmada por HTTP 200. Espelho exportado [PM-Monte/libras-livre-sinais](https://huggingface.co/datasets/PM-Monte/libras-livre-sinais)
  revisão `e4d6db7cb993c70c51722b943be5c868ee8d5600`, GPL-3.0, 23.360
  clips JSON Three.js e avatar correspondente. [Fontes .blend do espelho](https://huggingface.co/datasets/PM-Monte/libras-livre-blend),
  e scripts de exportação no [The Inclusionist](https://github.com/the-inclusionist/the-inclusionist-engine)
  revisão 9baebca, conforme a ficha do espelho. Nenhuma fonte .blend é executada.
- [Termos do serviço VLibras](https://www.vlibras.gov.br/privacy.html) limitam
  finalidade e uso comercial da marca, avatares e serviço. A licença GPL do
  acervo de código-fonte não é uma autorização para usar o serviço oficial ou
  distribuir o avatar em produto de atendimento comercial. Antes de qualquer
  publicação, esclarecer direitos separados, marca/uso, cadeia de licenças,
  correspondente fonte GPL, atribuição e revisão com usuários fluentes em Libras.
  Este repositório contém somente código de pesquisa; não deve incluir
  dados, ativo de terceiros ou amostra do corpus.

## Reprodução

Python 3.10+, Node.js compatível com o frontend, dependências existentes do
frontend (`three` e `playwright`). Obter o CSV original da fonte licenciada.
Definir uma pasta de dados privada fora do repositório; nenhum envio é feito
ao servidor de tradução oficial.

```bash
python tools/probe_avatar_phrase_research.py --private-research \
  --corpus /caminho/pt_br2libras_gloss.csv --out /caminho-privado/avatar-research

cd frontend
# Dependências já utilizadas no frontend
npm ci
node --test tools/avatar-phrase-research/plan-and-binding.test.mjs

# Navegador de Playwright existente ou escolher Chromium instalado:
npx playwright install chromium
SB_AVATAR_RESEARCH_DIR=/caminho-privado/avatar-research \
  node tools/avatar-phrase-research/browser-test.cjs
# Alternativamente: CHROMIUM_PATH=/caminho/chromium
```

O probe verifica hash do CSV original, licença do pin upstream e índice do
espelho; grava hashes SHA256 e tamanho dos arquivos baixados em manifesto
privado. O navegador intercepta todas as requisições do teste para recursos
locais, sem servidor público ou chamada de API. O modo de revisão usa
somente correspondência exata, com pontuação, sem aproximação semântica.
Carrega e valida todos os clips antes de tocar; não aceita glosa inexistente
ou locale fora de LIBRAS-BR.

## Resultados de 21/12/2026

- 13 frases de referência exata (recepção, solicitar água, localização,
  confirmação, repetição, ajuda). 22 clips baixados + avatar próprio,
  3,35 MB de ativos/fontes de atribuição ao todo. Índice de clips:
  23.360 disponíveis, não todos testados.
- Nas mesmas 13 frases, `/api/translate/text-to-sign` de produção retornou
  6 COVERED, 5 PARTIAL, 2 UNCOVERED. Itens produzidos estavam
  PENDENTE_VALIDACAO.
- O primeiro ensaio real revelou que a cabeça do avatar fonte é um grupo
  de duas primitivas: a track de expressão facial exportada referia o nome
  do grupo, que não possui morph-target influences. O adaptador local
  vincula a track original (sem modificar valores) às primitivas que
  possuem exatamente a expressão solicitada, via UUID, e rejeita
  propriedades inexistentes. 79 tracks faciais foram remapeadas.
- Playwright/Chromium WebGL 2.0, GLTFLoader e AnimationMixer reais: 13 de 13
  sequências na ordem exata do corpus, com 22 clips carregados,
  transformações finitas em amostragem a 24 fps, movimento de ossos e
  chamadas reais de desenho. Uma pergunta com ONDE e BANHEIRO preservou o
  marcador de interrogação. Uma pergunta de repetição preservou cinco
  glosas/markers. Uma entrada fora da amostra e um locale ASL foram
  recusados. A pergunta foi reproduzida também pelo clique no botão do
  protótipo até sua conclusão, sem warnings ou erros de navegador. Cinco
  testes mecânicos unitários passaram (ordem, rejeição, binding de meshes
  e morph targets, e preservação da animação corporal).

**Limite:** cobertura lexical e reprodução técnica não são acurácia de
tradução. A ordem e os marcadores vêm do corpus, mas animações isoladas não
garantem coarticulação, escopo da marcação não manual ou entendimento de
pessoas surdas. Não demonstram tradução autônoma aberta nem reconhecimento
pela câmera. A avaliação não é prova de que todos os 23.360 clips são
adequados. O ensaio de fluência e de entendimento de dois participantes,
seguido de revisão/consentimento de direitos, continua indispensável para
qualquer promoção. Não usar para risco clínico, emergência, dosagem,
triagem ou consentimento.
