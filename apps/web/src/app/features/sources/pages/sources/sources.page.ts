import { Component } from '@angular/core';
import { CampaignWorkspaceShellComponent } from '../../../campaigns/pages/campaign-workspace-shell/campaign-workspace-shell.component';
import { SourceWorkspaceComponent } from './source-workspace.component';

/** Sources route: the campaign workspace with its live source list. */
@Component({
  imports: [CampaignWorkspaceShellComponent, SourceWorkspaceComponent],
  selector: 'app-sources-page',
  template: `
    <app-campaign-workspace-shell workspaceKind="sources">
      <ng-template let-campaign>
        <app-source-workspace [campaignId]="campaign.id" [campaignName]="campaign.name" />
      </ng-template>
    </app-campaign-workspace-shell>
  `,
})
export class SourcesPage {}
