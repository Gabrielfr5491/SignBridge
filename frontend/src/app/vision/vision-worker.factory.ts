import { InjectionToken } from '@angular/core';

export type VisionWorkerFactory = () => Worker | null;

export const VISION_WORKER_FACTORY = new InjectionToken<VisionWorkerFactory>(
  'VISION_WORKER_FACTORY',
  {
    providedIn: 'root',
    factory: () => () =>
      typeof Worker !== 'undefined'
        ? new Worker(new URL('./vision.worker', import.meta.url), { type: 'module' })
        : null,
  },
);
