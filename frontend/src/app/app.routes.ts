import { CanMatchFn, Routes } from '@angular/router';
import { pilotRoutes } from './atendimento/routes';

export const hasTranslatorDeepLinkQuery: CanMatchFn = () => {
  if (typeof window === 'undefined') {
    return false;
  }
  const params = new URLSearchParams(window.location.search);
  return params.has('autostart') || params.has('mode') || params.has('phrase');
};

export const routes: Routes = [
  {
    path: '',
    pathMatch: 'full',
    title: 'Tradutor | SignBridge',
    canMatch: [hasTranslatorDeepLinkQuery],
    loadComponent: () =>
      import('./translation/translator-page.component').then((m) => m.TranslatorPageComponent),
  },
  {
    path: '',
    pathMatch: 'full',
    title: 'SignBridge | Apoio em Libras no atendimento a pessoas surdas',
    loadComponent: () =>
      import('./landing/landing-page.component').then((m) => m.LandingPageComponent),
  },
  {
    path: 'translator',
    title: 'Tradutor | SignBridge',
    loadComponent: () =>
      import('./translation/translator-page.component').then((m) => m.TranslatorPageComponent),
  },
  {
    path: 'training/frases',
    title: 'Treinar frases em Libras | SignBridge',
    loadComponent: () =>
      import('./translation/phrase-lab.component').then((m) => m.PhraseLabComponent),
  },
  {
    path: 'training',
    title: 'Tutor de sinais | SignBridge',
    loadComponent: () =>
      import('./training/training-studio.component').then((m) => m.TrainingStudioComponent),
  },
  {
    path: 'room',
    title: 'Sala bilíngue | SignBridge',
    loadComponent: () =>
      import('./room/bilingual-call-room.component').then((m) => m.BilingualCallRoomComponent),
  },
  {
    path: 'convite',
    title: 'Abrir convite | SignBridge',
    loadComponent: () => import('./atendimento/invite').then((m) => m.InviteComponent),
  },
  {
    path: 'conta',
    title: 'Minha conta | SignBridge',
    loadComponent: () => import('./account/portal').then((m) => m.PortalComponent),
  },
  {
    path: 'fila/:unit',
    title: 'Fila de atendimento | SignBridge',
    loadComponent: () => import('./account/portal').then((m) => m.PortalComponent),
  },
  {
    path: 'gravar',
    title: 'Gravar sinais em Libras | SignBridge',
    loadComponent: () => import('./recording/record-page').then((m) => m.RecordPageComponent),
  },
  {
    path: 'gravar/revisar',
    title: 'Conferir gravações | SignBridge',
    loadComponent: () => import('./recording/review-page').then((m) => m.ReviewPageComponent),
  },
  ...pilotRoutes,
  {
    path: '**',
    redirectTo: '',
  },
];
