# Gravações de Libras feitas no site

Dois lugares do site guardam movimentos para o treino, sempre com autorização:

- **Em `/gravar`**, a pessoa abre a câmera e repete frases e sinais de uma lista.
- **No Tradutor**, quem liga **Ajudar o site a aprender** envia cada sinal que confirma durante a conversa. A opção começa desligada.

A equipe confere tudo em `/gravar/revisar` e baixa um arquivo para o treino. As páginas usam o projeto Supabase das contas ([SUPABASE.md](SUPABASE.md)) e não passam pela API .NET. A aba **Treinar meu reconhecedor**, em `/training`, ensina só o navegador da própria pessoa e não envia nada.

## O que é guardado

- **O movimento em números:** 25 pontos do corpo, 21 de cada mão e 52 valores da expressão do rosto, cerca de 15 vezes por segundo. O formato está em `frontend/src/app/recording/motion.ts`.
- **Três respostas:** se a pessoa usa Libras no dia a dia ou está aprendendo, a mão que mais usa e, se quiser, o estado.
- **A data e a versão do texto de autorização** que a pessoa aceitou.

O vídeo não sai do aparelho. Imagem, som, nome, e-mail e endereço IP não são gravados nas tabelas. Como não há vídeo, um extrator de movimentos melhor no futuro não pode ser aplicado às gravações antigas.

O movimento de uma pessoa ainda é um dado pessoal: trate o arquivo baixado como tal. Ele não vai para o Git (`tools/data/` é ignorado) e deve ser apagado depois do treino.

### No Tradutor

Cada sinal escolhido na lista vira uma gravação com o nome do sinal, o texto mostrado e o movimento, de 0,2 segundo antes a 0,2 segundo depois do sinal. Uma conversa pode ser particular, por isso:

- O resto da conversa não é enviado. Do momento em que o sinal foi feito, o banco só guarda o dia.
- O navegador só lembra dos últimos 30 segundos de movimento, e só com a opção ligada.
- A opção pausa quando a pessoa sai da frente da câmera por 10 segundos, fica 5 minutos sem sinalizar ou fecha a câmera. Para continuar, o site pergunta se ainda é a mesma pessoa.
- Trocar ou tirar um sinal da mensagem apaga o que foi enviado dele. **Desligar** para de enviar, e **Apagar o que enviei** apaga tudo, também o que a mesma pessoa gravou em `/gravar`.
- O código só fica no aparelho de quem marca **Lembrar de mim**. Em um balcão de atendimento, a próxima pessoa começa do zero.

O sinal que entra direto na mensagem, sem pergunta, não é enviado: ninguém o confirmou.

## Autorização

Os dois textos estão em `authorization.html`. Quando um deles mudar, mude também a versão em `authorization.ts`: `CONSENT_VERSION` para `/gravar` e `TRANSLATOR_CONSENT_VERSION` para o Tradutor. Quem só autorizou `/gravar` precisa autorizar o Tradutor antes de enviar por ele. O banco recusa quem não marca a autorização e a maioridade, e recusa sinais do Tradutor de quem não o autorizou.

O texto mostra um e-mail de contato. A pessoa apaga tudo sozinha com o código que recebe, mas quem perde o código precisa de alguém a quem escrever. Nesse caso, a gravação é encontrada em `/gravar/revisar` pela data, pelo item e pelas respostas, e **Apagar esta pessoa** remove tudo.

## Colocar no ar

1. Aplique `supabase/migrations/202612220001_recordings.sql` e `202612230001_confirmed_signs.sql` uma vez, nesta ordem, depois das outras migrations. A segunda precisa estar no banco antes de o site que a usa ir ao ar.
2. Publique o site.
3. Dê acesso de conferência a uma conta confirmada: `insert into sb_private.admins(person) values ('UUID_DA_CONTA');`. É a mesma permissão que administra empresas na plataforma.
4. Entre em `/conta` e abra `/gravar/revisar`.

Para tirar uma frase da lista sem apagar as gravações: `update sb_private.phrases set enabled=false where id='...';`.

## A lista

A lista começa com 40 frases curtas de atendimento e 6 conversas de três frases seguidas. Cada rodada tem 8 itens. Primeiro vêm os itens mais perto de 7 pessoas, porque nos testes o ganho por sinal foi claro até 7 pessoas ([ml/libras-sequence.md](ml/libras-sequence.md)). Uma pessoa conta para um item depois de 3 gravações não recusadas.

