# Validação do balcão de atendimento

**Estado atual** — recepção fictícia, sem unidade parceira, vídeos ou dados de treinamento aprovados. Os testes automatizados cobrem comportamento do software. A autorização para uso público depende de validação com pessoas surdas fluentes, atendentes e responsável da unidade.

## Decidir o que testar

Registre com a equipe a tarefa recorrente, onde ocorre o mal-entendido, o pedido correto, o próximo passo e a resposta permitida. Escolha um único balcão. Defina antes do ensaio os limites de tempo, erros, desistências e compreensão para prosseguir, quem pode suspender e quais canais acessíveis indicar. Registre a versão e o responsável pela decisão fora da área pública.

Comece com “Onde retiro meu documento?” e “Retirada no balcão 2” apenas como exemplo fictício. O catálogo atual tem respostas fixas em `src/SignBridge.Api/Atendimento/Catalog.cs`. Se elas não corresponderem à realidade local, adapte os pares, atualize a versão no servidor e em `frontend/src/app/atendimento/recognition.ts`, teste e faça uma nova revisão de conteúdo. Habilite a expansão somente após validar o primeiro par.

## Preparar vídeos e controlar versões

Obtenha autorização para gravação, finalidade, prazo e distribuição pública de cada vídeo. Pessoas surdas fluentes devem revisar conteúdo, compreensão e variações de Libras. Teste a reprodução, repetição e instruções sem português em dois aparelhos. Valide o material em ambiente controlado antes da liberação. Não use animações, fotos ou vídeos de outras funções como substitutos.

Configure `Atendimento__Midia` para uma pasta protegida da API, fora do repositório. Dentro dela use `<id-da-unidade>/recepcao-1/`. O navegador recebe os clipes e o modelo habilitado, portanto não inclua arquivos de pesquisa, identificadores pessoais ou termos de consentimento. Use MP4 compatível com os dispositivos, até 4.000.000 bytes por arquivo e 24.000.000 no conjunto. Cada identificador abaixo corresponde a um arquivo com extensão `.mp4`.

| Grupo | Arquivos |
| --- | --- |
| Entrada e condição da unidade | `inicio`, `aviso`, `fechada` |
| Revisão, confirmação, espera e falhas | `revisar`, `confirmada`, `aguarde`, `fora`, `sem-rede` |
| Encerramento | `encerrar`, `resolvido` |
| Primeiro par | `retirar-documento`, `balcao-2` |
| Ampliação opcional | `horario`, `manha`, `recepcao`, `entrada`, `repetir` |
| Câmera opcional | `privacidade`, `enquadrar`, `recusa`, `sinalizar` e o arquivo adicional `model.json` |

Em `inicio`, demonstre obtenção do código e entrada. Em `aviso`, explique como procurar a recepção se a sessão terminar ou a entrada falhar. Em `revisar`, mostre como confirmar e descartar. Em `fora`, informe o limite do atendimento. Em `privacidade`, explique o processamento, o que é transmitido e como desligar.

O arquivo `review.json` é uma declaração da equipe responsável. Este modelo começa bloqueado. Preencha apenas após verificar a documentação correspondente. Guarde as evidências separadamente. A API confere versão, unidade, declarações, cabeçalho MP4 e integridade. Ela não autentica a identidade do revisor nem verifica a tradução.

```json
{
  "version": "recepcao-1",
  "unit": "",
  "approvalReference": "",
  "authorized": false,
  "deafReview": false,
  "twoDevices": false,
  "comprehension": false,
  "cameraApproved": false,
  "hashes": {}
}
```

Na pasta revisada, gere o objeto de hashes com Node.js 24. Compare com a lista de arquivos aprovados e copie o objeto para `hashes` sem alterar as declarações automaticamente.

```bash
node --input-type=module <<'JS'
import { readdirSync, readFileSync } from 'node:fs'
import { createHash } from 'node:crypto'
const files = readdirSync('.').filter(f => f.endsWith('.mp4') || f === 'model.json')
console.log(JSON.stringify(Object.fromEntries(files.map(f =>
  [f, createHash('sha256').update(readFileSync(f)).digest('hex')]
)), null, 2))
JS
```

Após a aprovação, instale o conjunto completo e use **Revalidar pacote**. A falta de aprovação básica ou alteração de um vídeo obrigatório bloqueia o balcão. Falha no complemento da câmera mantém as opções manuais revisadas. Para retirar uma aprovação, pause a unidade imediatamente, remova o pacote e revalide. A API mantém os bytes em memória até revalidação, alteração da unidade ou reinício.

## Reconhecimento experimental

