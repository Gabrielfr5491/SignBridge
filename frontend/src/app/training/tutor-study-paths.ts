interface TutorStudyStep {
  conceptId: string;
  objective: string;
}

interface TutorStudyPath {
  id: string;
  title: string;
  examplePhrase: string;
  steps: readonly TutorStudyStep[];
  review: string;
}

export const TUTOR_STUDY_PATHS: readonly TutorStudyPath[] = [
  {
    id: 'campus-info',
    title: 'Pedir informação no campus',
    examplePhrase: 'Olá, onde fica o banheiro?',
    steps: [
      { conceptId: 'GREETING_HELLO', objective: 'Observar a configuração inicial da mão em OLÁ.' },
    ],
    review:
      'A prática explora a postura de OLÁ. Consulte referências validadas para os demais sinais e a expressão da pergunta.',
  },
  {
    id: 'pedir-agua',
    title: 'Pedir água',
    examplePhrase: 'Quero água, por favor',
    steps: [
      { conceptId: 'VERB_WANT', objective: 'Observar a curvatura inicial dos dedos em QUERER.' },
      { conceptId: 'NOUN_WATER', objective: 'Comparar a posição estática dos dedos em ÁGUA.' },
    ],
    review:
      'Reveja as posturas de QUERER e ÁGUA. O Tutor não avalia a transição, a cortesia ou o sinal POR FAVOR.',
  },
  {
    id: 'oferecer-ajuda',
    title: 'Oferecer ajuda',
    examplePhrase: 'Eu te ajudo',
    steps: [
      {
        conceptId: 'VERB_HELP',
        objective: 'Observar a posição inicial da mão e a relação com a mão de apoio em AJUDAR.',
      },
    ],
    review:
      'Reveja de quem parte a ajuda e quem a recebe. A direção entre as pessoas e a relação entre as duas mãos não são avaliadas.',
  },
];

export function findTutorStudyPath(id: string | null): TutorStudyPath | null {
  return TUTOR_STUDY_PATHS.find((path) => path.id === id) ?? null;
}

export interface StudyPathProgress {
  pathId: string;
  stepId: string;
  practiced: readonly string[];
}

export function restoreStudyPaths(value: unknown): readonly StudyPathProgress[] {
  if (!Array.isArray(value)) return [];
  return TUTOR_STUDY_PATHS.flatMap((path) => {
    const stored = value.find(
      (candidate: unknown): candidate is StudyPathProgress =>
        typeof candidate === 'object' &&
        candidate !== null &&
        'pathId' in candidate &&
        candidate.pathId === path.id &&
        'stepId' in candidate &&
        typeof candidate.stepId === 'string' &&
        'practiced' in candidate &&
        Array.isArray(candidate.practiced),
    );
    if (!stored) return [];
    return [
      {
        pathId: path.id,
        stepId:
          path.steps.find((step) => step.conceptId === stored.stepId)?.conceptId ??
          path.steps[0].conceptId,
        practiced: path.steps
          .map((step) => step.conceptId)
          .filter((id) => stored.practiced.includes(id)),
      },
    ];
  });
}
