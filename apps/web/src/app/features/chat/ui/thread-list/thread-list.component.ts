import { Component, computed, input } from '@angular/core';
import { RouterLink } from '@angular/router';
import { formatCampaignDate } from '../../../campaigns/models/campaign-date';
import { injectSourceListQuery } from '../../../sources/api/source.queries';
import { injectChatThreadListQuery } from '../../api/chat.queries';
import { evidenceAvailability } from '../../models/evidence-availability';

/** The campaign's conversations, newest activity first, and whether there are notes to ask about. */
@Component({
  imports: [RouterLink],
  selector: 'app-chat-thread-list',
  templateUrl: './thread-list.component.html',
})
export class ChatThreadListComponent {
  readonly campaignId = input.required<string>();

  private readonly optionalCampaignId = computed<string | undefined>(() => this.campaignId());
  protected readonly threads = injectChatThreadListQuery(this.optionalCampaignId);
  private readonly sources = injectSourceListQuery(this.optionalCampaignId);

  protected readonly list = computed(() =>
    this.threads.hasValue() ? this.threads.value().threads : undefined,
  );
  protected readonly countFolio = computed(() => {
    const count = this.list()?.length ?? 0;
    if (count === 0) {
      return undefined;
    }
    return count === 1 ? '1 conversación' : `${count} conversaciones`;
  });
  protected readonly availability = computed(() =>
    this.sources.hasValue() ? evidenceAvailability(this.sources.value()) : undefined,
  );
  protected readonly formatDate = formatCampaignDate;
}
