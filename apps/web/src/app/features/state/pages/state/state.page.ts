import { Component } from '@angular/core';
import { CampaignWorkspaceShellComponent } from '../../../campaigns/pages/campaign-workspace-shell/campaign-workspace-shell.component';
import { StateWorkspaceComponent } from './state-workspace.component';

/** State route: the campaign workspace with its proposals to review (US-08). */
@Component({
  imports: [CampaignWorkspaceShellComponent, StateWorkspaceComponent],
  selector: 'app-state-page',
  template: `
    <app-campaign-workspace-shell workspaceKind="state">
      <ng-template let-campaign>
        <app-state-workspace [campaignId]="campaign.id" />
      </ng-template>
    </app-campaign-workspace-shell>
  `,
})
export class StatePage {}
