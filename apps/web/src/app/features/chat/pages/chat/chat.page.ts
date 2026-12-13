import { Component, computed, inject } from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { ActivatedRoute } from '@angular/router';
import { CampaignWorkspaceShellComponent } from '../../../campaigns/pages/campaign-workspace-shell/campaign-workspace-shell.component';
import { ChatThreadListComponent } from '../../ui/thread-list/thread-list.component';
import { ChatThreadComponent } from '../thread/chat-thread.component';

/** Chat routes: the campaign's conversations, or one conversation when the URL names it. */
@Component({
  imports: [CampaignWorkspaceShellComponent, ChatThreadComponent, ChatThreadListComponent],
  selector: 'app-chat-page',
  templateUrl: './chat.page.html',
})
export class ChatPage {
  private readonly route = inject(ActivatedRoute);
  private readonly paramMap = toSignal(this.route.paramMap, {
    initialValue: this.route.snapshot.paramMap,
  });

  protected readonly threadId = computed(() => this.paramMap().get('threadId') ?? undefined);
}
