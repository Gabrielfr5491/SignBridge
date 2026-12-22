# Tradução de frases: investigação separada da produção

Em 21/12/2026, o teste da API pública mostrou que "Olá, onde fica o banheiro?"
retornava apenas OLÁ e BANHEIRO e cobertura completa. Os 40 conceitos existentes
são animações isoladas procedurais; os sinais e sua composição precisam de revisão
por sinalizadores fluentes. Um rosto interrogativo sozinho não distingue onde,
quem e quando. Corrigimos a classificação de cobertura para não ocultar a lacuna.
Os resultados de produção anteriores não demonstram compreensão de Libras.

Na câmera, a ausência momentânea dos pontos das mãos não é repouso. O leitor
pessoal retém o turno em pequenas perdas de rastreamento, rejeita perdas longas
e considera mudanças dos dedos com os braços estáveis. Ele continua limitado às
frases treinadas pelo usuário; não é um modelo de tradução livre.

## Candidatos experimentais, nunca substitua os modelos atuais automaticamente

- [VLibrasBD, v2](https://doi.org/10.17632/ryj88ckjww.2), UFPB/LAVID:
  127.349 pares textuais Português–glosa, licença CC BY-SA 4.0. Baixar o CSV
  original, verificar origem e hash publicado e manter em área privada. O catálogo
  de arquivos retornou SHA-256 de0f1ddf8368b7f343b07c00e5f122ac46193d1aea2c36b642e0805c5c73fcbf;
  a tentativa de obter o arquivo recebeu HTTP 403. Não foi possível verificar os
  bytes nem treinar sobre o corpus. A licença requer atribuição e avaliação das
  obrigações de compartilhamento para redistribuição de artefatos derivados.
- [LIBRAS-EQT-UECE](https://doi.org/10.5281/zenodo.21398895): corpus de pesquisa de
  sinais isolados e sequências. O acesso ao arquivo LICENSE via Zenodo retornou
  HTTP 403 nesta execução. Trabalhos dos autores descrevem restrições de uso
  não comercial; não use dados ou pesos em produto comercial sem permissão
  explícita. Valide a versão, a licença de cada arquivo e o consentimento antes de
  conversão. Nenhum dado biométrico foi baixado nesta execução.
- [Libras-UFPel](https://aclanthology.org/2026.propor-1.112/): alternativa de pesquisa
  com frases anotadas e traduções de português. Disponibilidade e condições do
  conjunto de vídeos precisam ser verificadas junto aos responsáveis.

### Texto para glosa, e glosa para texto

A partir de tools, com o ambiente uv existente:

    uv run python train_text_gloss.py data/pt_br2libras_gloss.csv --out data/experiments/text-forward --epochs 5
    uv run python train_text_gloss.py data/pt_br2libras_gloss.csv --out data/experiments/text-reverse --reverse --epochs 5

O Transformer experimental aprende sequências e preserva pontuação e marcadores.
A divisão determinística agrupa entradas equivalentes; fontes ambíguas são
contadas e excluídas nesta primeira linha de base; vocabulários são aprendidos
apenas com treino. Métricas são erro de tokens e correspondência exata em amostras
fixas inéditas, não equivalência semântica. Validação seleciona a época; teste
não ajusta o candidato. O arquivo de pesos não deve ser publicado sem revisão da
licença e avaliação de erros semânticos. Uma glosa correta ainda precisa de clipes
animados verdadeiros para todos os conceitos, transições, expressões e gramática.

### Câmera para sequência de glosas

Prepare um manifesto JSON local (um objeto por gravação), com campos:

    [{"recording_id":"exemplo-treino-1","signer":"id-pseudonimo",
      "split":"train","landmarks":"samples/seq1.npy",
      "glosses":["GLOSA_1","GLOSA_2"],"license":"identificador da licença",
      "consent_verified":true}]

Exemplo de **estrutura**, não dados reais. Os arquivos numpy precisam ser
matrizes (T,186) float32 na mesma escala e ordem de phraseFrame do frontend
(12 coordenadas de braços normalizadas, 2 blocos de 61 de mãos com máscara
de presença, 52 coeficientes faciais ponderados). Landmarks de outro formato
não são compatíveis automaticamente. Transforme os dados usando pipeline
versionado e verifique a correspondência com o navegador. Não invente glosas,
consentimento ou identidades. Não armazene vídeos de usuários.

    uv run python train_continuous_libras.py data/continuous/manifest.json --out data/experiments/continuous --epochs 20

O modelo temporal BiGRU-CTC aceita comprimento variável e prevê sequências
de glosas, não uma única classe. A perda CTC evita exigir fronteiras manuais
de cada sinal. A avaliação separa sinalizadores disjuntos em treino, validação
e teste, inclui controles de repouso e mede erro de glosas, frases exatas,
falsas ativações e glosas inéditas. Controle negativo em repouso não deve ser
confundido com uma frase desconhecida; faça testes específicos de
abstenção em frases fora do repertório antes de qualquer piloto.
O decodificador CTC atual é guloso; não é ainda integração em streaming.
Os testes sintéticos só exercitam formato, fluxo e separação de dados.

### Critérios antes de integrar ao produto

1. Treinar com dados reais licenciados e teste reservado, sem sobreposição de
   sinalizadores/gravações. Reportar cobertura, recusa e erros de semântica.
2. Comparar com a versão atual em frases inteiras, inclusive perguntas de
   lugar/tempo, negação, papéis e números; revisar as traduções com pessoas
   fluentes em Libras. Não trate acurácia em amostras sintéticas como precisão.
3. Transformar as glosas previstas em Português utilizando o candidato textual
   e verificar o significado, não simplesmente concatenar palavras.
4. Construir animações a partir de movimentos validados e verificar o sentido
   das frases, incluindo pistas não manuais. Não sinalizar trecho incompleto
   como se fosse tradução integral; preservar texto e revisão.
5. Ensaiar câmera física, latência e dois turnos completos sem perguntas
   predefinidas; testar variação regional. Somente então exportar/integrar o
   candidato atrás de opção experimental e manter reversão. Nada deste PR
   substitui os pesos de produção. Não usar em atendimento clínico real.

Veja também o [piloto de sequências montadas e o protocolo de diálogos](minds-sequences.md).

Consulte o [índice de conversas em Libras e os termos dos acervos](conversas-libras.md).
