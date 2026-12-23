# Gravações de Libras feitas no site

Em `/gravar`, uma pessoa autoriza o uso, abre a câmera e repete frases e sinais. A equipe confere em `/gravar/revisar` e baixa um arquivo para o treino. As páginas usam o projeto Supabase das contas ([SUPABASE.md](SUPABASE.md)) e não passam pela API .NET.

Este é o único lugar do site que grava sinais para o treino. A aba **Treinar meu reconhecedor**, em `/training`, ensina só o navegador da própria pessoa e não envia nada.

## O que é guardado

- **O movimento em números:** 25 pontos do corpo, 21 de cada mão e 52 valores da expressão do rosto, cerca de 15 vezes por segundo. O formato está em `frontend/src/app/recording/motion.ts`.
- **Três respostas:** se a pessoa usa Libras no dia a dia ou está aprendendo, a mão que mais usa e, se quiser, o estado.
- **A data e a versão do texto de autorização** que a pessoa aceitou.

O vídeo não sai do aparelho. Imagem, som, nome, e-mail e endereço IP não são gravados nas tabelas. Como não há vídeo, um extrator de movimentos melhor no futuro não pode ser aplicado às gravações antigas.

O movimento de uma pessoa ainda é um dado pessoal: trate o arquivo baixado como tal. Ele não vai para o Git (`tools/data/` é ignorado) e deve ser apagado depois do treino.

## Autorização

O texto está em `record-page.html`. Quando ele mudar, mude também `CONSENT_VERSION` em `record-page.ts`. O banco recusa quem não marca a autorização e a maioridade.

O texto mostra um e-mail de contato. A pessoa apaga tudo sozinha com o código que recebe, mas quem perde o código precisa de alguém a quem escrever. Nesse caso, a gravação é encontrada em `/gravar/revisar` pela data, pelo item e pelas respostas, e **Apagar esta pessoa** remove tudo.

## Colocar no ar

1. Aplique `supabase/migrations/202612220001_recordings.sql` uma vez, depois das outras migrations.
2. Publique o site.
3. Dê acesso de conferência a uma conta confirmada: `insert into sb_private.admins(person) values ('UUID_DA_CONTA');`. É a mesma permissão que administra empresas na plataforma.
4. Entre em `/conta` e abra `/gravar/revisar`.

Para tirar uma frase da lista sem apagar as gravações: `update sb_private.phrases set enabled=false where id='...';`.

## A lista

A lista começa com 40 frases curtas de atendimento e 6 conversas de três frases seguidas. Cada rodada tem 8 itens. Primeiro vêm os itens mais perto de 7 pessoas, porque nos testes o ganho por sinal foi claro até 7 pessoas ([ml/libras-sequence.md](ml/libras-sequence.md)). Uma pessoa conta para um item depois de 3 gravações não recusadas.

O botão **Pedir mais 100 sinais do avatar** abre os próximos sinais de `sign-list.json`. São 3.669 movimentos, que cobrem os 4.355 nomes da biblioteca do avatar. A ordem começa por `tools/sign_priority.txt`, os sinais de atendimento, e é gerada por `tools/avatar_signs/recording_list.py`. Abra poucos por vez: cem sinais com 7 pessoas ensinam mais do que mil sinais com uma.

Antes de gravar um sinal, a pessoa vê o avatar. Quem usa outro sinal para a mesma palavra pula. Os sinais do avatar e as frases ainda precisam da revisão de uma pessoa surda ([PENDENTE_VALIDACAO.md](PENDENTE_VALIDACAO.md)).

## Do site para o treino

```bash
cd tools
python contributed_recordings.py gravacoes-signbridge.json data/contributed/contributed.npz
python train_libras_sequence.py data/uece/world.npz --extra data/contributed/contributed.npz --out data/run --epochs 22
```

O arquivo só traz gravações aprovadas. Baixe de novo antes de cada treino, porque quem apagou as próprias gravações sai do arquivo seguinte. As gravações de quem se declarou canhoto são espelhadas na conversão, como o tradutor faz ao ler essa pessoa.

## Limites

| Limite | Valor | O que a pessoa vê |
| --- | --- | --- |
| Entradas novas | 60 a cada 10 minutos, somando todo mundo | "Muitas pessoas estão entrando agora" |
| Gravações por item | 5 por frase, 3 por sinal ou conversa | O item sai da lista dela |
| Tamanho da tabela | 300 MB | "O espaço para gravações acabou por agora" |

O limite de 300 MB protege as contas e filas, que dividem o mesmo banco gratuito de 500 MB. Cabem cerca de 10 mil gravações, e a lista inteira do avatar com 7 pessoas pede quase 80 mil. Não há barreira contra alguém que envie movimentos falsos de propósito: a conferência os recusa, e **Apagar esta pessoa** libera o espaço.

## Verificação

- Banco: `node supabase/check.cjs`, como em [SUPABASE.md](SUPABASE.md).
- Páginas: `npm --prefix frontend run test:ci` e `npm --prefix frontend run test:e2e -- recording.spec.ts`.
- Conversão: `python -m pytest tests/test_contributed_recordings.py` em `tools`.

Em 22/12/2026, um vídeo público do sinal "banheiro" (MINDS-Libras, CC BY 4.0) foi usado como câmera no Chromium. As 3 gravações feitas pela página foram convertidas e o modelo atual reconheceu as 3 com confiança de 0,99 ou mais. Esse vídeo é de uma pessoa que faz parte do treino, então o teste prova que o caminho preserva o movimento, não que o modelo reconhece pessoas novas.
