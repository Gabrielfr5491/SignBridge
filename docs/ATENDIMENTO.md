# Atendimento experimental para empresas

A home em `/` apresenta exemplos de uso, o passo a passo e os exemplos individuais do Tradutor. A demonstração em `/demonstracao` explica como usar duas telas. A entrada da unidade é independente da home. O piloto vem desativado.

O cenário usa texto e um catálogo fechado em uma recepção fictícia. Não há reconhecimento, câmera, chamada, intérprete ou vídeo de Libras no atendimento. A foto da home ilustra a situação. Os exemplos de vídeo do Tradutor continuam separados. Não use dados pessoais, decisões clínicas ou solicitações reais.

## Rodar em duas janelas

Use .NET 10, Node.js 24 e npm. Na raiz do repositório, em Bash, execute os comandos abaixo. A chave gerada vale apenas para sua instância de teste.

```bash
export Atendimento__Ativo=true
export Atendimento__Chave="$(openssl rand -hex 32)"
printf 'Chave da equipe: %s\n' "$Atendimento__Chave"
dotnet run --project src/SignBridge.Api -c Release --no-launch-profile -- --urls http://127.0.0.1:5050
```

Em outro terminal, na raiz, execute o frontend.

```bash
cd frontend
npm ci
npm run build
node e2e/serve-dist.mjs
```

1. Abra a [área do atendente](http://127.0.0.1:4200/atendimento/equipe). Informe a chave e selecione **Abrir balcão**.
2. Em outra janela, abra a [entrada da recepção](http://127.0.0.1:4200/atendimento/recepcao). Digite o código de oito caracteres da equipe. O QR Code também leva a essa entrada, sem incluir código, histórico ou chave.
3. Selecione **Outro assunto**. Confira que a equipe não recebeu uma pergunta. Escolha **Onde retiro meu documento?**, descarte e confira novamente. Selecione a pergunta e confirme o envio.
4. A equipe escolhe **Retirada no balcão 2**, revisa e confirma. Repita a troca para completar o segundo turno.
5. Encerre em uma tela, confira a limpeza das duas e tente usar o código antigo. Desligue a API e reinicie sem a chave ou com `Atendimento__Ativo=false` para suspender o piloto.

## Dois aparelhos físicos

O endereço 127.0.0.1 só funciona no próprio computador. Em uma rede de teste, use uma origem HTTPS acessível aos dois aparelhos e o proxy do projeto para `/api`, `/health` e `/hubs` com suporte a WebSocket. Use `apiBaseUrl: ''` na configuração de execução do Angular e inclua a origem exata da interface, sem barra final, em `SIGNBRIDGE_ALLOWED_ORIGINS` na API. Abra a tela da equipe pelo mesmo endereço que o visitante usará. O piloto ignora a opção de desenvolvimento `?api=` ao enviar credenciais.

## Sessões e privacidade

- Uma única unidade e um balcão por processo. A API habilita o hub somente com a opção ativa e uma chave de 16 a 128 caracteres. Nunca coloque a chave na URL, na configuração pública do Angular ou no repositório.
- O código de uso único vale cinco minutos. A sessão ativa dura até quinze minutos e comporta até cem mensagens. O servidor em memória descarta a sala inteira no encerramento ou na expiração. Reiniciar o processo invalida todas as credenciais.
- A interface guarda as credenciais na memória da aba. O servidor confere a conexão, o papel, o catálogo `recepcao-1`, a posição do turno e o identificador da operação. Só aceita os itens `retirar-documento` e `balcao-2`. Os rascunhos permanecem na tela de origem.
- O cliente verifica o estado via SignalR a cada 1,2 segundo. Uma perda de conexão pausa novos envios. A sessão pode ser retomada por até 45 segundos após o servidor detectar a desconexão. Um recibo perdido não acrescenta outra mensagem.
- Encerrar limpa a tela local mesmo sem rede. Fechar ou recarregar a aba tenta avisar o servidor. Se o aviso não chegar, a outra tela depende da detecção da desconexão e da expiração. Não há atendimento entre aparelhos offline.

## Testes

Na raiz, execute `dotnet test SignBridge.sln -c Release`. Dentro de `frontend`, execute `npm run lint`, `npm run format:check` e `npm run test:ci -- --maxWorkers=2`.

Com os servidores de teste ativos, abra outro terminal dentro de `frontend` e use a mesma chave temporária da API. O Playwright usa o Chromium do sistema se disponível. Se necessário, instale-o com `npx playwright install chromium`.

```bash
read -rsp 'Chave da equipe de teste: ' Atendimento__Chave
export Atendimento__Chave
npm run test:e2e -- atendimento.spec.ts
```

Para a suíte completa, baixe os recursos do estúdio com `bash scripts/download-assets.sh` na raiz antes de compilar a interface. Execute `E2E_API_URL=http://127.0.0.1:5050 npm run test:e2e` em `frontend` com a chave exportada.

Os testes automatizados usam contextos isolados do navegador. Antes de um piloto real, valide duas telas físicas, compreensão com pessoas surdas fluentes, vídeos autorizados, expiração em aparelhos compartilhados e procedimento de suspensão. Autenticação por operador, autorização por unidade e limites de tentativas precisam ser definidos antes de expandir o uso.
