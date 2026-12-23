import { signal } from '@angular/core';
import { Cloud } from '../account/cloud';
import { isStatus } from './contributor';

type Take = { id: string; data: string } & (
  | { phrase: string }
  /** A sign confirmed in the translator, and the text the person read when choosing it. */
  | { sign: string; text: string }
);
export type Job = { code: string } & (
  { op: 'save'; arg: Take } | { op: 'undo'; arg: { id: string } }
);

/** Sends the takes one at a time, in order. What could not be sent stays here for another try. */
export class Outbox {
  readonly jobs = signal<readonly Job[]>([]);
  readonly failed = signal(false);
  private sending = false;

  constructor(
    private readonly cloud: Cloud,
    private readonly on: {
      /** The service has no more space, or the code was deleted. No take that waits can be stored. */
      closed: (reason: 'full' | 'deleted', code: string) => void;
      done?: (job: Job) => void;
    },
  ) {}

  add(job: Job): void {
    this.jobs.update((jobs) => [...jobs, job]);
    void this.send();
  }

  /** The first job may already have arrived, even without an answer, so it is undone on the server. */
  undo(code: string, id: string): void {
    const waiting = this.jobs().find((job, i) => i > 0 && job.arg.id === id);
    if (waiting) this.drop((job) => job === waiting);
    else this.add({ op: 'undo', code, arg: { id } });
  }

  drop(which: (job: Job) => boolean): void {
    this.jobs.update((jobs) => jobs.filter((job) => !which(job)));
  }

  async send(): Promise<void> {
    if (this.sending) return;
    this.sending = true;
    this.failed.set(false);
    try {
      for (let job = this.jobs().at(0); job; job = this.jobs().at(0)) {
        const current = job;
        try {
          await this.cloud.record(current.op, current.code, current.arg);
          this.on.done?.(current);
        } catch (error) {
          const full = isStatus(error, 507);
          if (full || isStatus(error, 404)) {
            this.drop((other) => other.code === current.code && (!full || other.op === 'save'));
            this.on.closed(full ? 'full' : 'deleted', current.code);
            continue;
          }
          // Refused for good, so sending again would only block the next ones.
          // 409 means that there are already enough takes, for example from another tab.
          if (![400, 403, 409, 413].some((status) => isStatus(error, status))) throw error;
        }
        this.drop((other) => other === current);
      }
    } catch {
      this.failed.set(true);
    } finally {
      this.sending = false;
    }
  }
}
