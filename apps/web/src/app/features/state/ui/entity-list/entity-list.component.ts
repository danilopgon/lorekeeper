import { Component, computed, inject, input, signal } from '@angular/core';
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
}
