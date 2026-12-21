# Treinamento a partir do Estúdio

## Uso pessoal (já integrado no cliente)

O Estúdio pode ensinar de dois a seis itens ao comparador temporal do próprio navegador. O usuário grava três capturas diferentes de cada sinal em movimento ou frase (3 s para sinais do catálogo, 6 s para frases personalizadas) e escolhe **Treinar com esta captura** na revisão. Capturas paradas, repetidas, com perda longa de mãos, múltiplos turnos ou dados inválidos não entram. Depois, **Iniciar conferência** bloqueia alterações aos exemplos e exige uma captura separada por item, reconhecida corretamente; a captura de conferência nunca é usada como exemplo de treino.

O classificador de exemplos usa a representação de mãos, braços e pistas faciais do leitor pessoal existente, 32 pontos temporais e DTW com limite de distância e separação entre classes. É aprendizado local por exemplos, não uma atualização dos pesos do ONNX geral, nem tradução livre de Libras. Um teste por item verifica repetibilidade básica por aquela pessoa — não valida fluência do idioma, uso clínico ou generalização para novas pessoas. O modelo tem vocabulário fechado e pode errar até mesmo quando aceita uma captura; sempre revise a sugestão.

**Usar meu treino no Tradutor** abre a direção sinais → texto no modo local. A câmera não negocia SignalR nem envia landmarks ao servidor neste modo. Turnos são separados por intervalo de repouso das mãos; cada resultado é identificado como sugestão do treino pessoal, não como tradução validada. Mensagens só são confirmadas quando o usuário decide. É possível retornar ao modelo geral depois de desligar a câmera. Idiomas diferentes de Libras-BR → português não usam o treino pessoal.

A contribuição tradicional continua separada e só transmite os pontos após o botão **Enviar amostra**; frases personalizadas não são enviadas como se fossem um sinal isolado. Por padrão, o treino pessoal vive em memória durante navegação no site. A caixa de autorização e **Salvar neste navegador** permitem manter os exemplos normalizados no armazenamento local explícito, sem vídeo/áudio. **Apagar treino pessoal** remove essa cópia. Não salvar em dispositivos compartilhados; não incluir dados identificáveis nos rótulos.

## Candidato ao modelo geral (offline, sem promoção automática)

A opção **Exportar para treinamento geral (JSON)** salva a captura de um conceito do catálogo no formato já aceito pelo minerador de amostras do Estúdio; nenhuma transferência externa ocorre. A opção anterior de envio consentido continua guardando a amostra no servidor, no diretório configurado. Cópias de amostras são dados privados; não faça commit ou upload público. Só use amostras cuja autorização de uso, retenção e eventual finalidade comercial esteja documentada.

Com uma coleção adequadamente autorizada e rotulada por sinalizadores distintos, o pipeline existente é:

```sh
python tools/dataset_miner.py --mode studio --language LIBRAS --studio-locale LIBRAS-BR \
    --input-dir /private/consented-studio-samples --output /private/studio-libras.parquet
python tools/train_export_onnx.py --dataset /private/studio-libras.parquet \
    --output /private/candidate-libras.onnx --labels-output /private/candidate-labels.json \
    --metrics-output /private/candidate-metrics.json --dataset-source real-consented-studio
```

O minerador divide por pessoa, não por gravação. Treinar somente com um usuário não serve à avaliação do modelo geral: exige conjuntos de pessoas separados e cobertura suficiente das classes existentes, controles reais de repouso e desconhecidos, auditoria de erros linguísticos e avaliação por sinalizadores fluentes. Não substitua `models/libras.onnx` automaticamente com base em poucas gravações. O modelo geral continua o mesmo; o retreino global deve gerar um candidato separado e ser avaliado antes de qualquer implantação.
