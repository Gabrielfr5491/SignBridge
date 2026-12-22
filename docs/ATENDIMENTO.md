# Atendimento experimental para empresas

Na página inicial, selecione **Simular atendimento** ou **Simular em texto** em um dos quatro cenários (companhia de energia, recepção, loja e farmácia, faculdade). **Testar uma conversa** abre o Tradutor no modo de conversa, em que as mensagens se alternam entre a pessoa surda e quem atende, com frases prontas para quem atende. A rota pública `/demonstracao` funciona mesmo com o piloto desligado. As perguntas e respostas são fictícias e predefinidas. A seleção, a revisão e a confirmação ocorrem no navegador sem chave nem envio à equipe. A câmera é opcional.

Para usar o piloto por código da unidade em duas telas, a unidade precisa estar habilitada. Essa modalidade vem desativada. O visitante usa o código temporário fornecido pela equipe, sem cadastro. A câmera opcional permite simular uma sugestão de forma explícita. O repositório não inclui vídeos revisados ou modelo validado para este atendimento.

Use apenas perguntas administrativas simples. Mantenha os canais acessíveis da instituição. Exclua urgência, triagem, diagnóstico, dosagem, consentimento clínico e decisões que afetem direitos. Não digite dados pessoais. A simulação individual não fornece intérprete, chamada de vídeo, respostas livres ou integração com sistemas oficiais.

## Apresentação ao vivo com uma pessoa que sabe Libras

Abra **Atendimento ao vivo** na página inicial ou acesse `/demonstracao/ao-vivo`. Use dois aparelhos com HTTPS, de preferência com a internet que será usada na apresentação. A sala compartilha vídeo sem áudio e chat livre pelo serviço de salas. Não há fila de atendentes, autenticação profissional, intérprete fornecido pela plataforma ou análise de sinais pela IA nessa chamada. O atendimento ao vivo é separado do piloto por código da unidade.

1. No computador, escolha Hospital e Atendente. Clique em **Criar sala e convite**.
2. No celular, leia o QR Code ou abra o convite. Confira o papel de visitante e entre. Só compartilhe o convite com o participante combinado.
3. Em ambos, clique em **Ligar câmera** e permita a câmera. Posicione o aparelho para mostrar mãos, tronco e rosto. Confirme que cada pessoa vê a outra.
4. O visitante sinaliza uma pergunta fictícia sobre a recepção de consultas. O atendente confirma o assunto em Libras e indica o caminho. Digite uma orientação ou revise uma frase antes de enviá-la. O visitante pode pedir para repetir e confirmar que entendeu.
5. Encerre e verifique que os vídeos foram desligados. Crie outra sala para Farmácia, Loja, Recepção ou Faculdade. Na farmácia, simule a retirada de um pedido e a localização do balcão. Não use informações reais de pacientes, medicamentos ou documentos.

Se o vídeo não conectar, confirme a permissão nos dois aparelhos e teste o chat. Em redes com NAT ou firewall restritivo, confira o TURN do servidor antes da apresentação. O chat não substitui a conversa em Libras. Ao sair, encerre em ambos os aparelhos e descarte o link. Ele não tem autenticação nem revogação garantida.

## Conversa por turnos

Em /demonstracao, escolha Companhia de energia, Recepção, Loja e farmácia ou Faculdade. Cada situação tem três perguntas com respostas fictícias. É possível continuar no mesmo assunto, consultar as últimas 20 trocas e descartar um rascunho sem apagar a conversa.

Para experimentar com a câmera, selecione **Começar pela câmera**, permita o acesso e clique em **Iniciar conversa contínua**. Aguarde “Pode sinalizar agora”. Faça a pergunta exibida e baixe as mãos por dois segundos. Repita três vezes por pergunta. Depois faça qualquer uma das três perguntas e confira a sugestão. Confirme ou descarte antes da próxima. Pausar conserva os exemplos na memória da página. Desligar, ocultar a aba ou trocar de cenário apaga as amostras. A comparação local de trajetórias só cobre as frases ensinadas. Não verifica se o gesto ensinado corresponde ao texto.

No balcão em duas telas, a leitura contínua requer câmera habilitada e um modelo configurado para as opções da unidade. Sem modelo, o modo de simulação continua explícito. A revisão e a espera pela equipe suspendem a interpretação. Apenas a opção confirmada segue para a equipe. Não há tradução livre de conversa espontânea nem geração de respostas em Libras.

## Rodar em duas janelas

