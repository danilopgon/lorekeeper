import { Component, computed, effect, inject, input, untracked } from '@angular/core';
import { RouterLink } from '@angular/router';
import { knowledgeStatusLabel } from '../../../sources/models/source-status';
import { groupProposals } from '../../models/proposal-groups';
import { CampaignStateStore } from '../../state/campaign-state.store';
import { EntityListComponent } from '../../ui/entity-list/entity-list.component';
import { ProposalRowComponent } from '../../ui/proposal-row/proposal-row.component';

/** State section of one campaign: proposals, which only the GM accepts, and entities (US-08). */
@Component({
  imports: [EntityListComponent, ProposalRowComponent, RouterLink],
  providers: [CampaignStateStore],
  selector: 'app-state-workspace',
  templateUrl: './state-workspace.component.html',
})
export class StateWorkspaceComponent {
  readonly campaignId = input.required<string>();

  protected readonly store = inject(CampaignStateStore);
  protected readonly knowledgeStatusLabel = knowledgeStatusLabel;
  protected readonly groups = computed(() => groupProposals(this.store.proposals()));
  protected readonly proposalsFolio = computed(() => {
    const count = this.store.proposals().length;
    if (count === 0) {
      return undefined;
    }
    return count === 1 ? '1 pendiente' : `${count} pendientes`;
  });

  constructor() {
    effect(() => {
      const campaignId = this.campaignId();
      untracked(() => this.store.start(campaignId));
    });
  }

  /** The button goes away while it loads, so focus moves to the section heading. */
  protected retry(): void {
    document.getElementById('workspace-section-heading')?.focus();
    this.store.retry();
  }
}
