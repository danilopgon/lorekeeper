import {
  afterNextRender,
  Component,
  computed,
  effect,
  ElementRef,
  inject,
  Injector,
  input,
  signal,
} from '@angular/core';
import { FormsModule } from '@angular/forms';
import { groupEntities } from '../../models/entity-groups';
import { CampaignStateStore } from '../../state/campaign-state.store';
import { EntityRowComponent } from '../entity-row/entity-row.component';

/** The campaign's entities by kind, with a filter by name or alias. */
@Component({
  imports: [EntityRowComponent, FormsModule],
  selector: 'app-entity-list',
  templateUrl: './entity-list.component.html',
})
export class EntityListComponent {
  readonly campaignId = input.required<string>();

  protected readonly store = inject(CampaignStateStore);
  private readonly host = inject<ElementRef<HTMLElement>>(ElementRef);
  private readonly injector = inject(Injector);
  protected readonly filter = signal('');
  protected readonly groups = computed(() => groupEntities(this.store.entities(), this.filter()));
  protected readonly countFolio = computed(() => {
    const count = this.store.entities().length;
    if (count === 0) {
      return undefined;
    }
    return count === 1 ? '1 entidad' : `${count} entidades`;
  });
  /** Facts whose source was updated or removed since they were accepted. */
  protected readonly flagged = computed(() => {
    const count = this.store
      .entities()
      .flatMap((entity) => entity.facts)
      .filter((fact) => fact.review !== null).length;
    if (count === 0) {
      return undefined;
    }
    return count === 1
      ? 'Hay 1 dato por revisar: su fuente ha cambiado.'
      : `Hay ${count} datos por revisar: sus fuentes han cambiado.`;
  });
  protected readonly resultCount = computed(() => {
    if (this.filter().trim() === '') {
      return '';
    }
    const count = this.groups().reduce((total, group) => total + group.entities.length, 0);
    return count === 1 ? '1 entidad encontrada.' : `${count} entidades encontradas.`;
  });

  constructor() {
    effect(() => {
      this.groups();
      this.keepFocus();
    });
  }

  /**
   * A new kind or current value builds a row again elsewhere in the list. When that takes focus
   * away, it returns to the same field, fact or entity, or to the section heading if it is not shown.
   */
  private keepFocus(): void {
    const active = document.activeElement;
    if (!active || !this.host.nativeElement.contains(active)) {
      return;
    }
    const row = active.closest('app-fact-row') ?? active.closest('app-entity-row');
    const heading = row?.querySelector('[data-fact], [data-entity]')?.id;
    if (!heading) {
      return;
    }
    afterNextRender(
      () => {
        if (document.activeElement === document.body) {
          const field = active.id ? document.getElementById(active.id) : null;
          const target = field ?? document.getElementById(heading);
          target?.closest('details')?.setAttribute('open', '');
          (target ?? document.getElementById('workspace-section-heading'))?.focus();
        }
      },
      { injector: this.injector },
    );
  }
}
