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
    startsHow: 'Mão aberta e dedos relaxados na altura do ombro/rosto.',
    movesHow: 'Aceno lateral curto com expressão acolhedora.',
    endsHow: 'Retorna suavemente à posição neutra.',
    videoUrl: 'assets/videos/libras/sinal-ola.webm',
    posterUrl: 'assets/videos/libras/sinal-ola.jpg',
    vttUrl: 'assets/videos/libras/sinal-ola.vtt',
  },
  {
    conceptId: 'COURTESY_THANK_YOU',
    title: 'OBRIGADO',
    startsHow: 'Palma aberta com pontas dos dedos próximas à testa.',
    movesHow: 'Desce em arco suave para frente em direção ao interlocutor.',
    endsHow: 'Palma voltada para fora com leve inclinação da cabeça.',
    videoUrl: 'assets/videos/libras/sinal-obrigado.webm',
    posterUrl: 'assets/videos/libras/sinal-obrigado.jpg',
    vttUrl: 'assets/videos/libras/sinal-obrigado.vtt',
  },
  {
    conceptId: 'VERB_WANT',
    title: 'QUERER',
    startsHow: 'Mãos à frente do tronco com dedos levemente curvados.',
    movesHow: 'Puxa em garra em direção ao peito.',
    endsHow: 'Pausa breve próximo ao tronco.',
    videoUrl: 'assets/videos/libras/sinal-querer.webm',
    posterUrl: 'assets/videos/libras/sinal-querer.jpg',
    vttUrl: 'assets/videos/libras/sinal-querer.vtt',
  },
  {
    conceptId: 'NOUN_WATER',
    title: 'ÁGUA',
    startsHow: 'Mão em configuração em L com polegar próximo ao queixo.',
    movesHow: 'Oscilação curta tocando suavemente a região do queixo.',
    endsHow: 'Pausa rápida no ponto de articulação.',
    videoUrl: 'assets/videos/libras/sinal-agua.webm',
    posterUrl: 'assets/videos/libras/sinal-agua.jpg',
    vttUrl: 'assets/videos/libras/sinal-agua.vtt',
  },
  {
    conceptId: 'VERB_HELP',
    title: 'AJUDAR',
    startsHow: 'Mão de apoio em palma aberta e mão ativa apoiada sobre ela.',
    movesHow: 'Avança junto na direção de quem recebe a ajuda (Eu → Você ou Você → Eu).',
    endsHow: 'Estabiliza ao concluir a trajetória direcional.',
    videoUrl: 'assets/videos/libras/sinal-ajudar.webm',
    posterUrl: 'assets/videos/libras/sinal-ajudar.jpg',
    vttUrl: 'assets/videos/libras/sinal-ajudar.vtt',
  },
];

export function findTutorLesson(conceptId: string): TutorReviewedLesson | null {
  const normalized = conceptId.trim().toUpperCase();
  return TUTOR_REVIEWED_LESSONS.find((l) => l.conceptId === normalized) ?? null;
}
