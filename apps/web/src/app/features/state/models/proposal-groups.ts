import { KnowledgeStatusDto, StateProposalDto } from '../../../shared/api/generated/state';

/** The pending proposals of one source at one session. */
export interface ProposalGroup {
  key: string;
  sourceTitle: string;
  sessionNumber: number;
  knowledgeStatus: KnowledgeStatusDto;
  proposals: StateProposalDto[];
}

/** Groups proposals by session and source, keeping the server's order. */
export function groupProposals(proposals: readonly StateProposalDto[]): ProposalGroup[] {
  const groups = new Map<string, ProposalGroup>();
  for (const proposal of proposals) {
    const sessionNumber = Number(proposal.sessionNumber);
    const key = `${sessionNumber}-${proposal.citation.sourceId}`;
    const group = groups.get(key);
    if (group) {
      group.proposals.push(proposal);
    } else {
      groups.set(key, {
        key,
        sourceTitle: proposal.citation.sourceTitle,
        sessionNumber,
        knowledgeStatus: proposal.knowledgeStatus,
        proposals: [proposal],
      });
    }
  }
  return [...groups.values()];
}
