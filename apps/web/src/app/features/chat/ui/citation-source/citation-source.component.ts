import { Component, computed, input, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { toChatApiError } from '../../api/chat-api-error';
import { injectChatCitationQuery } from '../../api/chat.queries';

/**
 * Where a cited fragment stands now (US-04.2, US-04.9). It is checked only when the operator asks: the fragment of a
 * source still published opens in it; an updated source says so and links to its current version, at the same heading
 * when it still exists; a removed one says it is no longer available. The cited text shown above never changes.
 */
@Component({
  imports: [RouterLink],
  selector: 'app-citation-source',
  templateUrl: './citation-source.component.html',
})
export class CitationSourceComponent {
  readonly campaignId = input.required<string>();
  readonly citationId = input.required<string>();
  /** The conversation shown, so the source view can lead back to it. */
  readonly threadId = input.required<string>();

  protected readonly open = signal(false);
  private readonly requestedId = computed(() => (this.open() ? this.citationId() : undefined));
  private readonly optionalCampaignId = computed<string | undefined>(() => this.campaignId());
  protected readonly view = injectChatCitationQuery(this.optionalCampaignId, this.requestedId);

  protected readonly panelId = computed(() => `citation-source-${this.citationId()}`);
  protected readonly loaded = computed(() =>
    this.view.hasValue() && this.view.value().citation.id === this.citationId()
      ? this.view.value()
      : undefined,
  );
  protected readonly link = computed(() => {
    const current = this.loaded()?.current;
    return current
      ? {
          path: ['/campaigns', this.campaignId(), 'sources', current.sourceId],
          params: {
            lines: `${current.startLine}-${current.endLine}`,
            chunk: current.chunkId,
            thread: this.threadId(),
          },
        }
      : undefined;
  });
  protected readonly failure = computed<'missing' | 'recoverable' | null>(() => {
    const error = this.view.error();
    if (!error) {
      return null;
    }
    const mapped = toChatApiError(error);
    return mapped.kind === 'notFound' ||
      mapped.code === 'chat_citation_not_found' ||
      mapped.code === 'chat_citation_id_invalid'
      ? 'missing'
      : 'recoverable';
  });
  /**
   * What a screen reader hears after the check: one status region that exists before its text changes, since a
   * region rendered together with its text is not reliably announced.
   */
  protected readonly announcement = computed(() => {
    if (!this.open() || this.failure() === 'recoverable') {
      return '';
    }
    if (this.failure() === 'missing') {
      return 'Esta cita ya no existe.';
    }
    switch (this.loaded()?.sourceState) {
      case undefined:
        return 'Comprobando la fuente…';
      case 'available':
        return 'La fuente no ha cambiado; el fragmento se puede abrir en ella.';
      case 'updated':
        return 'La fuente se actualizó después de esta respuesta.';
      case 'removed':
        return 'Esta fuente ya no está disponible.';
    }
  });

  protected toggle(): void {
    this.open.update((open) => !open);
  }
}
