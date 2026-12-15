import { Component, computed, input } from '@angular/core';
import { RouterLink } from '@angular/router';
import { StateCitationDto } from '../../../../shared/api/generated/state';
import { fragmentLocator } from '../../../sources/models/fragment-locator';

/**
 * The fragment a proposal or fact comes from. The text shown is the one kept when it was proposed;
 * the link opens those lines, or only the current version when the source has changed since.
 */
@Component({
  imports: [RouterLink],
  selector: 'app-state-citation',
  templateUrl: './state-citation.component.html',
})
export class StateCitationComponent {
  readonly campaignId = input.required<string>();
  readonly citation = input.required<StateCitationDto>();

  protected readonly locator = computed(() => {
    const { headingPath, startLine, endLine } = this.citation();
    return fragmentLocator(headingPath, startLine, endLine);
  });
  protected readonly lines = computed(
    () => `${this.citation().startLine}-${this.citation().endLine}`,
  );
  protected readonly path = computed(() => [
    '/campaigns',
    this.campaignId(),
    'sources',
    this.citation().sourceId,
  ]);
}
