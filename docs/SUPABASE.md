# Contas e filas do SignBridge

1. Em um projeto Supabase dedicado, aplique uma única vez `supabase/migrations/202612180001_signbridge.sql`. O esquema sb_private não deve ser exposto pela API. Os clientes usam apenas as funções públicas sb_account e sb_visit. O banco do pivô semântico da API .NET permanece independente.
2. Habilite login por e-mail e senha com confirmação. Configure Site URL como https://signbridge-wine-two.vercel.app/conta e revise o envio de e-mails antes do piloto. Contas confirmadas podem criar empresas ou integrar equipes. Não há senha ou administrador pré-definidos.
3. No projeto frontend da Vercel, configure SUPABASE_URL e SUPABASE_PUBLISHABLE_KEY (sb_publishable_...). O comando de build anexa os dados públicos a config.js. Nunca use chave secreta, service_role ou senha do banco no frontend. Para configuração local use window.__SB_PUBLIC__ = {url, key} em public/config.js sem versionar os valores.
4. Para conceder administração da plataforma após conferir a identidade e o UUID, execute em sessão administrativa SQL `insert into sb_private.admins(person) values ('UUID_DA_CONTA_CONFIRMADA');`. Para revogar, remova a linha correspondente. Administradores suspendem ou reativam empresas. Não recebem acesso aos treinos pessoais.
5. Em /conta, cadastre uma empresa e uma unidade, adicione um atendente já confirmado por e-mail. Gere o QR da unidade. Em outro aparelho abra /fila/UUID_DA_UNIDADE e entre sem conta. O atendente assume a senha, abre a sala e entra na conversa. O visitante recebe o link em até dez segundos. Encerre a sala e finalize a senha no painel. O tempo vai da atribuição até a finalização manual. A presença expira em 90 segundos sem renovação. Senhas em espera expiram após duas horas.
6. Salve progresso, preferências e favoritas apenas em aparelho pessoal. Esse recurso copia os dados locais do navegador, mesmo se criados antes de entrar. A sessão vale na aba até a expiração do token. Sair não apaga as preferências e o progresso locais. Na sala, termine treino e conferência, pause a câmera e autorize o envio das trajetórias para a conta. Carregue o treino na mesma área em outro aparelho. Exclua cópias em Minha conta. As cópias não alimentam um modelo coletivo.

## Gravações de Libras

`supabase/migrations/202612220001_recordings.sql` cria as tabelas de `/gravar` e as funções públicas sb_record e sb_recordings. `202612230001_confirmed_signs.sql` deixa as mesmas tabelas guardarem os sinais confirmados no Tradutor por quem autorizou. Os passos, os limites e o que é guardado estão em [GRAVACOES.md](GRAVACOES.md).

## Verificação

Execute na raiz com Node, instalando @electric-sql/pglite 0.6.3 em ambiente de teste e rodando `node supabase/check.cjs`. O teste cria banco efêmero e simula usuários do Auth. Verifique separadamente o cadastro, a confirmação e o login no projeto real.

## Limites do piloto

As salas de vídeo continuam por convite. Um link compartilhado permite entrar, independentemente da conta. A fila controla a distribuição do convite e não autentica o papel dentro do SignalR. Suspender a empresa ou fechar uma senha não derruba uma chamada já aberta. Use dados fictícios. Antes de atender pacientes, revisar consentimento, retenção e exclusão, proteção contra abuso, recuperação de conta, auditoria e controle de acesso à mídia. O banco mantém metadados da fila até remoção administrativa. Não grava vídeo nem transcrição no histórico da fila.

## Recuperação de conta

Em Authentication → URL Configuration, autorize a URL exata de `/conta` de cada ambiente de teste e da produção. O link de troca usa PKCE e deve ser aberto no mesmo navegador e origem que iniciou a solicitação; não use uma URL curinga para os previews. Valide o envio no ambiente usando uma caixa de teste autorizada e mantenha a confirmação de e-mail ativa.
