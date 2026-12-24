# SignBridge 3D

[Site oficial](https://signbridge-wine-two.vercel.app/) | [API — status do serviço](https://signbridge-api-dlzc.onrender.com/health)

## 1. Descrição do projeto

O SignBridge 3D aproxima quem usa Libras e quem usa português, no atendimento e no dia a dia. Uma pessoa sinaliza para a câmera e quem atende lê uma sugestão em português; quem atende escreve ou fala, e o avatar 3D responde em Libras. O foco são empresas, instituições de ensino, lojas, farmácias e recepções, sem exigir que o visitante crie uma conta.

O sistema integra reconhecimento de sinais por câmera, tradução assistida entre Libras e português, reprodução de sinais por avatar 3D, treinamento interativo e ferramentas de atendimento. Também possui suporte experimental a ASL e inglês.

### Funcionalidades principais

- **Tradutor:** captura das mãos, pose e expressões faciais pelo navegador, reconhecimento de sinais, revisão do texto sugerido e conversão de texto ou voz em animações do avatar, de acordo com o vocabulário disponível.
- **Tutor e Estúdio:** consulta de sinais, referências visuais das mãos, prática com câmera, avaliação de postura, progresso e treino personalizado de sinais ou frases.
- **Sala bilíngue:** comunicação por vídeo e mensagens entre participantes mediante convite, utilizando WebRTC e SignalR. A câmera de quem sinaliza em Libras vira texto, que essa pessoa vê antes de a outra receber, por escrito e em voz. Quem usa português escreve ou fala, o avatar sinaliza no aparelho da outra pessoa, e quem falou vê quando ele terminou.
- **Atendimento:** demonstrações de atendimento e fluxo experimental por unidade, com código ou QR Code. Há área de equipe para organizar unidades, disponibilidade, fila e convites.
- **Conta:** cadastro, login e recuperação de senha. A conta pessoal permite sincronizar progresso, favoritos e preferências; a área de equipe depende de autorização da organização.
- **Acessibilidade:** temas claro e escuro, alto contraste, ampliação de texto, espaçamento, navegação por teclado e redução de animações.

> A tradução automática é experimental: o vocabulário, as variantes regionais e a interpretação de conversas espontâneas ainda necessitam de validação linguística com usuários fluentes em Libras. O SignBridge não substitui interpretação profissional nem deve ser usado para decisões clínicas, de urgência ou de dosagem.

A câmera lê 167 frases e palavras em Libras de atendimento de uma companhia de energia, mesmo em sequência, e mais 20 sinais. Fora delas, ela lê sinal por sinal, numa lista de 10.940 sinais, com quase todos os que o avatar faz: na primeira vez de um sinal, mostra 4 opções e a pessoa toca na certa; da segunda em diante, costuma acertar sozinha. Nomes e outras palavras podem ser soletrados com a mão: ela mostra as 3 mais parecidas de uma lista, e dá para escrever outra. Não é tradução livre. Os modelos aprenderam com [LIBRAS-EQT-UECE](https://doi.org/10.5281/zenodo.21398895) e [BIM-SIGN](https://doi.org/10.5281/zenodo.21631884) (CC BY-NC 4.0), [Libras Signbank](https://signbank.libras.ufsc.br) e [LSFB](https://lsfb.info.unamur.be) (CC BY-NC-SA 4.0), [MINDS-Libras](https://doi.org/10.5281/zenodo.2667329), [Synae](https://doi.org/10.5281/zenodo.20724652), [SignEdu-LIBRAS](https://doi.org/10.5281/zenodo.24954075), [SWL-LSE](https://doi.org/10.5281/zenodo.13691887), [USL](https://doi.org/10.5281/zenodo.24916763) e [LSE-FS-UVigo](https://doi.org/10.5281/zenodo.15797079) (CC BY 4.0), [VLibrasBD](https://doi.org/10.17632/ryj88ckjww.2) (CC BY-SA 4.0) e [ASLNow!](https://huggingface.co/datasets/sid220/asl-now-fingerspelling) (MIT), e **só podem ter uso não comercial**. Resultados, autores e limites: [frases](docs/ml/libras-sequence.md), [sinal por sinal](docs/ml/libras-signs.md) e [palavras soletradas](docs/ml/libras-letters.md).

O avatar 3D reproduz 10.843 sinais de Libras do dicionário do VLibras (LAViD-UFPB), adaptados ao nosso personagem e distribuídos sob GPL-3.0 em [models/avatar-signs](models/avatar-signs/README.md). Uma rede treinada com frases que pessoas traduziram escolhe os sinais e a ordem deles: [docs/ml/libras-translation.md](docs/ml/libras-translation.md). O SignBridge não é o VLibras e não tem o endosso dele. Como funciona e limites: [docs/avatar-signs.md](docs/avatar-signs.md).

## 2. Tecnologias utilizadas

| Componente | Tecnologia |
| --- | --- |
| Linguagens | C#, TypeScript, Python, HTML e SCSS |
| Framework back-end | ASP.NET Core (.NET 10), Minimal APIs |
| Front-end | Angular 19 |
| Banco de dados | PostgreSQL 16; Supabase em nuvem |
| Persistência | Entity Framework Core e Npgsql |
| Autenticação | Supabase Auth (JWT), permissões de conta e organização |
| Visão computacional | MediaPipe Tasks Vision |
| Aprendizado de máquina | ONNX Runtime, pipeline Python/PyTorch |
| Animação 3D | Three.js, SharpGLTF e glTF 2.0 |
| Comunicação em tempo real | SignalR, MessagePack e WebRTC |
| Processamento de linguagem | Regras determinísticas e Ollama opcional |
| Documentação da API | Tabelas de endpoints e contratos neste README; Swagger/OpenAPI interativo ainda não implementado |
| Implantação | Vercel, Render, Docker Compose e Supabase |
| Testes | xUnit, Jest, Pytest, Playwright e axe-core |

### Arquitetura

O projeto é organizado em camadas: Core (regras e contratos), ML (classificação), NLP (processamento de linguagem), Rigging3D (animações), API (serviços HTTP e hubs) e front-end Angular.

```mermaid
flowchart LR
  UI["Angular 19"] --> Vision["MediaPipe"]
  Vision -->|Landmarks / MessagePack| API["ASP.NET Core .NET 10"]
  UI -->|HTTP / SignalR| API
  API --> ML["ONNX Runtime"]
  API --> NLP["NLP / Regras / Ollama"]
  API --> DB["PostgreSQL"]
  API --> Clips["Biblioteca glTF"]
  Clips --> Avatar["Three.js"]
  UI --> Auth["Supabase Auth e conta"]
  UI <-->|WebRTC| Peer["Outro participante"]
```

## 3. Instruções de execução

### Pré-requisitos

- Git e Docker com Docker Compose, para execução completa.
- Alternativamente: .NET SDK 10, Node.js 24 e npm.
- Uma instância PostgreSQL acessível é necessária para persistência no modo nativo; sem conexão configurada, o pivô semântico utiliza memória. Os recursos de conta e equipe na nuvem exigem configuração do Supabase Auth e do banco correspondente.

### 3.1 Execução com Docker (recomendada)

Clone o repositório e acesse a pasta:

```bash
git clone https://github.com/Gabrielfr5491/SignBridge.git
cd SignBridge
docker compose up --build
```

O Compose inicia o PostgreSQL, a API e o front-end; por padrão, aplica a migration do pivô semântico automaticamente.

| Serviço | Endereço |
| --- | --- |
| Front-end | http://localhost:4200 |
| API | http://localhost:5050 |
| Estado da API | http://localhost:5050/health |
| PostgreSQL | Serviço interno `postgres:5432` |

Para utilizar outro banco PostgreSQL, configure `SIGNBRIDGE_DB_CONNECTION` e `SIGNBRIDGE_AUTO_MIGRATE` conforme [`.env.example`](.env.example). Não inclua senhas, chaves privadas ou tokens no Git.

### 3.2 Execução nativa

Em Bash, na raiz do repositório:

```bash
bash scripts/download-assets.sh
dotnet restore SignBridge.sln
dotnet build SignBridge.sln -c Release --no-restore
dotnet run --project src/SignBridge.Api -c Release --urls http://127.0.0.1:5050
```

Em outro terminal:

```bash
npm --prefix frontend ci
npm --prefix frontend start
```

Abra http://localhost:4200. Para usar PostgreSQL no modo nativo, configure a conexão antes de iniciar a API e habilite a aplicação automática das migrations com `SIGNBRIDGE_AUTO_MIGRATE=true`. A implantação completa, incluindo os recursos da conta, requer as configurações dos serviços externos.

### 3.3 Implantação e acesso

- Front-end: Vercel.
- Back-end: Render.
- Conta e banco: Supabase.
- Guia de implantação: [docs/DEPLOY.md](docs/DEPLOY.md).
- Guia de atendimento: [docs/ATENDIMENTO.md](docs/ATENDIMENTO.md).

## 4. Endpoints da API

### API ASP.NET Core

| Método | Endpoint | Finalidade |
| --- | --- | --- |
| GET | `/health` | Verifica saúde do serviço, banco, modelos e biblioteca de animações. |
| GET | `/readyz` | Verifica a prontidão da API. |
| POST | `/api/translate/text-to-sign` | Converte texto em sequência de glosas e referências de animação; informa lacunas de cobertura. |
| POST | `/api/translate/gloss-to-sentence` | Converte glosas classificadas em uma frase sugerida no idioma de destino. |
| GET | `/api/translate/phrases` | Lista o catálogo de frases. |
| GET | `/api/clips/concepts/{conceptId}` | Retorna o clipe glTF de um conceito. |
| GET | `/api/clips/letters/{letter}` | Retorna a animação de uma letra do alfabeto manual. |
| GET | `/api/clips/signs/{name}` | Retorna a animação de um sinal de Libras do dicionário, como `ONDE.glb`. |
| GET | `/api/training/catalog` | Lista os conceitos disponíveis para treinamento. |
| POST | `/api/training/samples` | Registra amostras numéricas consentidas para treinamento. O site não usa mais esta operação: as gravações são feitas em `/gravar`. |
| GET | `/api/training/samples?participantId={id}` | Consulta amostras de um participante, conforme autorização. |
| DELETE | `/api/training/participants/{participantId}` | Exclui dados de treinamento do participante autorizado. |
| GET | `/api/tutor/reference/{conceptId}` | Retorna a referência de postura da mão. |
| POST | `/api/tutor/evaluate` | Avalia a postura capturada em relação à referência. |
| GET | `/api/room/ice-config` | Retorna configuração ICE para comunicação WebRTC. |
| GET | `/api/atendimento/config` | Consulta disponibilidade do piloto de atendimento. |

### Autenticação e serviços de conta (Supabase)

Estes endpoints pertencem ao projeto Supabase, não à API ASP.NET Core. A autenticação utiliza tokens JWT. As operações privadas de conta enviam o token no cabeçalho `Authorization: Bearer <token>`.

| Método | Endpoint | Finalidade |
| --- | --- | --- |
| POST | `/auth/v1/signup` | Cadastro de usuários. |
| POST | `/auth/v1/token?grant_type=password` | Login e emissão de token de acesso. |
| POST | `/auth/v1/recover` | Solicitação de recuperação de senha. |
| PUT | `/auth/v1/user` | Atualização de senha mediante sessão autorizada. |
| POST | `/rest/v1/rpc/sb_account` | Operações de conta, preferências e área da equipe. |
| POST | `/rest/v1/rpc/sb_visit` | Fluxo de visita e fila por unidade. |
| POST | `/rest/v1/rpc/sb_record` | Gravação de frases e sinais em `/gravar` e de sinais confirmados no Tradutor por quem autoriza, sem conta. |
| POST | `/rest/v1/rpc/sb_recordings` | Conferência e exportação das gravações, só para administradores. |

O tradutor e o Tutor básico podem ser usados sem login. As operações de treinamento no back-end usam controles de acesso por participante ou chave administrativa, não o JWT do portal.

### Comunicação em tempo real

| Hub SignalR | Finalidade |
| --- | --- |
| `/hubs/sign` | Processamento dos movimentos e resultados de reconhecimento. |
| `/hubs/room` | Comunicação entre participantes e eventos da sala. |

### Exemplo de requisição

A API pode ser testada com cURL, Postman ou Insomnia. Não existe uma interface Swagger publicada nesta versão.

```bash
curl -X POST http://localhost:5050/api/translate/text-to-sign \
  -H "Content-Type: application/json" \
  -d '{"text":"Olá","sourceLanguage":"pt-BR","targetSignLocale":"LIBRAS-BR"}'
```

A resposta inclui as glosas, os itens de reprodução e informações de cobertura. O processamento não comprova por si só que a tradução está linguisticamente correta.

## 5. Regras de negócio

- **RN01 — Acesso:** visitantes podem iniciar os fluxos públicos sem cadastro; funções privadas de conta e equipe dependem de autenticação e permissões.
- **RN02 — Isolamento:** as operações de conta e organização seguem as autorizações do serviço; registro, listagem e exclusão de amostras utilizam controles de acesso por participante ou administração.
- **RN03 — Consentimento:** a contribuição de dados de treinamento exige aceite explícito; o back-end recebe coordenadas numéricas, não gravações brutas da câmera nesse fluxo. Em `/gravar` e no Tradutor, a pessoa recebe um código para apagar tudo.
- **RN04 — Revisão das traduções:** resultados incertos ou com cobertura incompleta devem ser revisados; sugestões não equivalem a mensagens confirmadas.
- **RN05 — Treino pessoal:** os exemplos e a conferência independente permitem reconhecer um pequeno conjunto de sinais/frases ensinados pelo próprio usuário. O treino pessoal não substitui automaticamente o modelo geral.
- **RN06 — Atendimento:** o fluxo por unidade depende de configuração, disponibilidade e permissões; as demonstrações fictícias não equivalem a atendimento real validado.

## 6. Testes e qualidade

```bash
dotnet test SignBridge.sln -c Release
npm --prefix frontend run lint
npm --prefix frontend run test:ci
npm --prefix frontend run build
```

Os cinco grupos automatizados de CI (backend, front-end, ML, Docker e testes de ponta a ponta/acessibilidade) foram aprovados na [execução de 21/12/2026](https://github.com/Gabrielfr5491/SignBridge/actions/runs/50867229483), referente à versão com Tutor sem vídeos gravados. Esses testes confirmam comportamento de software; não são prova de compreensão de conversas reais em Libras.

A biblioteca de Libras contém 10.843 sinais, com os 40 conceitos e as 26 letras do MVP; a de ASL, só os conceitos e as letras. A validação técnica dos clipes glTF não é validação linguística. Os indicadores históricos de latência, cobertura, testes e treinamento sintético estão detalhados em [docs/QUALIDADE.md](docs/QUALIDADE.md) e [docs/ML_REPORT.md](docs/ML_REPORT.md).

## 7. Documentação complementar

- [Histórico do desenvolvimento](docs/PROGRESSO.md)
- [Execução e implantação](docs/DEPLOY.md)
- [Atendimento e configuração](docs/ATENDIMENTO.md)
- [Gravações de Libras para o treino](docs/GRAVACOES.md)
- [Relatório de qualidade](docs/QUALIDADE.md)
- [Relatório de aprendizado de máquina](docs/ML_REPORT.md)
- [Validação linguística pendente](docs/PENDENTE_VALIDACAO.md)
- [Protocolos de validação](docs/validacao/)
- [Texto acadêmico](docs/TCC.md)
- [Apresentação e roteiro](docs/banca/slides.html)
- [Decisões de arquitetura](docs/adr/)

