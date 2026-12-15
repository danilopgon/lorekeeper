import { StateEntityDto, StateFactDto } from '../../../shared/api/generated/state';
import { entityKindOptions } from './entity-kind';

/** The entities of one kind, with the kind's plural label. */
export interface EntityGroup {
  kind: StateEntityDto['kind'];
  label: string;
  entities: StateEntityDto[];
}

/** A key's current fact with the values it superseded, latest first. */
export interface FactHistory {
  current: StateFactDto;
  superseded: StateFactDto[];
  /** How many superseded values wait for review. */
  flagged: number;
}

/** Entities whose name or an alias contains the text, whatever its case and accents, by kind. */
export function groupEntities(entities: readonly StateEntityDto[], filter: string): EntityGroup[] {
  const wanted = matchForm(filter);
  const found = entities.filter((entity) =>
    [entity.name, ...entity.aliases].some((name) => matchForm(name).includes(wanted)),
  );
  return entityKindOptions
    .map(({ value, plural }) => ({
      kind: value,
      label: plural,
      entities: found.filter((entity) => entity.kind === value),
    }))
    .filter((group) => group.entities.length > 0);
}

/** Pairs each current fact with the superseded ones of its key, in the server's order. */
export function factHistories(facts: readonly StateFactDto[]): FactHistory[] {
  return facts
    .filter((fact) => fact.current)
    .map((current) => {
      const superseded = facts.filter((fact) => !fact.current && fact.key === current.key);
      return {
        current,
        superseded,
        flagged: superseded.filter((fact) => fact.review !== null).length,
      };
    });
}

function matchForm(text: string): string {
  return text.trim().toLowerCase().normalize('NFD').replace(/\p{M}/gu, '');
}
