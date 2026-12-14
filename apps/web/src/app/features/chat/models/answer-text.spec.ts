import { splitAnswer } from './answer-text';

describe('splitAnswer', () => {
  it('turns the markers of known citations into citation segments', () => {
    expect(splitAnswer('Tomás muere [1]. Lo lloran [2].', new Set([1, 2]))).toEqual([
      { kind: 'text', text: 'Tomás muere ' },
      { kind: 'citation', number: 1 },
      { kind: 'text', text: '. Lo lloran ' },
      { kind: 'citation', number: 2 },
      { kind: 'text', text: '.' },
    ]);
  });

  it('keeps a marker with no matching citation as text', () => {
    expect(splitAnswer('Dato [7].', new Set([1]))).toEqual([{ kind: 'text', text: 'Dato [7].' }]);
  });

  it('keeps markup in the answer as plain text', () => {
    expect(splitAnswer('<b>Tomás</b> [1]', new Set([1]))).toEqual([
      { kind: 'text', text: '<b>Tomás</b> ' },
      { kind: 'citation', number: 1 },
    ]);
  });

  it('returns nothing for an empty answer', () => {
    expect(splitAnswer('', new Set())).toEqual([]);
  });
});
