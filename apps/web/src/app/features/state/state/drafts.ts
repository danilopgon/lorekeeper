import { signal } from '@angular/core';
import {
  StateEntityDto,
  StateEntityKindDto,
  StateFactDto,
} from '../../../shared/api/generated/state';

/** A correction being written. `opened` is what the form started from: only changes are sent. */
export interface EntityDraft {
  name: string;
  /** One alias per line, because a name may contain commas. */
  aliases: string;
  kind: StateEntityKindDto;
  readonly opened: StateEntityDto;
}

/** A fact's correction being written. */
export interface FactDraft {
  key: string;
  value: string;
  readonly opened: StateFactDto;
}

/**
 * Open correction forms by the id of what they correct. They live outside the rows because a row
 * is built again when its kind or the current value changes, or when the filter hides it.
 */
export class Drafts<T> {
  private readonly byId = signal<ReadonlyMap<string, T>>(new Map());

  /** The open form, if any. */
  get(id: string): T | undefined {
    return this.byId().get(id);
  }

  /** Opens a form, replacing the one already open for the same id. */
  open(id: string, draft: T): void {
    this.byId.update((current) => new Map(current).set(id, draft));
  }

  /** Drops a form once it is saved or cancelled. */
  close(id: string): void {
    this.byId.update((current) => new Map([...current].filter(([key]) => key !== id)));
  }

  /** Drops every form, when the campaign changes. */
  clear(): void {
    this.byId.set(new Map());
  }
}
