import { parseLineRange, splitLines } from './line-range';

describe('parseLineRange', () => {
  it('reads a range or a single line', () => {
    expect(parseLineRange('5-7')).toEqual({ start: 5, end: 7 });
    expect(parseLineRange('3')).toEqual({ start: 3, end: 3 });
  });

  it('rejects anything that is not an ordered positive range', () => {
    for (const value of [null, '', '0-2', '7-5', 'a-b', '1-', '-3', '1-2-3', '99999999']) {
      expect(parseLineRange(value)).toBeUndefined();
    }
  });
});

describe('splitLines', () => {
  it('numbers lines like the server: no extra line after a final break, no carriage returns', () => {
    expect(splitLines('# A\r\n\r\nUno.\n')).toEqual(['# A', '', 'Uno.']);
    expect(splitLines('sin salto')).toEqual(['sin salto']);
    expect(splitLines('a\n\n')).toEqual(['a', '']);
  });
});
