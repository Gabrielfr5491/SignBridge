import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { SoloConversationComponent } from './solo-conversation';
import { SIGNBRIDGE_FETCH_FN } from '../translation/text-to-sign.service';
import type { TextToSignResponse } from '../translation/text-to-sign.contracts';

describe('Ensaio individual', () => {
  const translate = jest.fn();
  const response: TextToSignResponse = {
    normalizedInput: 'Eu te ajudo',
    sourceLanguage: 'pt-BR',
    targetSignLocale: 'LIBRAS-BR',
    engine: 'TEST',
    usedFallback: false,
    cacheHit: false,
    fallbackReason: null,
    crossFadeSeconds: 0.22,
    coverageStatus: 'COVERED',
    items: [
      {
        conceptId: 'VERB_HELP',
        gloss: 'AJUDAR',
        isFingerspelling: false,
        fingerspellingWord: null,
        directionalVector: 'NONE',
        facialExpressionHint: null,
        validationStatus: 'PENDENTE_VALIDACAO',
        usedRegionalFallback: false,
        clipUrl: '/api/clips/concepts/verb_help.glb',
        letterClipUrls: [],
      },
    ],
  };
  let component: SoloConversationComponent;
  beforeEach(() => {
    translate.mockReset();
    TestBed.configureTestingModule({
      imports: [SoloConversationComponent],
      providers: [
        provideRouter([]),
        { provide: SIGNBRIDGE_FETCH_FN, useValue: async () => ({ ok: true, json: translate }) },
      ],
    }).overrideComponent(SoloConversationComponent, { set: { template: '' } });
    component = TestBed.createComponent(SoloConversationComponent).componentInstance;
  });
  it('requires camera candidate confirmation and refuses incomplete translation', async () => {
    component.propose('Preciso de ajuda.');
    expect(component.question()).toBe('');
    component.confirm();
    component.propose('Não sobrescrever');
    expect(component.question()).toBe('Preciso de ajuda.');
    expect(component.draft()).toBe('');
    component.editReply('Eu te ajudo');
    translate.mockResolvedValue({
      ...response,
      coverageStatus: 'PARTIAL',
      untranslatedSpans: ['sacola', 'provador'],
    });
    await component.translate();
    expect(component.queue()).toHaveLength(0);
    expect(component.notice()).toContain('O avatar não tem sinal para “sacola” e “provador”.');
    expect(component.reply()).toBe('Eu te ajudo');
    component.finishTurn();
    expect(component.completed()).toHaveLength(0);
  });
  it('records only played output and keeps two turn types separate', async () => {
    component.propose('Preciso de ajuda.');
    component.confirm();
    component.editReply('Eu te ajudo');
    translate.mockResolvedValue(response);
    await component.translate();
    expect(component.queue()).toHaveLength(1);
    component.finishTurn();
    expect(component.completed()).toHaveLength(0);
    component.played.set(1);
    component.finishTurn();
    expect(component.completed()[0].rendering).toBe('avatar');
    expect(component.question()).toBe('');
    component.propose('Quero água, por favor.');
    component.confirm();
    component.editReply('Eu te ajudo');
    component.showExample();
    expect(component.video()?.phrase).toBe('Eu te ajudo');
    component.finishTurn();
    expect(component.completed()).toHaveLength(1);
    component.videoEnded.set(true);
    component.finishTurn();
    expect(component.completed().map((x) => x.rendering)).toEqual(['avatar', 'video']);
  });
  it('clears stale response and cancels without recording turn', async () => {
    component.propose('Preciso de ajuda.');
    component.confirm();
    component.editReply('Eu te ajudo');
    component.showExample();
    component.editReply('Resposta alterada');
    expect(component.video()).toBeNull();
    expect(component.output()).toBe('');
    translate.mockResolvedValue(response);
    const pending = component.translate();
    component.cancelRequest();
    await pending;
    expect(component.queue()).toHaveLength(0);
    expect(component.completed()).toHaveLength(0);
    expect(component.reply()).toBe('Resposta alterada');
  });
});
