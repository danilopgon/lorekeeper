import { Component, computed, inject } from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { ActivatedRoute } from '@angular/router';
import { CampaignWorkspaceShellComponent } from '../../../campaigns/pages/campaign-workspace-shell/campaign-workspace-shell.component';
import { SourceInspectComponent } from './source-inspect.component';

/** Fragment route: one source's published text with the cited lines marked (US-03). */
@Component({
  imports: [CampaignWorkspaceShellComponent, SourceInspectComponent],
  selector: 'app-source-inspect-page',
  template: `
    <app-campaign-workspace-shell workspaceKind="sources">
      <ng-template let-campaign>
        <app-source-inspect
          [campaignId]="campaign.id"
          [sourceId]="sourceId()"
          [lines]="lines()"
          [chunk]="chunk()"
          [query]="query()"
          [thread]="thread()"
          [fromState]="fromState()"
        />
      </ng-template>
    </app-campaign-workspace-shell>
  `,
})
export class SourceInspectPage {
  private readonly route = inject(ActivatedRoute);
  private readonly params = toSignal(this.route.paramMap, {
    initialValue: this.route.snapshot.paramMap,
  });
  private readonly queryParams = toSignal(this.route.queryParamMap, {
    initialValue: this.route.snapshot.queryParamMap,
  });

  protected readonly sourceId = computed(() => this.params().get('sourceId') ?? '');
  protected readonly lines = computed(() => this.queryParams().get('lines'));
  protected readonly query = computed(() => this.queryParams().get('q'));
  protected readonly chunk = computed(() => this.queryParams().get('chunk'));
  protected readonly thread = computed(() => this.queryParams().get('thread'));
  protected readonly fromState = computed(() => this.queryParams().get('from') === 'state');
}
