import { StateEntityKindDto } from '../../../shared/api/generated/state';

export const entityKindOptions: readonly {
  value: StateEntityKindDto;
  label: string;
  plural: string;
}[] = [
  { value: 'npc', label: 'PNJ', plural: 'PNJ' },
  { value: 'place', label: 'Lugar', plural: 'Lugares' },
  { value: 'faction', label: 'Facción', plural: 'Facciones' },
  { value: 'item', label: 'Objeto', plural: 'Objetos' },
];

/** Spanish label of an entity kind. */
export function entityKindLabel(kind: StateEntityKindDto): string {
  return entityKindOptions.find((option) => option.value === kind)?.label ?? kind;
}