A câmera usa o MediaPipe local. O classificador recebe posição dos pulsos e distâncias dos dedos ao pulso em oito instantes. A pessoa delimita a pergunta. O classificador recusa movimento insuficiente, rastreamento incompleto, distância excessiva ou ambiguidade entre classes. O reconhecimento não interpreta sentenças livres. A pessoa sempre revisa e confirma.

Use uma coleta de pesquisa separada da operação. Varie pessoas, sinalizações, iluminação, aparelhos, enquadramento e duração. Não grave sessões de atendimento. No diretório privado de pesquisa, prepare um array JSON de amostras com os campos abaixo.

| Campo | Conteúdo |
| --- | --- |
| `authorized` | Booleano confirmado para a finalidade de pesquisa |
| `signer` | Pseudônimo estável e exclusivo, sem nome civil |
| `split` | `train`, `validation` ou `test`, sem repetir a mesma pessoa entre conjuntos |
| `label` | `retirar-documento`, `horario`, `recepcao`, `pausa`, `fora`, `parcial` ou `parecida` |
| `frames` | Até 360 quadros. Cada quadro contém `poseWorldLandmarks` com 99 números, `leftHandWorldLandmarks` e `rightHandWorldLandmarks` com 63 números cada, em ordem XYZ. Use arrays vazios para rastreamento ausente. |
| `durationMs`, `latencyMs` | Duração da janela e tempo observado do fim do gesto à sugestão estável em aparelho típico, em milissegundos |

Na raiz, selecione uma pasta de pesquisa restrita e um caminho de saída novo.

```bash
node tools/atendimento.mjs "$PESQUISA/amostras.json" "$PESQUISA/model.json" > "$PESQUISA/avaliacao.json"
```

O algoritmo calcula centros no treino, escolhe limiar e margem na validação e avalia uma vez no teste independente. Inclua as classes positivas treinadas e as quatro condições negativas em validação e teste. Os mínimos técnicos do script não garantem representatividade. Se houver erro de classificação no teste ou nenhuma identificação correta em alguma classe treinada, o script não emite o modelo. Reserve um novo teste independente após qualquer ajuste orientado por resultados.

Inspecione acertos, erros, recusas e perda de rastreamento por opção, falsos acionamentos por minuto de pausa e latências mediana e p95. Valores ausentes exigem medição. Compare com o modelo anterior e com a seleção sem câmera. O modelo produzido é um candidato. A liberação requer avaliação humana, autorização de distribuição das características agregadas, `cameraApproved`, opção da unidade e `Atendimento__Camera=true`.

## Ensaio de compreensão em duas telas

1. Em ambiente controlado, teste com pessoas surdas fluentes e atendentes. Alterne a ordem das duas condições para a mesma tarefa. Compare opções em Libras com e sem câmera. Verifique separadamente se a equipe entendeu a pergunta e se o visitante entendeu o próximo passo, no formato de preferência de cada pessoa.
2. Inclua uma proposta propositalmente incorreta em simulação, descarte, segundo turno sem reiniciar a câmera, repetição, assunto desconhecido e encerramento. Observe se a pessoa conclui sem português.
3. Use dois aparelhos físicos, teclado e tela estreita. Teste baixa luz, câmera bloqueada, pausada e desligada, mãos fora do quadro, queda de rede, recibo perdido, reconexão, código usado ou expirado, atendente sem acesso, fechamento de aba e reuso do tablet. Inspecione requisições e quadros WebSocket. Verifique ausência de rascunhos, imagens e coordenadas e confirme que a câmera para.
4. Suspenda se houver vazamento, envio sem confirmação, captura persistente, resposta com consequência relevante ou falha para encerrar. Teste a pausa pela equipe. Verifique se ela consegue operar o balcão sem ajuda do criador.
5. Registre apenas resultados autorizados, sem nomes, mídia, texto ou histórico de conversa. Para a comparação local, use um array de pares com `authorized`, `first` (`options` ou `camera`) e dois objetos, `options` e `camera`. Cada objeto contém os booleanos `visitorUnderstood`, `staffUnderstood`, `independent` (revisão sem português), `abandoned`, `critical` (qualquer incidente impeditivo), as contagens `corrections` e `wrongConfirmed` e a duração `seconds`. Descarte os registros individuais segundo o protocolo e retenha o relatório agregado.

```bash
node tools/atendimento-avaliar.mjs "$PESQUISA/pares.json" > "$PESQUISA/comparacao.json"
```

O relatório contabiliza compreensão bilateral, desistências, tempo dos atendimentos concluídos, correções e confirmações equivocadas. A recomendação não libera a câmera. Mantenha as opções sem IA se a câmera piorar o resultado ou não demonstrar ganho. Decida com a unidade se os critérios combinados foram atingidos e repita a validação antes de expandir.
