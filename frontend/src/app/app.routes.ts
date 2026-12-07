import { Routes } from '@angular/router';

export const routes: Routes = [
  {
    path: '',
    pathMatch: 'full',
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
  {
    path: '**',
    redirectTo: '',
  },
];
