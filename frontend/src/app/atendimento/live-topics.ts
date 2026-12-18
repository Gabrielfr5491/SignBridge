export const topics = [
  {
    id: 'hospital',
    title: 'Hospital',
    detail: 'Recepção, consultas e orientação no prédio',
    visitor: [
      'Tenho uma consulta marcada. Onde faço a entrada?',
      'Onde fica a recepção de exames?',
      'Como acompanho minha chamada sem áudio?',
      'Preciso de um intérprete de Libras.',
    ],
    staff: [
      'Você veio para uma consulta ou um exame?',
      'Quer que eu escreva o caminho até o setor?',
      'Vou verificar como você pode acompanhar a chamada no painel.',
      'Vou consultar a equipe sobre o intérprete.',
    ],
  },
  {
    id: 'farmacia',
    title: 'Farmácia',
    detail: 'Balcão, estoque e retirada de pedidos',
    visitor: [
      'Gostaria de falar com o farmacêutico.',
      'Podemos verificar se há um produto em estoque?',
      'Onde retiro um pedido feito pela internet?',
      'Pode escrever o preço e a forma de pagamento?',
    ],
    staff: [
      'Você veio retirar um pedido ou consultar um produto?',
      'Vou conferir a disponibilidade no balcão.',
      'Posso escrever as opções de pagamento.',
      'Vou chamar o farmacêutico para conversar com você.',
    ],
  },
  {
    id: 'recepcao',
    title: 'Recepção',
    detail: 'Senhas, documentos e horários',
    visitor: [
      'Onde tiro uma senha?',
      'Vim retirar um documento.',
      'Até que horas o balcão funciona?',
      'Pode me mostrar o caminho?',
    ],
    staff: [
      'Qual serviço você procura?',
      'Quer ajuda para localizar o balcão?',
      'Vou verificar o horário de retirada.',
      'Você consegue ver o painel de senhas?',
    ],
  },
  {
    id: 'loja',
    title: 'Loja',
    detail: 'Compras, trocas e pagamento',
    visitor: [
      'Tem este produto em outro tamanho?',
      'Posso trocar um produto?',
      'Quanto custa?',
      'Onde fica o caixa?',
    ],
    staff: [
      'Procura alguma cor ou tamanho?',
      'Vou conferir o estoque.',
      'Vou consultar as condições de troca.',
      'Quer que eu escreva o valor total?',
    ],
  },
  {
    id: 'faculdade',
    title: 'Faculdade',
    detail: 'Secretaria, salas e acessibilidade',
    visitor: [
      'Como chego à secretaria?',
      'Onde fica a minha sala?',
      'Quero falar com o setor de acessibilidade.',
      'Como solicito um intérprete para a aula?',
    ],
    staff: [
      'Você procura a secretaria ou a coordenação?',
      'Quer que eu indique o caminho sem escadas?',
      'Vou verificar o local da aula.',
      'Posso consultar o setor de acessibilidade.',
    ],
  },
] as const;
