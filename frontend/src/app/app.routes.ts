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
    canMatch: [hasTranslatorDeepLinkQuery],
    loadComponent: () =>
      import('./translation/translator-page.component').then((m) => m.TranslatorPageComponent),
  },
  {
    path: '',
    pathMatch: 'full',
    loadComponent: () =>
      import('./landing/landing-page.component').then((m) => m.LandingPageComponent),
  },
  {
    path: 'translator',
    loadComponent: () =>
      import('./translation/translator-page.component').then((m) => m.TranslatorPageComponent),
  },
  {
    path: 'training',
    loadComponent: () =>
      import('./training/training-studio.component').then((m) => m.TrainingStudioComponent),
  },
  {
    path: 'room',
    loadComponent: () =>
      import('./room/bilingual-call-room.component').then((m) => m.BilingualCallRoomComponent),
  },
  ...pilotRoutes,
  {
    path: '**',
    redirectTo: '',
  },
];