O botão **Pedir mais 100 sinais do avatar** abre os próximos sinais de `sign-list.json`. São 10.786 dos 10.843 movimentos da biblioteca do avatar, cada um uma vez só: ficam de fora os que a câmera não consegue ler e as ofensas. A ordem começa por `tools/sign_priority.txt`, os sinais de atendimento, e é gerada por `tools/avatar_signs/recording_list.py`. Abra poucos por vez: cem sinais com 7 pessoas ensinam mais do que mil sinais com uma.

Antes de gravar um sinal, a pessoa vê o avatar. Quem usa outro sinal para a mesma palavra pula. Os sinais do avatar e as frases ainda precisam da revisão de uma pessoa surda ([PENDENTE_VALIDACAO.md](PENDENTE_VALIDACAO.md)).

## A conferência

Em `/gravar/revisar`, a equipe vê o movimento em um desenho e aprova ou recusa. Os sinais confirmados no Tradutor têm uma tabela própria. **Comparar com o avatar** abre o sinal da lista ao lado do movimento. Aprove só quando for o mesmo sinal: uma variante com o nome errado ensina errado para todo mundo.

## Do site para o treino

```bash
cd tools
# Frases, para a leitura de frases inteiras: só o que foi gravado em /gravar
python contributed_recordings.py gravacoes-signbridge.json data/contributed/frases.npz
python train_libras_sequence.py data/uece/world.npz --extra data/contributed/frases.npz --out data/run --epochs 22
# Sinais, para a conversa sinal por sinal: os de /gravar e os confirmados no Tradutor
python contributed_recordings.py gravacoes-signbridge.json data/contributed/contributed.npz --signs
python sign_clips.py sinais corte.pt data/contributed/contributed.npz
python train_sign_matcher.py export ../models/libras-signs.onnx sinais --runs run/a.pt run/b.pt --version AAAA.M.N
```

O último comando não treina nada: ele põe os movimentos novos como exemplos na lista, e já é o que mais ajuda ([ml/libras-signs.md](ml/libras-signs.md)). O arquivo `contributed.npz` precisa ter esse nome.

O arquivo baixado só traz gravações aprovadas. Baixe de novo antes de cada treino, porque quem apagou as próprias gravações sai do arquivo seguinte. As gravações de quem se declarou canhoto são espelhadas na conversão, como o tradutor faz ao ler essa pessoa.

## Limites

| Limite | Valor | O que a pessoa vê |
| --- | --- | --- |
| Entradas novas | 60 a cada 10 minutos, somando todo mundo | "Muitas pessoas estão entrando agora" |
| Gravações por item em `/gravar` | 5 por frase, 3 por sinal ou conversa | O item sai da lista dela |
| Sinais enviados pelo Tradutor | 5 de cada sinal e 500 por pessoa | Nada: os seguintes não são guardados |
| Tamanho da tabela | 300 MB | "O espaço para gravações acabou por agora" |

O limite de 300 MB protege as contas e filas, que dividem o mesmo banco gratuito de 500 MB. Cabem cerca de 10 mil gravações, e a lista inteira do avatar com 7 pessoas pede quase 80 mil. Não há barreira contra alguém que envie movimentos falsos de propósito: a conferência os recusa, e **Apagar esta pessoa** libera o espaço.

## Verificação

- Banco: `node supabase/check.cjs`, como em [SUPABASE.md](SUPABASE.md).
- Páginas: `npm --prefix frontend run test:ci` e `npm --prefix frontend run test:e2e -- recording.spec.ts teaching.spec.ts`.
- Conversão: `python -m pytest tests/test_contributed_recordings.py` em `tools`.

Em 22/12/2026, um vídeo público do sinal "banheiro" (MINDS-Libras, CC BY 4.0) foi usado como câmera no Chromium. As 3 gravações feitas pela página foram convertidas e o modelo atual reconheceu as 3 com confiança de 0,99 ou mais. Esse vídeo é de uma pessoa que faz parte do treino, então o teste prova que o caminho preserva o movimento, não que o modelo reconhece pessoas novas.
