import { StateEntityKindDto } from '../../../shared/api/generated/state';

export const entityKindOptions: readonly { value: StateEntityKindDto; label: string }[] = [
  { value: 'npc', label: 'PNJ' },
  { value: 'place', label: 'Lugar' },
  { value: 'faction', label: 'Facción' },
  { value: 'item', label: 'Objeto' },
];

/** Spanish label of an entity kind. */
export function entityKindLabel(kind: StateEntityKindDto): string {
  return entityKindOptions.find((option) => option.value === kind)?.label ?? kind;
}
