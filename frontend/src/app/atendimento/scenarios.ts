// Fictional exchanges for the public, local-only walkthrough.
export const scenarios = [
  {
    id: 'energia',
    icon: 'power',
    place: 'Companhia de energia',
    // Frases deste cenário que a câmera do Tradutor também reconhece (tools/uece_sentence_texts.json).
    question: 'Oi, eu quero emitir a segunda via da minha fatura.',
    answer: 'Certo. Já imprimi a segunda via. Pode pagar até o dia 15.',
  },
  {
    id: 'recepcao',
    icon: 'desk',
    place: 'Recepção',
    question: 'Onde retiro meu documento?',
    answer: 'No balcão 3, ao lado do elevador.',
  },
  {
    id: 'loja',
    icon: 'store',
    place: 'Loja e farmácia',
    question: 'Tem protetor solar em estoque?',
    answer: 'Sim. Fica no corredor 2, perto do caixa.',
  },
  {
    id: 'faculdade',
    icon: 'campus',
    place: 'Faculdade',
    question: 'Como chego à secretaria?',
    answer: 'Siga até o bloco B e entre na primeira sala à direita.',
  },
] as const;

export interface Exchange {
  question: string;
  answer: string;
}
export const followUps: Record<(typeof scenarios)[number]['id'], Exchange[]> = {
  energia: [
    {
      question: 'Quero alterar a forma de pagamento para Pix.',
      answer: 'Pronto. A próxima fatura virá com o código do Pix.',
    },
    {
      question: 'Faltou energia em toda a minha rua.',
      answer: 'A equipe já está a caminho. A previsão de volta é às 16h.',
    },
  ],
  recepcao: [
    { question: 'Até que horas posso retirar?', answer: 'O balcão 3 atende até as 17h de hoje.' },
    {
      question: 'Preciso pegar senha?',
      answer: 'Sim. Escolha “Retirada” no painel ao lado da entrada.',
    },
  ],
  loja: [
    { question: 'Quanto custa?', answer: 'Nesta simulação, o protetor solar custa R$ 39,90.' },
    { question: 'Onde posso pagar?', answer: 'No caixa junto à saída, depois do corredor 2.' },
  ],
  faculdade: [
    {
      question: 'Até que horas a secretaria atende?',
      answer: 'Hoje a secretaria do bloco B atende até as 18h.',
    },
    {
      question: 'Como chego lá sem usar escadas?',
      answer: 'Use a rampa junto à biblioteca para chegar ao bloco B.',
    },
  ],
};