Com .NET 10, Node.js 24 e npm, execute na raiz do projeto em Bash. Guarde as chaves fora do código. A chave inicial abre somente o balcão fictício. A segunda administra todas as organizações. Omita a variável de administração para desativar a gestão.

```bash
export Atendimento__Ativo=true
export Atendimento__Chave="$(openssl rand -hex 32)"
export Atendimento__Admin="$(openssl rand -hex 32)"
export Atendimento__Camera=true
printf 'Equipe %s\nGestão %s\n' "$Atendimento__Chave" "$Atendimento__Admin"
dotnet run --project src/SignBridge.Api -c Release --no-launch-profile -- --urls http://127.0.0.1:5050
```

Em outro terminal, na raiz, baixe os recursos do MediaPipe e compile a interface.

```bash
bash scripts/download-assets.sh
cd frontend
npm ci
npm run build
node e2e/serve-dist.mjs
```

1. Acesse a [demonstração](http://127.0.0.1:4200/demonstracao) e abra a [área do atendente](http://127.0.0.1:4200/atendimento/equipe). Informe a chave da equipe e selecione **Abrir balcão**.
2. Em outra janela, abra a [entrada da unidade](http://127.0.0.1:4200/atendimento/recepcao). Digite o código de oito caracteres da equipe. O QR aponta para a entrada sem código ou credenciais.
3. Selecione **Outro assunto** e verifique que nada chegou ao atendente. Selecione e descarte uma pergunta. Busque por “documento”, escolha **Onde retiro meu documento?**, revise e confirme.
4. A equipe escolhe **Retirada no balcão 2**, revisa e confirma. Peça para repetir a orientação ou pergunte o horário. Confirme a segunda resposta.
5. O visitante pode informar que entendeu e encerrar. **Encerrar** também funciona sem rede. Verifique a limpeza nas duas telas e rejeição do código antigo.
6. Repita com permissão de câmera negada. Em outro teste autorizado, ligue a câmera, simule uma dúvida e uma sugestão incorreta, descarte e continue pelas opções. Confira o indicador de câmera após encerrar.

Para dois aparelhos físicos, use HTTPS acessível a ambos. O endereço 127.0.0.1 só funciona no próprio computador. Configure o proxy para `/api`, `/health` e `/hubs` com WebSocket, `apiBaseUrl: ''` no Angular e a origem exata da interface sem barra final em `SIGNBRIDGE_ALLOWED_ORIGINS`. Abra o balcão pelo mesmo endereço público da unidade. Disponibilize um tablet compartilhado como alternativa ao celular pessoal.

## Administração e suspensão

Em [Administrar unidades](http://127.0.0.1:4200/atendimento/admin), a gestão global cria uma organização e emite ou substitui a chave da gestão local. A gestão local vê apenas as próprias unidades. Entregue chaves por canal seguro. Uma chave emitida aparece uma única vez. Use credenciais aleatórias e diferentes, com 16 a 128 caracteres para o balcão e 24 a 128 para a administração.

1. Crie a unidade pausada. Informe nome, responsável, dias, fuso IANA e período local. Horários iguais indicam 24 horas. Turnos que cruzam meia-noite contam no dia de abertura.
2. Use **Simulação em texto** para treinamento. Para o piloto, crie uma unidade separada, desmarque a simulação, mantenha a câmera desligada e inicie com um único par. Confira o local de retirada com a instituição antes de aprovar. A unidade de demonstração permanece fictícia.
3. Cadastre um atendente, copie a chave e abra a tela da equipe. Baixe o QR fixo e identifique-o como “Atendimento em Libras”. O endereço do visitante é `/atendimento/recepcao/<id>` e o da equipe é `/atendimento/equipe/<id>`.
4. Prepare o [pacote e a avaliação](VALIDACAO-ATENDIMENTO.md). Use **Revalidar pacote**, confira o status e retome apenas após aprovação. Uma unidade de piloto exige pacote aprovado e atendente cadastrado. A configuração de câmera da unidade depende também do servidor e da avaliação específica.
5. **Pausar atendimento** invalida a sessão, assim como alterar a equipe, salvar configurações ou revalidar o pacote. Para substituir o acesso de um atendente, revogue a chave anterior e emita outra. Para suspender tudo, reinicie a API com `Atendimento__Ativo=false`.
6. **Atualizar resultados** mostra encerramentos, confirmações de entendimento do visitante, sessões sem confirmação, expirações, duração média, reconexões e erros de turno. Uma sessão sem confirmação pode ter sido interrompida pela equipe. A avaliação observada mede abandonos e compreensão bilateral separadamente.

## Operação e privacidade

- Use uma instância da API e um atendimento simultâneo por unidade. O arquivo `Atendimento__Arquivo` guarda a configuração, nomes administrativos, hashes das chaves emitidas e totais. Com administração habilitada, o padrão é `App_Data/units.json` sob a raiz da API. Use volume persistente restrito fora da raiz pública. Não compartilhe esse arquivo entre réplicas. Reiniciar elimina as conversas ativas.
- O código de uso único vale cinco minutos. A conversa ativa dura até quinze minutos e admite cem mensagens. A API verifica unidade, credencial, conexão, papel, versão, ordem, par aprovado e ID de operação. O cliente verifica o estado a cada 1,2 segundo. Uma sessão pode ser retomada em até 45 segundos após o servidor detectar a desconexão. Encerrar sem rede limpa a tela local. A outra depende da reconexão ou expiração.
- A busca, a captura e as propostas são locais. O catálogo de mídia chega em conjunto para evitar consultas por rascunho. A aplicação envia somente escolhas confirmadas e os dados de controle da sessão. Fechar a página tenta avisar o servidor. Ocultar a aba do visitante interrompe a captura. Evite logs de cabeçalhos, mensagens e corpos no proxy. A recepção ignora a opção de desenvolvimento `?api=`.
- As chaves de gestão ficam em memória e a interface sai após 15 minutos sem chamadas administrativas. Use **Sair** antes de compartilhar a tela. Não forneça chave de gestão em aparelho público.

## Verificação automatizada

Na raiz, execute `dotnet test SignBridge.sln -c Release` e `node --test tools/atendimento.test.mjs`. Em `frontend`, execute `npm run lint`, `npm run format:check` e `npm run test:ci -- --maxWorkers=2`.

Com os servidores acima em execução, use um terceiro terminal em `frontend` e as mesmas chaves temporárias. O teste de gestão cria dados fictícios. Use um arquivo de configuração descartável. Se necessário, instale o Chromium com `npx playwright install chromium`.

```bash
read -rsp 'Chave da equipe de teste ' Atendimento__Chave
read -rsp 'Chave de gestão de teste ' Atendimento__Admin
export Atendimento__Chave Atendimento__Admin Atendimento__Camera=true
E2E_API_URL=http://127.0.0.1:5050 npm run test:e2e
```

## Treino pessoal na sala ao vivo

1. Em /demonstracao/ao-vivo, escolha o cenário e abra **Treinar e reconhecer frases**. O catálogo tem 30 opções de hospital, 25 de farmácia e 15 em cada um dos outros três cenários. São textos de referência. Selecione de duas a seis frases diferentes, inclusive textos próprios de até 80 caracteres. Para o primeiro ensaio, use duas.
2. Inicie o treino com câmera privada. Enquadre mãos, rosto e tronco. Aguarde o aviso, sinalize a frase inteira em até dez segundos e baixe as mãos por dois segundos. Faça três exemplos de cada frase e depois a conferência de cada uma. Uma tentativa de conferência não entra no treino. Se confundir frases com frequência, apague o treino e escolha exemplos mais distintos.
3. Experimente as frases fora de ordem. Faça também um gesto não cadastrado. Confira as sugestões e descarte erros. O leitor compara sequências de movimentos por alinhamento temporal (DTW), incluindo coeficientes faciais quando disponíveis. Não verifica a correção linguística dos exemplos nem interpreta frases inéditas. Pode sugerir uma frase errada mesmo depois da conferência.
4. Na mesma aba, crie a sala e convide o atendente. Após a entrada, sinalize novamente, escolha **Revisar no chat**, corrija o texto e use **Enviar mensagem**. A leitura pausa durante a edição. Apenas o texto enviado aparece no outro aparelho.
5. Para conversar por vídeo, pause a câmera privada antes de ligar a da chamada. Pode retomar o leitor após desligar a chamada de vídeo. Pausar ou ocultar a aba preserva o treino em memória. Apagar o treino, mudar de cenário, encerrar, recarregar ou sair da página descarta os exemplos.

Use exemplos fictícios. Antes da apresentação, ensaie com a própria pessoa que vai sinalizar, no mesmo aparelho, com a mesma iluminação e distância. O desempenho com falantes de Libras ainda precisa de avaliação independente.
