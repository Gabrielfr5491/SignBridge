import { Routes } from '@angular/router';

export const routes: Routes = [
  {
    path: 'training',
    loadComponent: () =>
      import('./training/training-studio.component').then((m) => m.TrainingStudioComponent),
  },
];
