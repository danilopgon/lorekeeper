import {
  afterNextRender,
  Component,
  computed,
  DestroyRef,
  effect,
  ElementRef,
  inject,
  Injector,
  input,
  signal,
  untracked,
} from '@angular/core';
import { RouterLink } from '@angular/router';
import { StateRunStateDto } from '../../../../shared/api/generated/state';
import { stateErrorMessage, toStateApiError } from '../../api/state-api-error';
import { StateSourcesStore } from '../../state/state-sources.store';

/** Above this a source does not propose on its own, and the action shows its cost (`03`). */
const automaticLimitBytes = 50 * 1024;

const neurons = new Intl.NumberFormat('es');

/** What one source can do for the campaign's state: propose changes, its run and what is pending. */
@Component({
  imports: [RouterLink],
  selector: 'app-source-proposals',
  templateUrl: './source-proposals.component.html',
})
export class SourceProposalsComponent {
  readonly campaignId = input.required<string>();
  readonly sourceId = input.required<string>();
  readonly sourceTitle = input.required<string>();

  private readonly store = inject(StateSourcesStore);
  private readonly host = inject<ElementRef<HTMLElement>>(ElementRef);
  private readonly injector = inject(Injector);
  private readonly destroyRef = inject(DestroyRef);

  protected readonly source = computed(() => this.store.sources().get(this.sourceId()));
  protected readonly runState = computed(() => this.source()?.run?.state);
  protected readonly running = computed(
    () => this.runState() === 'queued' || this.runState() === 'processing',
  );
  protected readonly runError = computed(() => {
    const run = this.source()?.run;
    return run?.state === 'failed' ? stateErrorMessage(run.errorCode) : null;
  });
  protected readonly pending = computed(() => {
    const count = Number(this.source()?.pending ?? 0);
    if (count === 0) {
      return null;
    }
    return count === 1 ? '1 propuesta pendiente' : `${count} propuestas pendientes`;
  });
  /** The approximate cost, only for a source the GM must decide to spend on. */
  protected readonly cost = computed(() => {
    const source = this.source();
    if (!source?.estimatedNeurons || Number(source.publishedBytes) <= automaticLimitBytes) {
      return null;
    }
    return neurons.format(Number(source.estimatedNeurons));
  });

  protected readonly busy = signal(false);
  private readonly refusal = signal<{ message: string; status: string } | null>(null);
  private readonly status = computed(() => `${this.source()?.proposable} ${this.runState()}`);
  /** Why the last request failed, until what the source can do changes. */
  protected readonly error = computed(() => this.refusal()?.message ?? null);
  /** Set only when a run ends, so loading the page announces nothing. */
  protected readonly announcement = signal('');
  private previousRun: StateRunStateDto | undefined;

  constructor() {
    effect(() => {
      const status = this.status();
      untracked(() => {
        if (this.refusal() && this.refusal()?.status !== status) {
          this.refusal.set(null);
        }
      });
    });
    effect(() => {
      const state = this.runState();
      untracked(() => {
        const wasRunning = this.previousRun === 'queued' || this.previousRun === 'processing';
        if (wasRunning !== this.running()) {
          this.keepFocus();
        }
        if (wasRunning && state === 'succeeded') {
          this.announcement.set(
            `«${this.sourceTitle()}»: ${this.pending() ?? 'sin propuestas pendientes'}.`,
          );
        } else if (wasRunning && state === 'failed') {
          this.announcement.set(`«${this.sourceTitle()}»: ${this.runError()}`);
        }
        this.previousRun = state;
      });
    });
  }

  protected async propose(): Promise<void> {
    if (this.busy()) {
      return;
    }
    this.busy.set(true);
    this.refusal.set(null);
    this.announcement.set('');
    try {
      await this.store.propose(this.campaignId(), this.sourceId());
    } catch (error) {
      const { code } = toStateApiError(error);
      await this.store.reload();
      if (code !== 'state_run_in_progress' && !this.destroyRef.destroyed) {
        this.refusal.set({ message: stateErrorMessage(code), status: this.status() });
        this.focusRefusal();
      }
    } finally {
      this.busy.set(false);
    }
  }

  /** A refusal can take the action away; focus then goes to the reason. */
  private focusRefusal(): void {
    afterNextRender(
      () => {
        if (document.activeElement === document.body) {
          this.host.nativeElement.querySelector<HTMLElement>('button, [data-refusal]')?.focus();
        }
      },
      { injector: this.injector },
    );
  }

  /** The action and the run's progress replace each other: focus on one moves to the other. */
  private keepFocus(): void {
    const focused = this.host.nativeElement.querySelector('button:focus, [data-run]:focus');
    if (focused) {
      afterNextRender(
        () => this.host.nativeElement.querySelector<HTMLElement>('button, [data-run]')?.focus(),
        { injector: this.injector },
      );
    }
  }
}
