# Guias em vídeo do SignBridge

Dois vídeos de cerca de oito segundos explicam a interface: como reproduzir a
demonstração e como comparar a postura no Tutor. Não são traduções, exemplos
validados de Libras nem dados de treino.

- Animação: Google Flow, Veo 3.1 Lite, uma geração por guia.
- Narração em português: [Piper](https://github.com/OHF-Voice/piper1-gpl) com
  [pt_BR-cadu-medium](https://huggingface.co/rhasspy/piper-voices/blob/main/pt/pt_BR/cadu/medium/MODEL_CARD);
  a ficha informa CC0 para o corpus de voz. A narração substitui o áudio gerado pelo Flow.
- As legendas WebVTT são sincronizadas com as duas frases da narração e incluídas
  no player. O MP4 também tem uma faixa de legenda em português. A interface
  mantém o texto legível mesmo se o vídeo falhar.
- Os arquivos finais ficam em `frontend/public/assets/videos/guias`. A página
  abre os vídeos sob demanda, sem autoplay e sem dependência da API.
