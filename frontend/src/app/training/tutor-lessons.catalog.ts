export interface TutorReviewedLesson {
  conceptId: string;
  title: string;
  startsHow: string;
  movesHow: string;
  endsHow: string;
  videoUrl: string;
  posterUrl: string;
  vttUrl: string;
}

export const TUTOR_REVIEWED_LESSONS: readonly TutorReviewedLesson[] = [
  {
    conceptId: 'GREETING_HELLO',
    title: 'OLÁ',
    startsHow: 'Mão aberta na altura do rosto, com a palma para a frente.',
    movesHow: 'Aceno lateral curto com expressão acolhedora.',
    endsHow: 'Retorna suavemente à posição neutra.',
    videoUrl: 'assets/videos/sinais/sinal-ola.webm',
    posterUrl: 'assets/videos/sinais/sinal-ola.jpg',
    vttUrl: 'assets/videos/sinais/sinal-ola.vtt',
  },
  {
    conceptId: 'COURTESY_THANK_YOU',
    title: 'OBRIGADO',
    startsHow: 'Palma aberta com pontas dos dedos próximas à testa.',
    movesHow: 'Afasta-se da testa em um arco curto para a frente.',
    endsHow: 'Mão aberta ao lado do rosto, com leve inclinação da cabeça.',
    videoUrl: 'assets/videos/sinais/sinal-obrigado.webm',
    posterUrl: 'assets/videos/sinais/sinal-obrigado.jpg',
    vttUrl: 'assets/videos/sinais/sinal-obrigado.vtt',
  },
  {
    conceptId: 'VERB_WANT',
    title: 'QUERER',
    startsHow: 'Uma mão à frente do ombro, palma para cima e dedos levemente curvados.',
    movesHow: 'Puxa a mão em direção ao corpo, duas vezes.',
    endsHow: 'Pausa breve com a palma ainda para cima.',
    videoUrl: 'assets/videos/sinais/sinal-querer.webm',
    posterUrl: 'assets/videos/sinais/sinal-querer.jpg',
    vttUrl: 'assets/videos/sinais/sinal-querer.vtt',
  },
  {
    conceptId: 'NOUN_WATER',
    title: 'ÁGUA',
    startsHow: 'Mão em configuração em L com polegar próximo ao queixo.',
    movesHow: 'Dobra o indicador algumas vezes, sem tirar o polegar do queixo.',
    endsHow: 'Pausa rápida no ponto de articulação.',
    videoUrl: 'assets/videos/sinais/sinal-agua.webm',
    posterUrl: 'assets/videos/sinais/sinal-agua.jpg',
    vttUrl: 'assets/videos/sinais/sinal-agua.vtt',
  },
  {
    conceptId: 'VERB_HELP',
    title: 'AJUDAR',
    startsHow:
      'Uma mão aberta em pé, com a palma para a frente, e a outra encostada no antebraço dela.',
    movesHow:
      'As duas avançam juntas. Quando há direção (Eu → Você), a mão fechada vai sobre a palma até quem recebe.',
    endsHow: 'Pausa breve no fim do movimento.',
    videoUrl: 'assets/videos/sinais/sinal-ajudar.webm',
    posterUrl: 'assets/videos/sinais/sinal-ajudar.jpg',
    vttUrl: 'assets/videos/sinais/sinal-ajudar.vtt',
  },
];

export function findTutorLesson(conceptId: string): TutorReviewedLesson | null {
  const normalized = conceptId.trim().toUpperCase();
  return TUTOR_REVIEWED_LESSONS.find((l) => l.conceptId === normalized) ?? null;
}
